using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using m4xmudovv.Models;
using m4xmudovv.Services;

namespace m4xmudovv.Linux.Services.Platform;

/// <summary>Wallpapers on sway and other wlroots compositors: images through swww, video through mpvpaper.</summary>
internal sealed class SwayWallpaperBackend : WallpaperBackendBase
{
    private readonly string? _swww;
    private readonly string? _mpvpaper;

    public SwayWallpaperBackend(string? swww, string? mpvpaper, string? limitation)
        : base("sway/wlroots (swww)", swww is not null, mpvpaper is not null, false, limitation)
    {
        _swww = swww;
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

        if (_swww is null)
            return WallpaperApplyResult.Fail(Limitation ?? "swww is not installed.");

        StopHelpers();

        var arguments = new List<string> { "img", wallpaper.FilePath, "--transition-type", "none" };
        if (ResizeMode(options.FitMode) is { } resize) arguments.AddRange(["--resize", resize]);

        var result = await RunToolAsync(_swww, arguments, cancellationToken).ConfigureAwait(false);
        if (!result.Succeeded)
            return WallpaperApplyResult.FailWithLog(
                $"swww did not apply “{wallpaper.Title}”. Make sure swww-daemon is running.\n\n{result.Describe()}");

        var message = $"sway wallpaper set to “{wallpaper.Title}” ({options.FitMode}).";
        AppLog.Info("=== Image wallpaper OK via swww: " + message);
        return WallpaperApplyResult.Ok(message);
    }

    private static string? ResizeMode(WallpaperFitMode fit) => fit switch
    {
        WallpaperFitMode.Fill => "crop",
        WallpaperFitMode.Fit => "fit",
        WallpaperFitMode.Stretch => "stretch",
        // swww only accepts no|crop|fit|stretch; "no" keeps the image at its native size and centres it.
        WallpaperFitMode.Center => "no",
        // One image across every output is the compositor-native default, which crops to each output.
        _ => "crop"
    };
}
