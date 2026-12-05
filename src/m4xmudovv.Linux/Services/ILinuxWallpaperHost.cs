using m4xmudovv.Services;

namespace m4xmudovv.Linux.Services;

/// <summary>
/// What this Linux session can actually do. Desktop wallpaper control is compositor-specific:
/// there is no single cross-desktop API, so the app reports its capabilities honestly instead of
/// silently pretending that a video wallpaper was applied.
/// </summary>
public sealed record LinuxCapabilities(
    string SessionType,      // "wayland", "x11", or "none" for a headless/tty launch
    string Desktop,          // "GNOME", "KDE", "Hyprland", "sway", ...
    string BackendName,      // human-readable backend, e.g. "GNOME (gsettings)"
    bool SupportsImages,
    bool SupportsVideo,
    bool SupportsHtml,
    string Summary,
    string? Limitation);

/// <summary>Linux implementation of the shell boundary. Renderer-specific work stays behind it.</summary>
public interface ILinuxWallpaperHost : IWallpaperHost
{
    LinuxCapabilities Capabilities { get; }

    /// <summary>Kills helper processes and restores nothing; called on application shutdown.</summary>
    void Shutdown();
}
