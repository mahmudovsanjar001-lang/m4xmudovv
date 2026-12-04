using System;
using System.Collections.Generic;

namespace m4xmudovv.Linux.Services.Platform;

/// <summary>The backend chosen for the current session together with the desktop it was inferred from.</summary>
public sealed record LinuxBackendSelection(string SessionType, string Desktop, IWallpaperBackend Backend);

/// <summary>
/// Detects the compositor once and returns a single honest backend. Detection uses the standard session variables
/// and <c>PATH</c> only; no backend is selected from a hardcoded installation prefix.
/// </summary>
public static class LinuxBackendFactory
{
    /// <summary>Detects the active session and returns the most specific backend that can run in it.</summary>
    public static LinuxBackendSelection Detect()
    {
        var session = Environment.GetEnvironmentVariable("XDG_SESSION_TYPE")?.Trim().ToLowerInvariant();
        var waylandDisplay = Environment.GetEnvironmentVariable("WAYLAND_DISPLAY");
        var x11Display = Environment.GetEnvironmentVariable("DISPLAY");
        var currentDesktop = Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP") ?? string.Empty;
        var kdeFullSession = Environment.GetEnvironmentVariable("KDE_FULL_SESSION");
        var hyprlandSignature = Environment.GetEnvironmentVariable("HYPRLAND_INSTANCE_SIGNATURE");
        var swaySocket = Environment.GetEnvironmentVariable("SWAYSOCK");

        var isWayland = session == "wayland" || !string.IsNullOrWhiteSpace(waylandDisplay);
        var isX11 = session == "x11" || (!isWayland && !string.IsNullOrWhiteSpace(x11Display));
        // The public capability model names the two graphical session families, so an unsupported tty session
        // is reported as x11 with an explicit "no session detected" limitation instead of inventing a third value.
        var sessionType = isWayland ? "wayland" : "x11";

        // Order is deliberate: a compositor-specific integration is always more capable than a generic fallback.
        if (Matches(currentDesktop, "hyprland") || (isWayland && !string.IsNullOrWhiteSpace(hyprlandSignature)))
        {
            var hyprctl = ExecutableLocator.Find("hyprctl");
            var mpvpaper = ExecutableLocator.Find("mpvpaper");
            var limitation = Join(
                hyprctl is null ? "Static wallpapers require hyprctl and hyprpaper; install the Hyprland utilities and run hyprpaper." : null,
                mpvpaper is null ? "Video wallpapers require mpvpaper to be installed." : null,
                "HTML wallpapers are not supported on Hyprland.");
            return new LinuxBackendSelection(sessionType, "Hyprland",
                new HyprlandWallpaperBackend(hyprctl, mpvpaper, limitation));
        }

        if (Matches(currentDesktop, "sway", "river", "wayfire", "labwc") ||
            (isWayland && !string.IsNullOrWhiteSpace(swaySocket)))
        {
            var swww = ExecutableLocator.Find("swww");
            var mpvpaper = ExecutableLocator.Find("mpvpaper");
            var limitation = Join(
                swww is null ? "Static wallpapers require swww; install swww and start swww-daemon." : null,
                mpvpaper is null ? "Video wallpapers require mpvpaper to be installed." : null,
                "HTML wallpapers are not supported on sway/wlroots.");
            return new LinuxBackendSelection(sessionType, DesktopName(currentDesktop, "sway"),
                new SwayWallpaperBackend(swww, mpvpaper, limitation));
        }

        if (Matches(currentDesktop, "gnome", "ubuntu:gnome", "unity"))
        {
            var gsettings = ExecutableLocator.Find("gsettings");
            var extensionNotice = "GNOME Shell does not expose a wallpaper layer; install a GNOME live-wallpaper extension";
            var limitation = gsettings is null
                ? Join("gsettings was not found on PATH; install glib2 to change GNOME wallpapers.", extensionNotice + ".", "HTML wallpapers need a dedicated HTML wallpaper tool.")
                : Join(extensionNotice + ".", "HTML wallpapers need a dedicated HTML wallpaper tool.");
            return new LinuxBackendSelection(sessionType, "GNOME",
                new GnomeWallpaperBackend(gsettings, limitation));
        }

        if (Matches(currentDesktop, "kde", "plasma") || string.Equals(kdeFullSession, "true", StringComparison.OrdinalIgnoreCase))
        {
            var plasmaApply = ExecutableLocator.Find("plasma-apply-wallpaperimage");
            var limitation = Join(
                plasmaApply is null ? "plasma-apply-wallpaperimage was not found on PATH; install plasma-workspace." : null,
                "Video wallpapers on KDE require a wallpaper plugin such as Smart Video Wallpaper; use System Settings to enable it.",
                "HTML wallpapers need a dedicated HTML wallpaper plugin or tool.");
            return new LinuxBackendSelection(sessionType, "KDE",
                new KdeWallpaperBackend(plasmaApply, limitation));
        }

        if (isX11)
        {
            var feh = ExecutableLocator.Find("feh");
            var nitrogen = ExecutableLocator.Find("nitrogen");
            var xwinwrap = ExecutableLocator.Find("xwinwrap");
            var mpv = ExecutableLocator.Find("mpv");
            var limitation = Join(
                feh is null && nitrogen is null ? "Install feh or nitrogen to set static wallpapers on plain X11." : null,
                xwinwrap is null || mpv is null ? "Video wallpapers require both xwinwrap and mpv to be installed." : null,
                "HTML wallpapers are not supported on plain X11 without a dedicated compositor.");
            return new LinuxBackendSelection(sessionType, "X11",
                new X11WallpaperBackend(feh, nitrogen, xwinwrap, mpv, limitation));
        }

        var reason = Join(
            $"No supported desktop session was detected (XDG_SESSION_TYPE='{session ?? "unset"}', WAYLAND_DISPLAY='{waylandDisplay ?? "unset"}', DISPLAY='{x11Display ?? "unset"}').",
            "Run the application inside a graphical GNOME, KDE, Hyprland, sway or X11 session.");
        return new LinuxBackendSelection(sessionType, DesktopName(currentDesktop, "Unsupported"),
            new UnsupportedWallpaperBackend(reason));
    }

    private static bool Matches(string value, params string[] candidates)
    {
        foreach (var candidate in candidates)
        {
            if (value.Contains(candidate, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private static string DesktopName(string currentDesktop, string fallback) =>
        string.IsNullOrWhiteSpace(currentDesktop) ? fallback : currentDesktop;

    private static string Join(params string?[] parts)
    {
        var lines = new List<string>();
        foreach (var part in parts)
        {
            if (!string.IsNullOrWhiteSpace(part)) lines.Add(part);
        }
        return string.Join(" ", lines);
    }
}
