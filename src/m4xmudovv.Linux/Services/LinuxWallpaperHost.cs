using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using m4xmudovv.Linux.Services.Platform;
using m4xmudovv.Models;
using m4xmudovv.Services;

namespace m4xmudovv.Linux.Services;

/// <summary>
/// Linux wallpaper host: detects one compositor-specific backend at construction time and delegates every
/// operation to it. Detection is logged once so support reports can explain what was chosen and why.
/// </summary>
public sealed class LinuxWallpaperHost : ILinuxWallpaperHost
{
    private readonly IWallpaperBackend _backend;

    public LinuxWallpaperHost()
    {
        var selection = LinuxBackendFactory.Detect();
        _backend = selection.Backend;

        var desktop = Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP");
        if (string.IsNullOrWhiteSpace(desktop)) desktop = selection.Desktop;

        Capabilities = new LinuxCapabilities(
            selection.SessionType,
            desktop!,
            _backend.Name,
            _backend.SupportsImages,
            _backend.SupportsVideo,
            _backend.SupportsHtml,
            Summarize(_backend),
            _backend.Limitation);

        AppLog.Info(
            $"Linux wallpaper backend: session={Capabilities.SessionType}, desktop={Capabilities.Desktop}, " +
            $"backend={Capabilities.BackendName}, images={Capabilities.SupportsImages}, " +
            $"video={Capabilities.SupportsVideo}, html={Capabilities.SupportsHtml}, " +
            $"limitation={Capabilities.Limitation ?? "none"}");
    }

    public LinuxCapabilities Capabilities { get; }

    public async Task<WallpaperApplyResult> ApplyAsync(
        WallpaperItem wallpaper,
        WallpaperApplyOptions options,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await _backend.ApplyAsync(wallpaper, options, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return WallpaperApplyResult.Fail($"Applying “{wallpaper.Title}” was cancelled.");
        }
        catch (Exception exception)
        {
            AppLog.Error("The Linux wallpaper host failed unexpectedly.", exception);
            return WallpaperApplyResult.FailWithLog($"The Linux wallpaper host failed: {exception.Message}");
        }
    }

    public async Task PauseAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await _backend.PauseAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            AppLog.Warn("Pausing the Linux wallpaper failed.", exception);
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await _backend.StopAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            AppLog.Warn("Stopping the Linux wallpaper failed.", exception);
        }
    }

    public void Shutdown()
    {
        try
        {
            _backend.Shutdown();
            AppLog.Info("Linux wallpaper helpers stopped for application shutdown.");
        }
        catch (Exception exception)
        {
            AppLog.Warn("Shutting down the Linux wallpaper host failed.", exception);
        }
    }

    private static string Summarize(IWallpaperBackend backend)
    {
        var types = new List<string>();
        if (backend.SupportsImages) types.Add("images");
        if (backend.SupportsVideo) types.Add("video");
        if (backend.SupportsHtml) types.Add("HTML");

        return types.Count == 0
            ? $"{backend.Name} cannot apply wallpapers in this session."
            : $"{backend.Name} supports {string.Join(", ", types)}.";
    }
}
