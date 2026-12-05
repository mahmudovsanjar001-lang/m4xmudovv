using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Threading;
using m4xmudovv.Linux.Services;
using m4xmudovv.Linux.ViewModels;
using m4xmudovv.Linux.Views;
using m4xmudovv.Services;

namespace m4xmudovv.Linux;

public partial class App : Application
{
    private TrayIcon? _tray;
    private bool _quitting;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var settingsService = new LinuxSettingsService();
            var libraryStore = new WallpaperLibraryStore();
            var wallpaperHost = new LinuxWallpaperHost();

            var viewModel = new MainViewModel(settingsService, libraryStore, wallpaperHost);
            var window = new MainWindow { DataContext = viewModel };
            desktop.MainWindow = window;

            CreateTrayIcon(desktop, window);

            // A second launch asks this instance to surface its window instead of starting another copy.
            Program.Instance?.ListenForSignal(() => Dispatcher.UIThread.Post(() => ShowWindow(window)));

            // With a working tray icon, the user can opt in to keeping the wallpaper running when the window
            // is closed. Otherwise the default OnLastWindowClose shuts the app down, exactly like the toggle says.
            var trayUsable = _tray is not null && IsTrayUsableOnThisSession();
            viewModel.IsTrayAvailable = trayUsable;
            if (trayUsable)
            {
                window.Closing += (_, e) =>
                {
                    if (_quitting || !viewModel.Settings.MinimizeToTrayOnClose) return;
                    e.Cancel = true;
                    window.Hide();
                };
            }

            // Save pending settings when the user quits, so a slider change is never lost. The window is still
            // open at this point, so persist its current bounds before flushing (scheduled saves never tick
            // once the dispatcher shuts down).
            desktop.ShutdownRequested += (_, _) =>
            {
                _quitting = true;
                window.SaveBoundsNow();
                wallpaperHost.Shutdown();
                settingsService.Flush();
                // The tray icon is deliberately not disposed here: Avalonia's Linux status-notifier item tears
                // down its D-Bus connection asynchronously, and a message arriving after the dispatcher has
                // stopped throws on a thread-pool thread and takes the process down with it. The process is
                // exiting anyway, which closes the connection and removes the icon.
                _tray = null;
            };
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void CreateTrayIcon(IClassicDesktopStyleApplicationLifetime desktop, Window window)
    {
        try
        {
            _tray = new TrayIcon
            {
                Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://m4xmudovv.Linux/Assets/m4xmudovv-logo.png"))),
                ToolTipText = "m4xmudovv",
                IsVisible = true
            };

            var menu = new NativeMenu();
            var open = new NativeMenuItem("Open m4xmudovv");
            open.Click += (_, _) => ShowWindow(window);
            var quit = new NativeMenuItem("Quit");
            quit.Click += (_, _) =>
            {
                _quitting = true;
                desktop.Shutdown();
            };

            menu.Items.Add(open);
            menu.Items.Add(new NativeMenuItemSeparator());
            menu.Items.Add(quit);
            _tray.Menu = menu;
            _tray.Clicked += (_, _) => ShowWindow(window);
        }
        catch (Exception ex)
        {
            // Some desktops do not provide a status-notifier host. The app still works without a tray icon.
            AppLog.Warn("Could not create the tray icon on this desktop.", ex);
        }
    }

    private static bool IsTrayUsableOnThisSession()
    {
        // Avalonia 11's X11 tray icon object is created successfully even though its XEmbed implementation is a
        // no-op, so accepting that as "usable" would hide the window with no way to bring it back.
        var session = Environment.GetEnvironmentVariable("XDG_SESSION_TYPE");
        return !string.Equals(session, "x11", StringComparison.OrdinalIgnoreCase);
    }

    private static void ShowWindow(Window window)
    {
        window.Show();
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
    }
}
