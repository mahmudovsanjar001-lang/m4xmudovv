using System.Threading;
using System.Threading.Tasks;
using m4xmudovv.Models;
using m4xmudovv.Services;

namespace m4xmudovv.Linux.Services.Platform;

/// <summary>
/// One desktop-environment integration. Linux has no single wallpaper API, so every supported session
/// (GNOME, KDE, Hyprland, sway/wlroots, plain X11) gets its own implementation.
/// </summary>
public interface IWallpaperBackend
{
    /// <summary>Human-readable name shown in the UI, for example "GNOME (gsettings)".</summary>
    string Name { get; }

    bool SupportsImages { get; }
    bool SupportsVideo { get; }
    bool SupportsHtml { get; }

    /// <summary>Actionable explanation when a wallpaper type is not supported on this desktop.</summary>
    string? Limitation { get; }

    Task<WallpaperApplyResult> ApplyAsync(WallpaperItem wallpaper, WallpaperApplyOptions options, CancellationToken cancellationToken);

    Task PauseAsync(CancellationToken cancellationToken);
    Task StopAsync(CancellationToken cancellationToken);

    /// <summary>Releases helper processes when the application exits.</summary>
    void Shutdown();
}
