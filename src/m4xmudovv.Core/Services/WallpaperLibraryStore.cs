using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using m4xmudovv.Models;

namespace m4xmudovv.Services;

/// <summary>Everything persisted in library.json: the wallpapers (with their favorite flag) and the playlists.</summary>
public sealed class LibraryData
{
    public List<WallpaperItem> Wallpapers { get; set; } = new();
    public List<Playlist> Playlists { get; set; } = new();
}

/// <summary>
/// The single storage for the library. Older versions wrote library.json as a plain array of wallpapers;
/// that format is still read, and the file is rewritten in the new { wallpapers, playlists } shape on the next save.
/// </summary>
public sealed class WallpaperLibraryStore
{
    private readonly string _libraryFile = Path.Combine(
        AppPaths.DataRoot,
        "library.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public LibraryData Load()
    {
        try
        {
            if (!File.Exists(_libraryFile)) return new LibraryData();
            var json = File.ReadAllText(_libraryFile);
            if (string.IsNullOrWhiteSpace(json)) return new LibraryData();

            // Legacy format: a bare array of wallpapers.
            if (json.TrimStart().StartsWith('['))
                return Normalize(new LibraryData
                {
                    Wallpapers = JsonSerializer.Deserialize<List<WallpaperItem>>(json, JsonOptions) ?? new()
                });

            return Normalize(JsonSerializer.Deserialize<LibraryData>(json, JsonOptions) ?? new LibraryData());
        }
        catch (JsonException ex)
        {
            // Never overwrite a file we could not read without keeping a copy the user can recover from.
            AppLog.Error("library.json is not valid JSON; a backup is kept and the library starts empty.", ex);
            BackupCorruptLibrary();
            return new LibraryData();
        }
        catch (IOException ex)
        {
            // A transient read error must not silently become an empty library: keep a backup so the next save
            // cannot destroy the only copy of the user's favorites and playlists.
            AppLog.Warn("library.json could not be read; a backup is kept and the library starts empty.", ex);
            BackupCorruptLibrary();
            return new LibraryData();
        }
        catch (UnauthorizedAccessException ex)
        {
            AppLog.Warn("library.json could not be read; the library starts empty.", ex);
            return new LibraryData();
        }
    }

    /// <summary>
    /// JSON can legally contain <c>null</c> for a list or a null element; both shells would crash before any
    /// window exists. Normalise once at this trust boundary.
    /// </summary>
    private static LibraryData Normalize(LibraryData data)
    {
        data.Wallpapers = (data.Wallpapers ?? new())
            .Where(item => item is not null && !string.IsNullOrWhiteSpace(item.FilePath))
            .ToList();
        data.Playlists = (data.Playlists ?? new())
            .Where(playlist => playlist is not null && !string.IsNullOrWhiteSpace(playlist.Name))
            .ToList();
        foreach (var playlist in data.Playlists)
            playlist.Items = (playlist.Items ?? new())
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .ToList();
        return data;
    }

    private void BackupCorruptLibrary()
    {
        try
        {
            var backup = $"{_libraryFile}.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}";
            File.Copy(_libraryFile, backup, overwrite: true);
            AppLog.Warn($"Corrupt library backed up to '{backup}'.");
        }
        catch (Exception ex)
        {
            AppLog.Warn("Could not back up the corrupt library.json.", ex);
        }
    }

    public bool Save(IEnumerable<WallpaperItem>? wallpapers, IEnumerable<Playlist>? playlists)
    {
        try
        {
            var directory = Path.GetDirectoryName(_libraryFile)!;
            Directory.CreateDirectory(directory);
            var data = new LibraryData
            {
                Wallpapers = (wallpapers ?? Enumerable.Empty<WallpaperItem>())
                    .Where(item => item is not null)
                    .Select(item => new WallpaperItem
                    {
                        Title = item.Title,
                        FilePath = item.FilePath,
                        PreviewPath = item.PreviewPath,
                        Type = item.Type,
                        DurationLabel = item.DurationLabel,
                        IsFavorite = item.IsFavorite
                    }).ToList(),
                Playlists = (playlists ?? Enumerable.Empty<Playlist>())
                    .Where(playlist => playlist is not null)
                    .Select(playlist => new Playlist
                    {
                        Id = playlist.Id,
                        Name = playlist.Name,
                        Items = (playlist.Items ?? new()).ToList()
                    }).ToList()
            };

            // Write to a temp file and move it over, so a crash can never leave a half-written library
            // (which would make deleted wallpapers, favorites or playlists reappear or vanish).
            var temp = _libraryFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, JsonSerializer.Serialize(data, JsonOptions));
                File.Move(temp, _libraryFile, overwrite: true);
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch (IOException) { }
            }
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }
}
