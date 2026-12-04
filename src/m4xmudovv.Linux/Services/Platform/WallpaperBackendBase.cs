using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using m4xmudovv.Models;
using m4xmudovv.Services;

namespace m4xmudovv.Linux.Services.Platform;

/// <summary>
/// Shared plumbing for all Linux wallpapers: serialises applies, rejects unsupported types with the backend's
/// limitation text, validates files, owns long-running helper processes and converts every expected failure into a
/// <see cref="WallpaperApplyResult"/> instead of an exception.
/// </summary>
internal abstract class WallpaperBackendBase : IWallpaperBackend
{
    private readonly SemaphoreSlim _applyGate = new(1, 1);
    private readonly object _helperGate = new();
    private readonly List<ManagedProcess> _helpers = new();
    private bool _helpersPaused;

    protected WallpaperBackendBase(string name, bool supportsImages, bool supportsVideo, bool supportsHtml, string? limitation)
    {
        Name = name;
        SupportsImages = supportsImages;
        SupportsVideo = supportsVideo;
        SupportsHtml = supportsHtml;
        Limitation = limitation;
    }

    public string Name { get; }
    public bool SupportsImages { get; }
    public bool SupportsVideo { get; }
    public bool SupportsHtml { get; }
    public string? Limitation { get; }

    public async Task<WallpaperApplyResult> ApplyAsync(
        WallpaperItem wallpaper,
        WallpaperApplyOptions options,
        CancellationToken cancellationToken)
    {
        try
        {
            await _applyGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return WallpaperApplyResult.Fail("Applying the wallpaper was cancelled before it started.");
        }

        try
        {
            AppLog.Info($"ApplyAsync ({Name}): title='{wallpaper.Title}' type={wallpaper.Type} fit={options.FitMode} path='{wallpaper.FilePath}'");

            if (UnsupportedReason(wallpaper.Type) is { } reason)
            {
                AppLog.Info($"Unsupported wallpaper type {wallpaper.Type} for {Name}: {reason}");
                return WallpaperApplyResult.Fail(reason);
            }

            var fileProblem = ValidateFile(wallpaper);
            if (fileProblem is not null) return fileProblem;

            return await ApplyCoreAsync(wallpaper, options, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return WallpaperApplyResult.Fail($"Applying “{wallpaper.Title}” was cancelled.");
        }
        catch (Exception exception)
        {
            AppLog.Error($"Unexpected failure while applying '{wallpaper.Title}' with {Name}.", exception);
            return WallpaperApplyResult.FailWithLog($"Applying “{wallpaper.Title}” with {Name} failed: {exception.Message}");
        }
        finally
        {
            _applyGate.Release();
        }
    }

    /// <summary>Backend-specific apply. The base class has already checked support, the file and cancellation.</summary>
    protected abstract Task<WallpaperApplyResult> ApplyCoreAsync(
        WallpaperItem wallpaper,
        WallpaperApplyOptions options,
        CancellationToken cancellationToken);

    private string? UnsupportedReason(WallpaperType type) => type switch
    {
        WallpaperType.Image when !SupportsImages => Limitation ?? $"Images are not supported by {Name}.",
        WallpaperType.Video when !SupportsVideo => Limitation ?? $"Video wallpapers are not supported by {Name}.",
        WallpaperType.Html when !SupportsHtml => Limitation ?? $"HTML wallpapers are not supported by {Name}.",
        _ => null
    };

    private static WallpaperApplyResult? ValidateFile(WallpaperItem wallpaper)
    {
        if (string.IsNullOrWhiteSpace(wallpaper.FilePath))
            return WallpaperApplyResult.FailWithLog($"“{wallpaper.Title}” has no file path stored in the library.");

        try
        {
            if (!File.Exists(wallpaper.FilePath))
                return WallpaperApplyResult.FailWithLog($"“{wallpaper.Title}” is missing from disk: {wallpaper.FilePath}");
        }
        catch (Exception exception)
        {
            return WallpaperApplyResult.FailWithLog($"The path of “{wallpaper.Title}” could not be read: {exception.Message}");
        }

        return null;
    }

    /// <summary>Runs a short-lived helper and returns its result without throwing.</summary>
    protected static Task<ToolResult> RunToolAsync(
        string executable,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken,
        TimeSpan? timeout = null) =>
        ProcessRunner.RunAsync(executable, arguments, cancellationToken, timeout);

    /// <summary>Starts a long-running helper and tracks it for pause and teardown.</summary>
    protected ManagedProcess? StartHelper(string executable, IReadOnlyList<string> arguments, bool canPause)
    {
        var process = ManagedProcess.Start(executable, arguments, canPause);
        if (process is not null)
        {
            lock (_helperGate)
            {
                _helpers.Add(process);
            }
            AppLog.Info($"Started helper '{executable}' (pid {GetPid(process)}).");
        }
        return process;
    }

    /// <summary>Returns a failure when a helper exits immediately, otherwise <see langword="null"/>.</summary>
    protected static async Task<WallpaperApplyResult?> WaitForEarlyExitAsync(
        ManagedProcess process,
        string wallpaperTitle,
        CancellationToken cancellationToken)
    {
        await Task.Delay(450, cancellationToken).ConfigureAwait(false);
        if (process.IsRunning) return null;

        var diagnostics = process.Diagnostics;
        var detail = string.IsNullOrWhiteSpace(diagnostics) ? "The helper exited immediately without an error message." : diagnostics;
        return WallpaperApplyResult.FailWithLog($"The video wallpaper “{wallpaperTitle}” stopped immediately.\n\n{detail}");
    }

    /// <summary>Stops and disposes every helper. Safe to call repeatedly and after a helper already exited.</summary>
    protected void StopHelpers()
    {
        ManagedProcess[] snapshot;
        lock (_helperGate)
        {
            snapshot = _helpers.ToArray();
            _helpers.Clear();
            _helpersPaused = false;
        }

        foreach (var helper in snapshot)
        {
            helper.Stop();
            helper.Dispose();
        }
    }

    /// <summary>
    /// Starts <c>mpvpaper</c> on every output. Used by both wlroots-style backends; the mpv option string is a
    /// single argument, never a shell command.
    /// </summary>
    protected async Task<WallpaperApplyResult> StartMpvpaperAsync(
        WallpaperItem wallpaper,
        WallpaperApplyOptions options,
        string executable,
        CancellationToken cancellationToken)
    {
        StopHelpers();

        var mpvOptions = BuildMpvOptions(options);
        var helper = StartHelper(executable, ["-o", mpvOptions, "*", wallpaper.FilePath], canPause: true);
        if (helper is null)
            return WallpaperApplyResult.FailWithLog($"mpvpaper could not be started for “{wallpaper.Title}”.");

        var earlyFailure = await WaitForEarlyExitAsync(helper, wallpaper.Title, cancellationToken).ConfigureAwait(false);
        if (earlyFailure is not null) return earlyFailure;

        var message = $"Video wallpaper “{wallpaper.Title}” is playing on all outputs ({options.SpeedRatio:0.##}x, {(options.Volume <= 0 ? "muted" : "volume " + options.Volume.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture))}).";
        AppLog.Info("=== Video wallpaper OK via mpvpaper: " + message);
        return WallpaperApplyResult.Ok(message);
    }

    private static string BuildMpvOptions(WallpaperApplyOptions options)
    {
        var parts = new List<string> { "loop" };
        if (options.Volume <= 0)
        {
            parts.Add("--no-audio");
        }
        else
        {
            var volume = (int)Math.Round(Math.Clamp(options.Volume, 0, 1) * 100);
            parts.Add("--volume=" + volume.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        if (options.SpeedRatio > 0 && Math.Abs(options.SpeedRatio - 1.0) > 0.001)
            parts.Add("--speed=" + options.SpeedRatio.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));

        return string.Join(' ', parts);
    }

    public virtual Task PauseAsync(CancellationToken cancellationToken)
    {
        // There is no separate resume method in IWallpaperHost, so this toggles playback where the helper supports it.
        if (_helpersPaused)
        {
            var resumed = false;
            foreach (var helper in Snapshot())
                resumed |= helper.Resume();
            _helpersPaused = !resumed;
            AppLog.Info(resumed ? $"{Name}: helper playback resumed." : $"{Name}: nothing to resume.");
        }
        else
        {
            var paused = false;
            foreach (var helper in Snapshot())
                paused |= helper.Pause();
            _helpersPaused = paused;
            AppLog.Info(paused ? $"{Name}: helper playback paused." : $"{Name}: pause is not available for this backend.");
        }

        return Task.CompletedTask;
    }

    public virtual Task StopAsync(CancellationToken cancellationToken)
    {
        AppLog.Info($"{Name}: stopping wallpaper helpers.");
        StopHelpers();
        return Task.CompletedTask;
    }

    public virtual void Shutdown() => StopHelpers();

    private ManagedProcess[] Snapshot()
    {
        lock (_helperGate)
        {
            return _helpers.ToArray();
        }
    }

    private static int GetPid(ManagedProcess process)
    {
        try { return process.Id; }
        catch (Exception) { return -1; }
    }
}
