using System;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using m4xmudovv.Linux.Services.Platform;
using m4xmudovv.Models;
using m4xmudovv.Services;

namespace m4xmudovv.Linux.Services;

/// <summary>
/// Produces library thumbnails for the Avalonia shell. Images are decoded with Avalonia; video frames are
/// extracted with <c>ffmpeg</c> when it is installed, then cached so a card is only rendered once per file.
/// HTML wallpapers keep the placeholder card, as they have no image representation on Linux yet.
/// </summary>
public sealed class LinuxThumbnailService
{
    private const int Width = 480;
    private const int VideoFrameSecond = 0;

    private readonly string _cacheRoot = Path.Combine(
        AppPaths.DataRoot,
        "thumbnails",
        "linux");

    /// <summary>Returns a decoded thumbnail, or <see langword="null"/> when the type or a helper is unavailable.</summary>
    public async Task<Bitmap?> LoadAsync(WallpaperItem item, CancellationToken cancellationToken = default)
    {
        try
        {
            return item.Type switch
            {
                WallpaperType.Image => await LoadImageAsync(item.FilePath, cancellationToken).ConfigureAwait(false),
                WallpaperType.Video => await LoadVideoAsync(item, cancellationToken).ConfigureAwait(false),
                _ => null
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            AppLog.Warn($"Could not create a thumbnail for '{item.FilePath}'.", exception);
            return null;
        }
    }

    private static async Task<Bitmap?> LoadImageAsync(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path)) return null;

        return await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var stream = File.OpenRead(path);
            return Bitmap.DecodeToWidth(stream, Width);
        }, cancellationToken).ConfigureAwait(false);
    }

    private async Task<Bitmap?> LoadVideoAsync(WallpaperItem item, CancellationToken cancellationToken)
    {
        if (!File.Exists(item.FilePath)) return null;

        // Reuse a thumbnail cached by an earlier run before paying for another ffmpeg decode.
        var cached = CachePath(item.FilePath);
        if (!File.Exists(cached))
        {
            var ffmpeg = ExecutableLocator.Find("ffmpeg");
            if (ffmpeg is null) return null;

            Directory.CreateDirectory(_cacheRoot);
            // Two cards can request the same video before the cache exists. A unique temporary name keeps the
            // concurrent ffmpeg runs from truncating each other's file before it is moved into the cache.
            var temporary = Path.Combine(_cacheRoot, Path.GetRandomFileName() + ".jpg");

            var result = await ProcessRunner.RunAsync(ffmpeg,
                [
                    "-hide_banner", "-loglevel", "error", "-y",
                    "-ss", VideoFrameSecond.ToString(CultureInfo.InvariantCulture),
                    "-i", item.FilePath,
                    "-frames:v", "1",
                    "-vf", $"scale={Width}:-2",
                    "-q:v", "3",
                    temporary
                ],
                cancellationToken,
                TimeSpan.FromSeconds(20)).ConfigureAwait(false);

            if (!result.Succeeded || !File.Exists(temporary))
            {
                TryDelete(temporary);
                AppLog.Info($"No ffmpeg thumbnail for '{item.FilePath}': {result.Describe()}");
                return null;
            }

            File.Move(temporary, cached, overwrite: true);
        }

        return await LoadImageAsync(cached, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>A stable cache name: the same file (path + write time) always maps to the same JPEG.</summary>
    private string CachePath(string sourcePath)
    {
        var identity = sourcePath + "|" + Width.ToString(CultureInfo.InvariantCulture) + "|" +
                       File.GetLastWriteTimeUtc(sourcePath).Ticks.ToString(CultureInfo.InvariantCulture);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity))).ToLowerInvariant();
        return Path.Combine(_cacheRoot, hash + ".jpg");
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception)
        {
            // A stale temporary file is harmless.
        }
    }
}
