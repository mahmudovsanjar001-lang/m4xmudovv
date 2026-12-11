using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using m4xmudovv.Services;

namespace m4xmudovv;

public partial class App : Application
{
    private SingleInstance? _instance;
    private SettingsService? _settingsService;
    private ThemeService? _themeService;
    private MainWindow? _mainWindow;
    private bool _reportedUnhandledUiException;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // A single failing async-void handler or timer tick must not silently terminate the whole app.
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            AppLog.Error("Unhandled application exception.", args.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            AppLog.Error("Unobserved task exception.", args.Exception);
            args.SetObserved();
        };

        var startupTimer = Stopwatch.StartNew();
        AppLog.Info("Startup phase: WPF application initialized.");

        // Elevated helper mode (lock-screen registry fallback): no UI, no single-instance check, just do the job and exit.
        if (e.Args.Length > 0 && (e.Args[0].Equals(LockScreenWallpaperService.SetCommand, StringComparison.OrdinalIgnoreCase) ||
                                  e.Args[0].Equals(LockScreenWallpaperService.ClearCommand, StringComparison.OrdinalIgnoreCase)))
        {
            Shutdown(LockScreenWallpaperService.RunElevatedCommand(e.Args));
            return;
        }

        // Only one copy may run: a second launch just asks the first one to show itself (it may be in the tray).
        _instance = new SingleInstance("m4xmudovv");
        if (!_instance.IsFirst)
        {
            _instance.SignalFirstInstance();
            Shutdown();
            return;
        }

        // Video wallpaper windows are extra top-level windows, and the main window may stay hidden in the tray:
        // the app lives and dies with the main window, not with "the last window".
        ShutdownMode = ShutdownMode.OnMainWindowClose;

        _settingsService = new SettingsService();
        var settings = _settingsService.Settings;

        // The language catalog is ready before any window is created, so the first frame is already translated.
        LocalizationService.Initialize(settings.Language);

        // Theme first, so the window never flashes in the wrong colours.
        _themeService = new ThemeService();
        _themeService.Apply(settings.Theme);

        // Windows is the source of truth for "Start with Windows": if the entry was removed or disabled outside the app
        // (Task Manager, Settings > Startup apps) the saved value follows it, and a stale path is repaired.
        var startup = StartupRegistration.Synchronize();
        if (settings.StartWithWindows != startup.IsEnabled)
        {
            settings.StartWithWindows = startup.IsEnabled;
            _settingsService.ScheduleSave();
        }

        var startedFromWindows = e.Args.Any(arg => string.Equals(arg, "--startup", StringComparison.OrdinalIgnoreCase));
        _mainWindow = new MainWindow(_settingsService, _themeService, startedFromWindows);
        MainWindow = _mainWindow;
        AppLog.Info($"Startup phase: MainWindow constructed in {startupTimer.ElapsedMilliseconds} ms; startedFromWindows={startedFromWindows}.");
        _instance.ListenForSignal(() => Dispatcher.BeginInvoke(new Action(() => _mainWindow?.ShowFromTray())));

        SessionEnding += (_, _) => _mainWindow?.PrepareForExit();   // never block a Windows sign-out by hiding to the tray

        // On a fresh install the safe General defaults turn on "start minimized", but the very first launch must be
        // visible: hiding into the tray before the user has ever seen the window would look like nothing happened.
        var hideOnStart = (settings.StartMinimizedToTray && !_settingsService.IsFirstRun) || startedFromWindows;
        if (hideOnStart) _mainWindow.StartInTray();
        else _mainWindow.Show();
        AppLog.Info($"Startup phase: tray/window requested at {startupTimer.ElapsedMilliseconds} ms.");
        try
        {
            var sinceProcessStart = (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds;
            AppLog.Info($"Startup phase: main window ready {sinceProcessStart:F0} ms after process start.");
        }
        catch (Exception)
        {
            // StartTime can be unavailable in restricted environments; the per-phase timings above are enough.
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        AppLog.Error("Unhandled UI exception.", e.Exception);
        if (!_reportedUnhandledUiException)
        {
            _reportedUnhandledUiException = true;
            try
            {
                MessageBox.Show(
                    LocalizationService.F("app.unhandled", AppLog.LogPath),
                    "m4xmudovv", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch (Exception)
            {
                // Never let the error dialog itself crash the handler.
            }
        }
        e.Handled = true;   // keep the tray/wallpaper alive; the failure is logged and reported once
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _mainWindow?.Cleanup();
        _themeService?.Dispose();
        _settingsService?.Flush();
        _instance?.Dispose();
        base.OnExit(e);
    }
}
