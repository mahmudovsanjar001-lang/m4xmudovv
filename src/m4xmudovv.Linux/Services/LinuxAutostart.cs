using System;
using System.IO;
using m4xmudovv.Services;

namespace m4xmudovv.Linux.Services;

/// <summary>
/// "Start with the desktop" on Linux: an XDG autostart .desktop file in ~/.config/autostart.
/// Same idea as the Windows Run-key registration, but without a registry.
/// </summary>
public static class LinuxAutostart
{
    private static string ConfigHome =>
        Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } config
            ? config
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");

    public static string EntryPath => Path.Combine(ConfigHome, "autostart", "m4xmudovv.desktop");

    public static bool IsEnabled => File.Exists(EntryPath);

    public static bool SetEnabled(bool enabled)
    {
        try
        {
            if (!enabled)
            {
                if (File.Exists(EntryPath)) File.Delete(EntryPath);
                return true;
            }

            var executable = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(executable)) return false;

            Directory.CreateDirectory(Path.GetDirectoryName(EntryPath)!);
            File.WriteAllText(EntryPath,
                "[Desktop Entry]\n" +
                "Type=Application\n" +
                "Name=m4xmudovv\n" +
                "Comment=Live wallpaper manager\n" +
                $"Exec=\"{executable.Replace("\"", "\\\"", StringComparison.Ordinal)}\"\n" +
                "Terminal=false\n" +
                "X-GNOME-Autostart-enabled=true\n");
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Warn("Could not update the Linux autostart entry.", ex);
            return false;
        }
    }
}
