using System.Windows;

namespace GlassDesk.App.Services;

/// <summary>
/// Eine gemeinsame Medien-Verbindung für Widget und Dynamic Island. Sie läuft nur,
/// solange etwas sie braucht, und wird danach wieder freigegeben.
/// </summary>
public static class MediaHub
{
    private static MediaService? _service;
    private static int _users;

    public static MediaInfo? Current { get; private set; }
    public static event Action? Changed;

    public static void Acquire()
    {
        if (_users++ > 0) return;
        _service = new MediaService();
        _service.Changed += OnChanged;
        _ = _service.StartAsync();
    }

    public static void Release()
    {
        if (_users == 0 || --_users > 0) return;
        if (_service is not null) { _service.Changed -= OnChanged; _service.Dispose(); }
        _service = null;
        Current = null;
    }

    private static void OnChanged(MediaInfo? info) => Application.Current?.Dispatcher.BeginInvoke(() =>
    {
        Current = _service is null ? null : info;
        Changed?.Invoke();
    });

    public static Task<bool> PlayPauseAsync() => _service?.PlayPauseAsync() ?? Task.FromResult(false);
    public static Task<bool> NextAsync() => _service?.NextAsync() ?? Task.FromResult(false);
    public static Task<bool> PreviousAsync() => _service?.PreviousAsync() ?? Task.FromResult(false);
    public static Task SwitchAsync(int delta) => _service?.SwitchAsync(delta) ?? Task.CompletedTask;
    public static Task<bool> SeekAsync(TimeSpan position) => _service?.SeekAsync(position) ?? Task.FromResult(false);
}
