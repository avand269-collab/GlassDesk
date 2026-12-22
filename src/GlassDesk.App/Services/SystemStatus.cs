using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GlassDesk.Core;
using Windows.Devices.Radios;
using Windows.Media.Control;
using Windows.Networking.Connectivity;

namespace GlassDesk.App.Services;

/// <summary>WLAN- und Bluetooth-Funk über die offizielle Windows-Schnittstelle.</summary>
public static class RadioService
{
    public static async Task<(Radio? wifi, Radio? bluetooth, string? error)> GetAsync()
    {
        try
        {
            var access = await Radio.RequestAccessAsync();
            if (access != RadioAccessStatus.Allowed) return (null, null, "Windows erlaubt den Zugriff auf Funkverbindungen nicht.");
            var radios = await Radio.GetRadiosAsync();
            return (radios.FirstOrDefault(r => r.Kind == RadioKind.WiFi), radios.FirstOrDefault(r => r.Kind == RadioKind.Bluetooth), null);
        }
        catch (Exception ex)
        {
            Log.Warn("Funkverbindungen nicht abrufbar", ex);
            return (null, null, ex.Message);
        }
    }

    /// <summary>Schaltet einen Funk ein/aus und meldet, ob Windows es wirklich übernommen hat.</summary>
    public static async Task<bool> SetAsync(Radio radio, bool on)
    {
        try
        {
            var result = await radio.SetStateAsync(on ? RadioState.On : RadioState.Off);
            return result == RadioAccessStatus.Allowed && (radio.State == RadioState.On) == on;
        }
        catch (Exception ex)
        {
            Log.Warn($"Funk {radio.Kind} konnte nicht umgeschaltet werden", ex);
            return false;
        }
    }
}

public static class NetworkService
{
    /// <summary>Aktuelle Internetverbindung: (Titel, Untertitel, ist WLAN, verbunden).</summary>
    public static (string ssid, bool isWlan, bool connected) Current()
    {
        try
        {
            var profile = NetworkInformation.GetInternetConnectionProfile();
            if (profile is null) return ("", false, false);
            var level = profile.GetNetworkConnectivityLevel();
            bool connected = level is NetworkConnectivityLevel.InternetAccess or NetworkConnectivityLevel.ConstrainedInternetAccess or NetworkConnectivityLevel.LocalAccess;
            if (profile.IsWlanConnectionProfile)
                return (profile.WlanConnectionProfileDetails?.GetConnectedSsid() ?? profile.ProfileName, true, connected);
            return (profile.ProfileName, false, connected);
        }
        catch (Exception ex)
        {
            Log.Warn("Netzwerkprofil nicht lesbar", ex);
            return ("", false, false);
        }
    }
}

public sealed record MediaInfo(string Title, string Artist, string App, bool IsPlaying, ImageSource? Artwork, TimeSpan Position = default, TimeSpan Duration = default, DateTime Updated = default, int Index = 0, int Count = 1, bool CanSeek = false)
{
    /// <summary>Aktuelle Abspielposition (läuft beim Abspielen weiter).</summary>
    public TimeSpan Now
    {
        get
        {
            var p = Position + (IsPlaying && Updated != default ? DateTime.Now - Updated : TimeSpan.Zero);
            return Duration > TimeSpan.Zero && p > Duration ? Duration : p < TimeSpan.Zero ? TimeSpan.Zero : p;
        }
    }
}

/// <summary>"Jetzt läuft" – steuert, was gerade in Spotify, Chrome, YouTube usw. abgespielt wird.</summary>
public sealed class MediaService : IDisposable
{
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;
    /// <summary>Die App, die der Nutzer per Pfeil gewählt hat – bleibt, bis sie nichts mehr abspielt.</summary>
    private string? _chosen;
    private int _index, _count = 1;
    private MediaInfo? _last;
    private string _artKey = "";
    private ImageSource? _art;
    private int _version;
    private bool _disposed;
    public event Action<MediaInfo?>? Changed;

    public async Task StartAsync()
    {
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            if (_disposed) { _manager = null; return; }
            _manager.CurrentSessionChanged += OnSessionChanged;
            _manager.SessionsChanged += OnSessionsChanged;
            await AttachAsync();
        }
        catch (Exception ex)
        {
            Log.Warn("Mediensteuerung nicht verfügbar", ex);
            Changed?.Invoke(null);
        }
    }

    private void OnSessionChanged(GlobalSystemMediaTransportControlsSessionManager m, CurrentSessionChangedEventArgs e) => _ = AttachAsync();
    private void OnSessionsChanged(GlobalSystemMediaTransportControlsSessionManager m, SessionsChangedEventArgs e) => _ = AttachAsync();

    /// <summary>Zur nächsten (+1) oder vorherigen (-1) App wechseln, die gerade Medien hat.</summary>
    public async Task SwitchAsync(int delta)
    {
        if (_manager is null) return;
        var all = _manager.GetSessions().ToList();
        if (all.Count < 2) return;
        int i = _session is null ? 0 : all.FindIndex(x => x.SourceAppUserModelId == _session.SourceAppUserModelId);
        i = ((i < 0 ? 0 : i) + delta + all.Count) % all.Count;
        _chosen = all[i].SourceAppUserModelId;
        await AttachAsync();
    }

    /// <summary>Spulen (Position ab Anfang). Nicht jede App erlaubt das – dann passiert nichts.</summary>
    public async Task<bool> SeekAsync(TimeSpan position)
    {
        if (_session is not { } s) return false;
        try
        {
            var tl = s.GetTimelineProperties();
            return await s.TryChangePlaybackPositionAsync((tl.StartTime + position).Ticks);
        }
        catch (Exception) { return false; }
    }

    /// <summary>
    /// Welche Sitzung gezeigt wird: die selbst gewählte, sonst eine, die gerade spielt (Windows meldet oft
    /// die zuletzt aktive, auch wenn sie pausiert ist), sonst die von Windows.
    /// </summary>
    private GlobalSystemMediaTransportControlsSession? Pick()
    {
        if (_manager is null) return null;
        var all = _manager.GetSessions().ToList();
        _count = Math.Max(1, all.Count);
        GlobalSystemMediaTransportControlsSession? pick = null;
        if (_chosen is not null) pick = all.FirstOrDefault(x => x.SourceAppUserModelId == _chosen);
        if (pick is null) _chosen = null;
        pick ??= all.FirstOrDefault(x => IsPlaying(x)) ?? _manager.GetCurrentSession() ?? all.FirstOrDefault();
        _index = pick is null ? 0 : Math.Max(0, all.FindIndex(x => x.SourceAppUserModelId == pick.SourceAppUserModelId));
        return pick;
    }

    private static bool IsPlaying(GlobalSystemMediaTransportControlsSession s)
    {
        try { return s.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing; }
        catch (Exception) { return false; }
    }

    private void Detach()
    {
        if (_session is null) return;
        _session.MediaPropertiesChanged -= OnMediaChanged;
        _session.PlaybackInfoChanged -= OnPlaybackChanged;
        _session.TimelinePropertiesChanged -= OnTimelineChanged;
        _session = null;
    }

    private async Task AttachAsync()
    {
        if (_disposed) return;
        Detach();
        _session = Pick();
        if (_session is not null)
        {
            _session.MediaPropertiesChanged += OnMediaChanged;
            _session.PlaybackInfoChanged += OnPlaybackChanged;
            _session.TimelinePropertiesChanged += OnTimelineChanged;
        }
        await PublishAsync();
    }

    private void OnMediaChanged(GlobalSystemMediaTransportControlsSession s, MediaPropertiesChangedEventArgs e) => _ = PublishAsync();
    private void OnPlaybackChanged(GlobalSystemMediaTransportControlsSession s, PlaybackInfoChangedEventArgs e) => PublishTimeline();

    /// <summary>Die Abspielposition ändert sich alle paar Sekunden – dafür wird nichts neu geladen.</summary>
    private void OnTimelineChanged(GlobalSystemMediaTransportControlsSession s, TimelinePropertiesChangedEventArgs e) => PublishTimeline();

    private void PublishTimeline()
    {
        if (_disposed || _session is not { } s || _last is null) { _ = PublishAsync(); return; }
        try
        {
            var (position, duration, updated) = Timeline(s);
            bool playing = s.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            // Spielt die gezeigte App nicht mehr, eine andere aber schon: dorthin wechseln (außer man hat selbst gewählt)
            if (!playing && _chosen is null && _manager?.GetSessions().Any(x => x.SourceAppUserModelId != s.SourceAppUserModelId && IsPlaying(x)) == true) { _ = AttachAsync(); return; }
            _last = _last with { IsPlaying = playing, Position = position, Duration = duration, Updated = updated, Index = _index, Count = _count };
            Changed?.Invoke(_last);
        }
        catch (Exception) { }
    }

    private static bool CanSeek(GlobalSystemMediaTransportControlsSession s)
    {
        try { return s.GetPlaybackInfo().Controls.IsPlaybackPositionEnabled; }
        catch (Exception) { return false; }
    }

    private static (TimeSpan position, TimeSpan duration, DateTime updated) Timeline(GlobalSystemMediaTransportControlsSession s)
    {
        try
        {
            var tl = s.GetTimelineProperties();
            return (tl.Position - tl.StartTime, tl.EndTime - tl.StartTime, tl.LastUpdatedTime.LocalDateTime);
        }
        catch (Exception) { return default; }
    }

    private async Task PublishAsync()
    {
        int version = ++_version;
        var s = _session;
        if (_disposed) return;
        if (s is null) { _last = null; Changed?.Invoke(null); return; }
        try
        {
            var props = await s.TryGetMediaPropertiesAsync();
            if (_disposed || version != _version) return; // eine neuere Abfrage ist schon unterwegs
            if (props is null) return; // die App hat die Wiedergabe gerade beendet
            var app = s.SourceAppUserModelId ?? "";
            if (app.Contains('!')) app = app[..app.IndexOf('!')];
            var key = $"{props.Title}|{props.Artist}|{app}";
            if (key != _artKey)
            {
                _artKey = key;
                _art = props.Thumbnail is null ? null : await LoadArtAsync(props.Thumbnail);
                if (_disposed || version != _version) return;
            }
            var (position, duration, updated) = Timeline(s);
            _last = new MediaInfo(props.Title ?? "", props.Artist ?? "", Path.GetFileNameWithoutExtension(app),
                s.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing, _art, position, duration, updated,
                _index, _count, CanSeek(s));
            Changed?.Invoke(_last);
        }
        // „Gerät nicht bereit“: die App wechselt gerade den Titel, das nächste Ereignis bringt ihn
        catch (System.Runtime.InteropServices.COMException ex) when ((uint)ex.HResult == 0x80070015) { }
        catch (Exception ex)
        {
            Log.Warn("Medieninfo nicht lesbar", ex);
        }
    }

    /// <summary>Cover laden. Schlägt es fehl, gibt es eben kein Cover – Titel und Steuerung gehen trotzdem.</summary>
    private static async Task<ImageSource?> LoadArtAsync(global::Windows.Storage.Streams.IRandomAccessStreamReference thumbnail)
    {
        try
        {
            using var stream = await thumbnail.OpenReadAsync();
            using var net = stream.AsStreamForRead();
            using var ms = new MemoryStream();
            await net.CopyToAsync(ms);
            ms.Position = 0;
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.StreamSource = ms;
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 160;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch (Exception) { return null; }
    }

    public async Task<bool> PlayPauseAsync() => _session is not null && await _session.TryTogglePlayPauseAsync();
    public async Task<bool> NextAsync() => _session is not null && await _session.TrySkipNextAsync();
    public async Task<bool> PreviousAsync() => _session is not null && await _session.TrySkipPreviousAsync();

    public void Dispose()
    {
        _disposed = true;
        Detach();
        if (_manager is not null) { _manager.CurrentSessionChanged -= OnSessionChanged; _manager.SessionsChanged -= OnSessionsChanged; }
        _manager = null;
        _last = null;
        _art = null;
    }
}
