using System.Threading;
using System.Threading.Tasks;
using m4xmudovv.Models;
using m4xmudovv.Services;

namespace m4xmudovv.Linux.Services.Platform;

/// <summary>Wallpapers on Hyprland: static images through hyprpaper IPC, video through mpvpaper.</summary>
internal sealed class HyprlandWallpaperBackend : WallpaperBackendBase
{
    private readonly string? _hyprctl;
    private readonly string? _mpvpaper;

    public HyprlandWallpaperBackend(string? hyprctl, string? mpvpaper, string? limitation)
        : base("Hyprland (hyprpaper)", hyprctl is not null, mpvpaper is not null, false, limitation)
    {
        _hyprctl = hyprctl;
        _mpvpaper = mpvpaper;
    }

    protected override async Task<WallpaperApplyResult> ApplyCoreAsync(
        WallpaperItem wallpaper,
        WallpaperApplyOptions options,
        CancellationToken cancellationToken)
    {
        if (wallpaper.Type == WallpaperType.Video)
        {
            if (_mpvpaper is null)
                return WallpaperApplyResult.Fail(Limitation ?? "mpvpaper is not installed.");

            return await StartMpvpaperAsync(wallpaper, options, _mpvpaper, cancellationToken).ConfigureAwait(false);
        }

        if (_hyprctl is null)
            return WallpaperApplyResult.Fail(Limitation ?? "hyprctl is not installed.");

        StopHelpers();

        var preload = await RunToolAsync(_hyprctl,
            ["hyprpaper", "preload", wallpaper.FilePath], cancellationToken).ConfigureAwait(false);
        if (!preload.Succeeded)
            return WallpaperApplyResult.FailWithLog(
                $"hyprpaper did not preload “{wallpaper.Title}”. Make sure hyprpaper is installed and running.\n\n{preload.Describe()}");

        // An empty monitor name applies the image to every output.
        var apply = await RunToolAsync(_hyprctl,
            ["hyprpaper", "wallpaper", "," + wallpaper.FilePath], cancellationToken).ConfigureAwait(false);
        if (!apply.Succeeded)
            return WallpaperApplyResult.FailWithLog($"hyprpaper did not apply “{wallpaper.Title}”.\n\n{apply.Describe()}");

        var unload = await RunToolAsync(_hyprctl,
            ["hyprpaper", "unload", "unused"], cancellationToken).ConfigureAwait(false);
        if (!unload.Succeeded)
            AppLog.Warn($"hyprpaper unload unused failed: {unload.Describe()}");

        var message = $"Hyprland wallpaper set to “{wallpaper.Title}” on all outputs.";
        AppLog.Info("=== Image wallpaper OK via hyprpaper: " + message);
        return WallpaperApplyResult.Ok(message);
    }
}
