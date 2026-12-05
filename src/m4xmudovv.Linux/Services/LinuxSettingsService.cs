using System;
using Avalonia.Threading;
using m4xmudovv.Services;

namespace m4xmudovv.Linux.Services;

/// <summary>Avalonia counterpart of the WPF <c>SettingsService</c>: same settings.json format and debounce.</summary>
public sealed class LinuxSettingsService
{
    private readonly SettingsStore _store = new();
    private readonly DispatcherTimer _saveTimer;

    public LinuxSettingsService()
    {
        Settings = _store.Load();
        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _saveTimer.Tick += (_, _) => Flush();
    }

    public AppSettings Settings { get; }

    public void ScheduleSave()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    public bool Flush()
    {
        _saveTimer.Stop();
        var saved = _store.Save(Settings);
        if (!saved) AppLog.Warn("Settings could not be saved to disk.");
        return saved;
    }
}
