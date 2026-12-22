using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;

namespace WidgetDesk.Services;

/// <summary>Describes a newer GitHub release that has a Windows installer attached.</summary>
public sealed class UpdateInfo
{
    public Version Version { get; init; } = new(0, 0, 0, 0);

    public string VersionText { get; init; } = string.Empty;

    public string TagName { get; init; } = string.Empty;

    public string ReleaseUrl { get; init; } = string.Empty;

    public string AssetName { get; init; } = string.Empty;

    public Uri? DownloadUri { get; init; }

    public long Size { get; init; }

    /// <summary>Lower-case SHA-256 of the installer, or null when the release has none.</summary>
    public string? Sha256 { get; init; }

    /// <summary>Where the checksum came from (always SHA256SUMS.txt for published releases).</summary>
    public string? ChecksumSource { get; init; }
}

/// <summary>One installer line from a release's SHA256SUMS.txt.</summary>
public sealed class InstallerChecksum
{
    public Version Version { get; init; } = new(0, 0, 0, 0);

    public string VersionText { get; init; } = string.Empty;

    public string AssetName { get; init; } = string.Empty;

    public string Sha256 { get; init; } = string.Empty;
}

/// <summary>
/// Checks GitHub Releases for a newer build, downloads the installer attached to
/// it, verifies its SHA-256 and launches the installer in silent update mode.
/// The installer itself handles closing us and starts the new version afterwards.
///
/// The update feed is the SHA256SUMS.txt asset of the latest GitHub release
/// (via github.com/releases/latest/download/), so it needs no API token and is
/// not subject to the GitHub API's 60-requests-per-hour unauthenticated limit.
/// </summary>
public static class UpdateService
{
    public const string Owner = "NASAModded";
    public const string Repository = "widgetdesk";
    public const string LatestChecksumsUrl =
        "https://github.com/NASAModded/widgetdesk/releases/latest/download/SHA256SUMS.txt";
    public const string ReleasesPage = "https://github.com/NASAModded/widgetdesk/releases/latest";
    public const string InstallerPrefix = "WidgetDesk-Setup-";
    public const string ChecksumsAssetName = "SHA256SUMS.txt";

    // Silent update: no wizard, no prompts, no reboot; let Restart Manager close
    // this process, but do not let it relaunch us because [Run] starts the new one.
    public const string InstallerArguments =
        "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /NOCANCEL /SP- /CLOSEAPPLICATIONS /NORESTARTAPPLICATIONS";

    public static readonly TimeSpan AutoInstallRetryWindow = TimeSpan.FromHours(24);

    public static Version CurrentVersion { get; } = ReadCurrentVersion();

    public static string CurrentVersionText => FormatVersion(CurrentVersion);

    public static string UpdateDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WidgetDesk", "updates");

    private static Version ReadCurrentVersion()
    {
        var assembly = typeof(UpdateService).Assembly;
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (TryParseVersion(informational, out var parsed))
        {
            return parsed;
        }

        return Normalize(assembly.GetName().Version ?? new Version(0, 0, 0, 0));
    }

    public static HttpClient CreateHttpClient() => new() { Timeout = Timeout.InfiniteTimeSpan };

    public static string FormatVersion(Version version)
    {
        var v = Normalize(version);
        return v.Revision > 0
            ? $"{v.Major}.{v.Minor}.{v.Build}.{v.Revision}"
            : $"{v.Major}.{v.Minor}.{v.Build}";
    }

    public static bool TryParseVersion(string? text, out Version version)
    {
        version = new Version(0, 0, 0, 0);
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var value = text.Trim();
        if (value.StartsWith("v", StringComparison.OrdinalIgnoreCase))
        {
            value = value[1..];
        }

        // Tags such as v1.2.0-beta.1 or informational versions with +metadata
        // compare by their numeric part.
        var cut = value.IndexOfAny(new[] { '-', '+', ' ' });
        if (cut >= 0)
        {
            value = value[..cut];
        }

        if (!Version.TryParse(value, out var parsed))
        {
            return false;
        }

        version = Normalize(parsed);
        return true;
    }

    public static bool IsNewer(Version candidate, Version current) => Normalize(candidate) > Normalize(current);

    /// <summary>
    /// Reads the latest release's SHA256SUMS.txt. Returns null when the current
    /// version is up to date; throws with a readable message when the check fails.
    /// </summary>
    public static async Task<UpdateInfo?> CheckAsync(
        HttpClient http, Version? currentVersion = null, CancellationToken ct = default)
    {
        var current = Normalize(currentVersion ?? CurrentVersion);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));

        string text;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, LatestChecksumsUrl);
            AddHeaders(request);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                throw new InvalidOperationException(
                    "No published WidgetDesk release with a checksum file was found.");
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException(
                    $"GitHub returned HTTP {(int)response.StatusCode} while checking for updates.");
            }

            if (response.Content.Headers.ContentLength is > 1048576)
            {
                throw new InvalidOperationException("The update checksum file from GitHub is unexpectedly large.");
            }

            text = await response.Content.ReadAsStringAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new InvalidOperationException("The update check timed out. Check your internet connection.");
        }

        var entry = ParseLatestInstaller(text)
            ?? throw new InvalidOperationException(
                "The latest WidgetDesk release does not publish a valid installer checksum.");

        if (!IsNewer(entry.Version, current))
        {
            return null;
        }

        // Release tags are always "v" + the assembly version (enforced by the
        // release workflow), so the installer URL is pinned to this version.
        var tag = "v" + entry.VersionText;
        var downloadUri = new Uri(
            $"https://github.com/{Owner}/{Repository}/releases/download/{Uri.EscapeDataString(tag)}/{Uri.EscapeDataString(entry.AssetName)}");

        return new UpdateInfo
        {
            Version = entry.Version,
            VersionText = entry.VersionText,
            TagName = tag,
            ReleaseUrl = $"https://github.com/{Owner}/{Repository}/releases/tag/{Uri.EscapeDataString(tag)}",
            AssetName = entry.AssetName,
            DownloadUri = downloadUri,
            Sha256 = entry.Sha256,
            ChecksumSource = ChecksumsAssetName,
        };
    }

    /// <summary>
    /// Downloads the installer, checks its SHA-256 and returns its local path.
    /// A release without a checksum is never downloaded for automatic install.
    /// </summary>
    public static async Task<string> DownloadAsync(
        HttpClient http,
        UpdateInfo info,
        IProgress<double>? progress = null,
        string? updateDirectory = null,
        CancellationToken ct = default)
    {
        if (info.DownloadUri is null || !IsAllowedDownloadUri(info.DownloadUri))
        {
            throw new InvalidOperationException("The update has an invalid download URL.");
        }

        var expected = ParseDigestSha256(info.Sha256)
            ?? throw new InvalidOperationException("This release does not publish a SHA-256 checksum for its installer.");

        var directory = string.IsNullOrWhiteSpace(updateDirectory) ? UpdateDirectory : updateDirectory;
        var fileName = InstallerFileName(info.VersionText);
        if (!string.Equals(Path.GetFileName(fileName), fileName, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The update has an invalid version.");
        }

        Directory.CreateDirectory(directory);
        var finalPath = Path.Combine(directory, fileName);

        // Reuse an installer that was already downloaded and verified.
        if (File.Exists(finalPath) && VerifyFileSha256(finalPath, expected))
        {
            progress?.Report(1.0);
            return finalPath;
        }

        var partialPath = finalPath + ".partial";
        TryDelete(partialPath);

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, info.DownloadUri);
            AddHeaders(request);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException(
                    $"Downloading the update failed (HTTP {(int)response.StatusCode}).");
            }

            var total = response.Content.Headers.ContentLength ?? (info.Size > 0 ? info.Size : -1);

            await using (var output = new FileStream(
                             partialPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            await using (var input = await response.Content.ReadAsStreamAsync(ct))
            {
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var buffer = new byte[81920];
                long received = 0;
                long lastReported = -1;
                progress?.Report(0);

                int read;
                while ((read = await input.ReadAsync(buffer.AsMemory(0, buffer.Length), ct)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, read), ct);
                    hash.AppendData(buffer, 0, read);
                    received += read;

                    if (received - lastReported >= 262144 || received == total)
                    {
                        lastReported = received;
                        progress?.Report(total > 0 ? Math.Min(1.0, (double)received / total) : 0);
                    }
                }

                await output.FlushAsync(ct);

                var actual = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
                if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException(
                        "The downloaded update failed SHA-256 verification and was discarded.");
                }
            }

            File.Move(partialPath, finalPath, overwrite: true);
            progress?.Report(1.0);
            return finalPath;
        }
        catch
        {
            TryDelete(partialPath);
            throw;
        }
    }

    /// <summary>Starts the verified installer in silent update mode.</summary>
    public static void StartInstaller(string installerPath)
    {
        if (!File.Exists(installerPath))
        {
            throw new FileNotFoundException("The downloaded update installer was not found.", installerPath);
        }

        var start = new ProcessStartInfo
        {
            FileName = installerPath,
            Arguments = InstallerArguments,
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(installerPath) ?? Environment.CurrentDirectory,
        };

        if (Process.Start(start) is null)
        {
            throw new InvalidOperationException("Could not start the update installer.");
        }
    }

    public static string InstallerFileName(string versionText) => $"{InstallerPrefix}{versionText}.exe";

    public static string FormatAttempt(string versionText, DateTime utcNow) =>
        $"{versionText}|{utcNow.ToUniversalTime():O}";

    /// <summary>
    /// True when we already tried to install this version recently. Prevents an
    /// endless install/relaunch loop if the installer fails to replace the app.
    /// </summary>
    public static bool WasRecentAttempt(string? lastAttempt, string versionText, DateTime utcNow, TimeSpan window)
    {
        if (string.IsNullOrWhiteSpace(lastAttempt))
        {
            return false;
        }

        var separator = lastAttempt.IndexOf('|');
        if (separator <= 0 || separator == lastAttempt.Length - 1)
        {
            return false;
        }

        var attemptedVersion = lastAttempt[..separator];
        if (!string.Equals(attemptedVersion, versionText, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!DateTimeOffset.TryParse(
                lastAttempt[(separator + 1)..],
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out var when))
        {
            return false;
        }

        var elapsed = utcNow.ToUniversalTime() - when.UtcDateTime;
        return elapsed < window;
    }

    /// <summary>
    /// Finds the highest-versioned WidgetDesk installer line in a checksums file,
    /// e.g. "&lt;sha256&gt;  WidgetDesk-Setup-1.2.0.exe".
    /// </summary>
    public static InstallerChecksum? ParseLatestInstaller(string? contents)
    {
        if (string.IsNullOrWhiteSpace(contents))
        {
            return null;
        }

        InstallerChecksum? best = null;

        foreach (var rawLine in contents.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var parts = line.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2)
            {
                continue;
            }

            var hash = parts[0].Trim().ToLowerInvariant();
            if (!IsSha256Hex(hash))
            {
                continue;
            }

            var name = parts[1].Trim();
            if (name.StartsWith('*'))
            {
                name = name[1..];
            }

            if (!IsSafeInstallerName(name) ||
                !name.StartsWith(InstallerPrefix, StringComparison.OrdinalIgnoreCase) ||
                !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var versionPart = name[InstallerPrefix.Length..^4];
            if (!TryParseVersion(versionPart, out var version))
            {
                continue;
            }

            // Asset names always use the canonical three-part version.
            var versionText = FormatVersion(version);
            if (!string.Equals(versionText, versionPart, StringComparison.Ordinal))
            {
                continue;
            }

            if (best is null || IsNewer(version, best.Version))
            {
                best = new InstallerChecksum
                {
                    Version = version,
                    VersionText = versionText,
                    AssetName = name,
                    Sha256 = hash,
                };
            }
        }

        return best;
    }

    public static string? ParseDigestSha256(string? digest)
    {
        if (string.IsNullOrWhiteSpace(digest))
        {
            return null;
        }

        var value = digest.Trim();
        if (value.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
        {
            value = value[7..];
        }

        value = value.Trim().ToLowerInvariant();
        return IsSha256Hex(value) ? value : null;
    }

    /// <summary>Parses sha256sum-style lines ("&lt;hash&gt;  &lt;file&gt;" or "... *&lt;file&gt;").</summary>
    public static string? ParseChecksumFile(string? contents, string assetName)
    {
        if (string.IsNullOrWhiteSpace(contents))
        {
            return null;
        }

        foreach (var rawLine in contents.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var parts = line.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2)
            {
                continue;
            }

            var hash = parts[0].Trim().ToLowerInvariant();
            var name = parts[1].Trim();
            if (name.StartsWith('*'))
            {
                name = name[1..];
            }

            if (string.Equals(name, assetName, StringComparison.OrdinalIgnoreCase) && IsSha256Hex(hash))
            {
                return hash;
            }
        }

        return null;
    }

    public static bool VerifyFileSha256(string path, string? expected)
    {
        var normalized = ParseDigestSha256(expected);
        if (normalized is null || !File.Exists(path))
        {
            return false;
        }

        try
        {
            using var stream = File.OpenRead(path);
            var actual = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
            return string.Equals(actual, normalized, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static bool IsSha256Hex(string value)
    {
        if (value.Length != 64)
        {
            return false;
        }

        foreach (var c in value)
        {
            if (!Uri.IsHexDigit(c))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsSafeInstallerName(string name) =>
        !string.IsNullOrEmpty(name) &&
        string.Equals(Path.GetFileName(name), name, StringComparison.Ordinal) &&
        name.IndexOfAny(new[] { '/', '\\' }) < 0;

    private static bool IsAllowedDownloadUri(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttps &&
        string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase);

    private static void AddHeaders(HttpRequestMessage request)
    {
        request.Headers.UserAgent.ParseAdd($"WidgetDesk/{CurrentVersionText}");
        request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };
    }

    private static Version Normalize(Version version) => new(
        Math.Max(version.Major, 0),
        Math.Max(version.Minor, 0),
        Math.Max(version.Build, 0),
        Math.Max(version.Revision, 0));

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // A stale .partial file is harmless; the next attempt retries.
        }
    }
}
