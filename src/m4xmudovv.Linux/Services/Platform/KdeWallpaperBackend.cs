using System.Threading;
using System.Threading.Tasks;
using m4xmudovv.Models;
using m4xmudovv.Services;

namespace m4xmudovv.Linux.Services.Platform;

/// <summary>Static wallpapers on KDE Plasma through <c>plasma-apply-wallpaperimage</c>.</summary>
internal sealed class KdeWallpaperBackend : WallpaperBackendBase
{
    private readonly string? _plasmaApply;

    public KdeWallpaperBackend(string? plasmaApply, string? limitation)
        : base("KDE Plasma (plasma-apply-wallpaperimage)", plasmaApply is not null, false, false, limitation)
    {
        _plasmaApply = plasmaApply;
    }

    protected override async Task<WallpaperApplyResult> ApplyCoreAsync(
        WallpaperItem wallpaper,
        WallpaperApplyOptions options,
        CancellationToken cancellationToken)
    {
        if (_plasmaApply is null)
            return WallpaperApplyResult.Fail(Limitation ?? "plasma-apply-wallpaperimage is not available.");

        // Plasma applies its configured fit mode itself; the tool has no per-invocation fit switch.
        var result = await RunToolAsync(_plasmaApply, [wallpaper.FilePath], cancellationToken).ConfigureAwait(false);
        if (!result.Succeeded)
            return WallpaperApplyResult.FailWithLog($"KDE Plasma rejected the wallpaper.\n\n{result.Describe()}");

        var message = $"KDE Plasma wallpaper set to “{wallpaper.Title}”.";
        AppLog.Info("=== Image wallpaper OK via plasma-apply-wallpaperimage: " + message);
        return WallpaperApplyResult.Ok(message);
    }
}
