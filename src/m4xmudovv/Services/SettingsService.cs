using System;
using System.Windows.Threading;

namespace m4xmudovv.Services;

/// <summary>Loads and saves settings.json (atomic writes, debounced saving). Use from the UI thread.</summary>
public sealed class SettingsService
{
    private readonly SettingsStore _store = new();
    private readonly DispatcherTimer _saveTimer;

    public SettingsService()
    {
        Settings = _store.Load();
        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _saveTimer.Tick += (_, _) => Flush();
    }

    public AppSettings Settings { get; }

    /// <summary>Saves shortly after the last change, so dragging a slider does not hit the disk on every tick.</summary>
    public void ScheduleSave()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    /// <summary>Saves immediately. Returns false if the file could not be written.</summary>
    public bool Flush()
    {
        _saveTimer.Stop();
        return _store.Save(Settings);
    }
}
