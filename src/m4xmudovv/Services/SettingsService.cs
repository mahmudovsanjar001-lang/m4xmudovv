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
        if (_store.IsFirstRun) ApplyFirstRunDefaults();
        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _saveTimer.Tick += (_, _) => Flush();
    }

    public AppSettings Settings { get; }

    /// <summary>True when settings.json did not exist, i.e. this is the very first launch on this PC.</summary>
    public bool IsFirstRun => _store.IsFirstRun;

    /// <summary>
    /// Fresh install only: enables the safe General switches and registers the startup entry, then writes
    /// settings.json once so later launches treat the state as the user's own. An existing settings.json is
    /// loaded as-is and never passes through here.
    /// </summary>
    private void ApplyFirstRunDefaults()
    {
        Settings.ApplyFirstRunDefaults();

        // "Start with Windows" needs the registry entry to exist; the saved flag follows what Windows reports.
        var startup = StartupRegistration.SetEnabled(true);
        Settings.StartWithWindows = startup.Success && startup.State.IsEnabled;

        if (!_store.Save(Settings))
            AppLog.Warn("First-run defaults could not be written to settings.json.");
        else
            AppLog.Info($"First-run defaults applied (start with Windows={Settings.StartWithWindows}).");
    }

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
