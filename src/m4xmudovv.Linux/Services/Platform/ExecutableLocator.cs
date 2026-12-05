using System;
using System.IO;

namespace m4xmudovv.Linux.Services.Platform;

/// <summary>
/// Resolves executables through the current <c>PATH</c> instead of assuming fixed locations such as
/// <c>/usr/bin</c>. Linux distributions and Nix-style environments place tools in different prefixes.
/// </summary>
internal static class ExecutableLocator
{
    /// <summary>Returns the absolute path of <paramref name="name"/>, or <see langword="null"/> when it is not on <c>PATH</c>.</summary>
    public static string? Find(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;

        if (Path.IsPathRooted(name)) return IsExecutableFile(name) ? name : null;

        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(path)) return null;

        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(directory.Trim(), name);
                if (IsExecutableFile(candidate)) return candidate;
            }
            catch (Exception)
            {
                // Invalid PATH entries are ignored; a later entry may still contain the tool.
            }
        }

        return null;
    }

    /// <summary>True when every named executable can be resolved.</summary>
    public static bool AllPresent(params string[] names)
    {
        foreach (var name in names)
        {
            if (Find(name) is null) return false;
        }
        return true;
    }

    /// <summary>
    /// A tool is only usable when it is a regular file with an execute bit. A stray, non-executable file with
    /// the same name earlier on <c>PATH</c> must not make the app advertise a capability that then fails to start.
    /// </summary>
    private static bool IsExecutableFile(string candidate)
    {
        if (!File.Exists(candidate)) return false;
        // The shell is Linux-only; the fallback keeps the platform analyser quiet and makes the helper harmless.
        if (OperatingSystem.IsWindows()) return true;

        try
        {
            var mode = File.GetUnixFileMode(candidate);
            const UnixFileMode executeBits =
                UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
            return (mode & executeBits) != 0;
        }
        catch (Exception)
        {
            // Unreadable entry: keep searching, the next PATH entry may be the real tool.
            return false;
        }
    }
}
