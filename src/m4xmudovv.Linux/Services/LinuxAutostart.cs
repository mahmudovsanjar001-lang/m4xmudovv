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

            var executable = ResolveExecutable();
            if (executable is null)
            {
                AppLog.Warn("Cannot register autostart: the app host could not be resolved.");
                return false;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(EntryPath)!);
            var content =
                "[Desktop Entry]\n" +
                "Type=Application\n" +
                "Name=m4xmudovv\n" +
                "Comment=Live wallpaper manager\n" +
                $"Exec=\"{EscapeExecArgument(executable)}\"\n" +
                "Terminal=false\n" +
                "X-GNOME-Autostart-enabled=true\n";

            // Write beside the target and rename, so a crash mid-write cannot leave a truncated autostart entry.
            var temporary = EntryPath + ".tmp";
            File.WriteAllText(temporary, content);
            File.Move(temporary, EntryPath, overwrite: true);
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Warn("Could not update the Linux autostart entry.", ex);
            return false;
        }
    }

    /// <summary>
    /// The executable an autostart entry should launch. Under <c>dotnet run</c> this is the dotnet host, which
    /// would start a CLI without arguments, so the generated app host next to the assembly is used instead.
    /// </summary>
    private static string? ResolveExecutable()
    {
        var processPath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(processPath)) return null;

        if (!string.Equals(Path.GetFileNameWithoutExtension(processPath), "dotnet", StringComparison.OrdinalIgnoreCase))
            return processPath;

        var apphost = Path.Combine(AppContext.BaseDirectory, "m4xmudovv.Linux");
        return File.Exists(apphost) ? apphost : null;
    }

    /// <summary>Quotes one argument for the Exec key of a desktop entry (Desktop Entry Specification, "The Exec key").</summary>
    private static string EscapeExecArgument(string value)
    {
        var escaped = new System.Text.StringBuilder(value.Length);
        foreach (var character in value)
        {
            if (character is '"' or '`' or '$' or '\\') escaped.Append('\\');
            // A literal percent sign starts a field code (%f, %u, ...) and must be written as "%%".
            if (character == '%') escaped.Append('%');
            escaped.Append(character);
        }
        return escaped.ToString();
    }
}
