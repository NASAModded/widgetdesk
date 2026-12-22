using Windows.Foundation;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace WidgetDesk.Services;

public sealed record MediaSnapshot(
    string Title,
    string Artist,
    string Album,
    string SourceApp,
    bool IsPlaying,
    double Progress,
    IRandomAccessStreamReference? Artwork,
    string ArtKey);

/// <summary>
/// Reads Now Playing data from the system media transport controls, so the
/// widget works with Spotify, Edge, Groove, VLC, browsers, etc. without any
/// per-app integrations.
/// </summary>
public sealed class MediaService
{
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;

    public async Task EnsureAsync()
    {
        _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
    }

    private GlobalSystemMediaTransportControlsSession? PickSession()
    {
        if (_manager is null) return null;

        var sessions = _manager.GetSessions();
        var playing = sessions.FirstOrDefault(s =>
            s.GetPlaybackInfo().PlaybackStatus ==
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing);

        return playing ?? _manager.GetCurrentSession();
    }

    public async Task<MediaSnapshot?> QueryAsync()
    {
        try
        {
            await EnsureAsync();
            _session = PickSession();
            if (_session is null) return null;

            var props = await _session.TryGetMediaPropertiesAsync();
            var info = _session.GetPlaybackInfo();
            var timeline = _session.GetTimelineProperties();

            var duration = timeline.EndTime - timeline.StartTime;
            var progress = duration.TotalSeconds > 0
                ? Math.Clamp((timeline.Position - timeline.StartTime).TotalSeconds / duration.TotalSeconds, 0, 1)
                : 0;

            var title = string.IsNullOrWhiteSpace(props.Title) ? "Unknown track" : props.Title;
            var artist = string.IsNullOrWhiteSpace(props.Artist) ? props.AlbumArtist : props.Artist;
            if (string.IsNullOrWhiteSpace(artist)) artist = "Unknown artist";

            var source = FriendlyAppName(_session.SourceAppUserModelId);

            return new MediaSnapshot(
                title,
                artist,
                props.AlbumTitle ?? string.Empty,
                source,
                info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing,
                progress,
                props.Thumbnail,
                $"{title}|{artist}|{props.AlbumTitle}");
        }
        catch
        {
            return null;
        }
    }

    public async Task TogglePlayPauseAsync() => await InvokeAsync(
        session => session.TryTogglePlayPauseAsync());

    public async Task NextAsync() => await InvokeAsync(
        session => session.TrySkipNextAsync());

    public async Task PreviousAsync() => await InvokeAsync(
        session => session.TrySkipPreviousAsync());

    private async Task InvokeAsync(
        Func<GlobalSystemMediaTransportControlsSession, IAsyncOperation<bool>> action)
    {
        try
        {
            if (_manager is null) await EnsureAsync();
            _session = PickSession();
            if (_session is not null)
            {
                await action(_session);
            }
        }
        catch { }
    }

    private static string FriendlyAppName(string? aumid)
    {
        if (string.IsNullOrWhiteSpace(aumid)) return string.Empty;

        // "Spotify.exe" / "C:\...\foobar.exe" /
        // "Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic"
        var value = aumid;

        var bang = value.IndexOf('!');
        if (bang >= 0) value = value[..bang];

        var underscore = value.IndexOf('_');
        if (underscore > 0) value = value[..underscore];

        var slash = value.LastIndexOf('\\');
        if (slash >= 0) value = value[(slash + 1)..];

        if (value.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            value = value[..^4];
        }

        var lastDot = value.LastIndexOf('.');
        if (lastDot > 0 && !value.Contains('\\'))
        {
            value = value[(lastDot + 1)..];
        }

        return value.ToLowerInvariant() switch
        {
            "spotify" => "Spotify",
            "msedge" => "Edge",
            "chrome" => "Chrome",
            "firefox" => "Firefox",
            "zunemusic" => "Media Player",
            "groove" => "Groove",
            "vlc" => "VLC",
            "musicbee" => "MusicBee",
            "foobar2000" => "foobar2000",
            "applemusic" => "Apple Music",
            "tidal" => "TIDAL",
            _ => string.IsNullOrWhiteSpace(value) ? string.Empty : value,
        };
    }
}
