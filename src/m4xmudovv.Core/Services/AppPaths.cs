using System;
using System.IO;

namespace m4xmudovv.Services;

/// <summary>
/// Resolves the per-user folder that holds settings, the library, thumbnails, widgets and logs.
/// Windows uses <c>%LOCALAPPDATA%\m4xmudovv</c>; Linux uses <c>$XDG_DATA_HOME/m4xmudovv</c> (usually
/// <c>~/.local/share/m4xmudovv</c>) so installed files and user data stay separate.
/// </summary>
public static class AppPaths
{
    private const string FolderName = "m4xmudovv";

    /// <summary>The <c>m4xmudovv</c> data folder. The folder is created lazily by the stores that write into it.</summary>
    public static string DataRoot { get; } = ResolveDataRoot();

    private static string ResolveDataRoot()
    {
        if (!OperatingSystem.IsWindows())
        {
            // The XDG spec is the source of truth on Linux. Environment.GetFolderPath(LocalApplicationData)
            // returns an empty string when the target directory does not exist yet, which would make the app
            // write next to the current working directory instead of into the user's data folder.
            var dataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
            if (!string.IsNullOrWhiteSpace(dataHome) && Path.IsPathRooted(dataHome))
                return Path.Combine(dataHome, FolderName);

            var home = Environment.GetEnvironmentVariable("HOME");
            if (!string.IsNullOrWhiteSpace(home) && Path.IsPathRooted(home))
                return Path.Combine(home, ".local", "share", FolderName);
        }

        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(local)) return Path.Combine(local, FolderName);

        // Last resort: never drop data into the working directory, which may be a read-only checkout.
        return Path.Combine(Path.GetTempPath(), FolderName);
    }
}
