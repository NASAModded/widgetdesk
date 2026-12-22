using System.Text.Json;

namespace WidgetDesk.Services;

public sealed class AppSettings
{
    public string? City { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public string? PlaceName { get; set; }
    public bool UseFahrenheit { get; set; }
    public int? X { get; set; }
    public int? Y { get; set; }
    public int? ClockX { get; set; }
    public int? ClockY { get; set; }
    public int? WeatherX { get; set; }
    public int? WeatherY { get; set; }
    public int? MusicX { get; set; }
    public int? MusicY { get; set; }
    public bool StartWithWindows { get; set; } = true;
    public bool AutoUpdate { get; set; } = true;

    /// <summary>
    /// "<version>|<iso-8601 utc>" of the last automatic install attempt. Used to
    /// avoid an install/relaunch loop when the installer does not replace the app.
    /// </summary>
    public string? LastUpdateAttempt { get; set; }
    public bool ShowMouse { get; set; } = true;
    public bool ShowVolume { get; set; } = true;
    public bool ShowStreamDeck { get; set; } = true;
    public bool ShowAi { get; set; } = true;
    public bool ShowAudio { get; set; } = true;

    public int? MouseX { get; set; }
    public int? MouseY { get; set; }
    public int? VolumeX { get; set; }
    public int? VolumeY { get; set; }
    public int? StreamDeckX { get; set; }
    public int? StreamDeckY { get; set; }
    public int? AiX { get; set; }
    public int? AiY { get; set; }
    public int? AudioX { get; set; }
    public int? AudioY { get; set; }

    public string? AiKeyProtected { get; set; }
    public string AiModel { get; set; } = "gpt-4o-mini";
    public string AiBaseUrl { get; set; } = "https://api.openai.com/v1";
    public string AiProvider { get; set; } = "free";
    public string MouseProfile { get; set; } = "Work";
    public int LayoutVersion { get; set; }

    public List<MouseProfileDefinition>? MouseProfiles { get; set; }
    public List<DeckActionDefinition>? StreamDeckActions { get; set; }

    public double? ClockW { get; set; }
    public double? ClockH { get; set; }
    public double? WeatherW { get; set; }
    public double? WeatherH { get; set; }
    public double? MusicW { get; set; }
    public double? MusicH { get; set; }
    public double? MouseW { get; set; }
    public double? MouseH { get; set; }
    public double? VolumeW { get; set; }
    public double? VolumeH { get; set; }
    public double? StreamDeckW { get; set; }
    public double? StreamDeckH { get; set; }
    public double? AiW { get; set; }
    public double? AiH { get; set; }
    public double? AudioW { get; set; }
    public double? AudioH { get; set; }

    public List<StackGroupSettings>? Stacks { get; set; }

    public bool ShowClock { get; set; } = true;
    public bool ShowWeather { get; set; } = true;
    public bool ShowMusic { get; set; } = true;
}

public static class SettingsStore
{
    private static readonly string Folder =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WidgetDesk");

    public static string DirectoryPath => Folder;

    private static string FilePath => Path.Combine(Folder, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new AppSettings();
            var json = File.ReadAllText(FilePath);
            return JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
        }
        catch
        {
            Log.Write("settings load failed, using defaults");
            return new AppSettings();
        }
    }

    public static void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var json = JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true });
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch (Exception ex)
        {
            Log.Write($"settings save failed: {ex.Message}");
        }
    }
}

public static class Log
{
    private static readonly object Gate = new();

    public static string FilePath => Path.Combine(SettingsStore.DirectoryPath, "log.txt");

    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                System.IO.Directory.CreateDirectory(SettingsStore.DirectoryPath);
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {message}{Environment.NewLine}");
            }
        }
        catch
        {
            // logging must never take the app down
        }
    }
}
