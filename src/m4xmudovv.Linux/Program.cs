using System;
using Avalonia;
using m4xmudovv.Services;

namespace m4xmudovv.Linux;

internal static class Program
{
    /// <summary>The running instance, so a second launch can ask this one to show its window.</summary>
    internal static SingleInstance? Instance { get; private set; }

    [STAThread]
    public static int Main(string[] args)
    {
        // Two copies would fight over library.json/settings.json and show two tray icons. The mutex is scoped to
        // a process session on Unix, so a copy started in another session also asks the running one to surface.
        Instance = new SingleInstance("m4xmudovv.linux");
        if (!Instance.IsFirst || Instance.TrySignalRunningInstance())
        {
            if (!Instance.IsFirst) Instance.SignalFirstInstance();
            Instance.Dispose();
            Instance = null;
            return 0;
        }

        try
        {
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            Instance?.Dispose();
            Instance = null;
        }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
