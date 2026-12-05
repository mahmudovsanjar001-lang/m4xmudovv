using System;
using System.IO;

namespace m4xmudovv.Services;

/// <summary>
/// One definition of "the same file" for the shared library code. Windows paths are case-insensitive, while
/// Linux paths are not: on ext4 <c>Foo.jpg</c> and <c>foo.jpg</c> are two different wallpapers.
/// </summary>
public static class PathIdentity
{
    /// <summary>Path comparison for the current OS: case-insensitive only on Windows.</summary>
    public static StringComparison Comparison =>
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>Path comparer for dictionaries and sets keyed by file path.</summary>
    public static StringComparer Comparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>Compares two paths, normalising relative segments when possible.</summary>
    public static bool Same(string? left, string? right)
    {
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right)) return false;

        try
        {
            return string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), Comparison);
        }
        catch (Exception)
        {
            return string.Equals(left, right, Comparison);
        }
    }
}
