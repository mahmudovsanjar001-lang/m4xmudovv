using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using m4xmudovv.Models;
using m4xmudovv.Services;

namespace m4xmudovv.Linux.Services.Platform;

/// <summary>Static wallpapers on GNOME through the <c>gsettings</c> background schema.</summary>
internal sealed class GnomeWallpaperBackend : WallpaperBackendBase
{
    private const string BackgroundSchema = "org.gnome.desktop.background";
    private readonly string? _gsettings;

    public GnomeWallpaperBackend(string? gsettings, string? limitation)
        : base("GNOME (gsettings)", gsettings is not null, false, false, limitation)
    {
        _gsettings = gsettings;
    }

    protected override async Task<WallpaperApplyResult> ApplyCoreAsync(
        WallpaperItem wallpaper,
        WallpaperApplyOptions options,
        CancellationToken cancellationToken)
    {
        if (_gsettings is null)
            return WallpaperApplyResult.Fail(Limitation ?? "gsettings is not available.");

        string uri;
        try
        {
            uri = new Uri(Path.GetFullPath(wallpaper.FilePath)).AbsoluteUri;
        }
        catch (Exception exception)
        {
            return WallpaperApplyResult.FailWithLog($"The image path “{wallpaper.FilePath}” is not a valid file URI: {exception.Message}");
        }

        var picture = await RunToolAsync(_gsettings,
            ["set", BackgroundSchema, "picture-uri", uri], cancellationToken).ConfigureAwait(false);
        if (!picture.Succeeded)
            return WallpaperApplyResult.FailWithLog($"GNOME rejected the wallpaper URI.\n\n{picture.Describe()}");

        // Dark mode uses a separate key on current GNOME releases. Failure is non-fatal on older versions.
        var dark = await RunToolAsync(_gsettings,
            ["set", BackgroundSchema, "picture-uri-dark", uri], cancellationToken).ConfigureAwait(false);
        if (!dark.Succeeded)
            AppLog.Warn($"GNOME picture-uri-dark was not set: {dark.Describe()}");

        var pictureOptions = FitMode(options.FitMode);
        var fit = await RunToolAsync(_gsettings,
            ["set", BackgroundSchema, "picture-options", pictureOptions], cancellationToken).ConfigureAwait(false);
        if (!fit.Succeeded)
            AppLog.Warn($"GNOME picture-options was not set to '{pictureOptions}': {fit.Describe()}");

        var message = $"GNOME wallpaper set to “{wallpaper.Title}” ({pictureOptions}).";
        AppLog.Info("=== Image wallpaper OK via gsettings: " + message);
        return WallpaperApplyResult.Ok(message);
    }

    // org.gnome.desktop.background picture-options accepts: none, wallpaper, centered, scaled,
    // stretched, zoom, spanned. "scaled" is the fit-to-screen value; there is no "fit" choice.
    private static string FitMode(WallpaperFitMode fit) => fit switch
    {
        WallpaperFitMode.Fit => "scaled",
        WallpaperFitMode.Stretch => "stretched",
        WallpaperFitMode.Center => "centered",
        WallpaperFitMode.Span => "spanned",
        _ => "zoom"
    };
}
