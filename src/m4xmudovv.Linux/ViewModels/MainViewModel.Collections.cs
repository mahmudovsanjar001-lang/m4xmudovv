using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using m4xmudovv.Linux.Services;
using m4xmudovv.Linux.Services.Platform;
using m4xmudovv.Models;
using m4xmudovv.Services;
using m4xmudovv.ViewModels;

namespace m4xmudovv.Linux.ViewModels;

/// <summary>Favorites, playlists and the metadata readout of the details panel.</summary>
public sealed partial class MainViewModel
{
    private SelectedMetadata _selectedMetadata = SelectedMetadata.Empty;
    private int _metadataVersion;

    // Probing decodes image headers / video frames. One probe at a time keeps rapid selection from spawning
    // many concurrent full decodes; stale requests drop out before doing the expensive work.
    private readonly SemaphoreSlim _metadataGate = new(1, 1);

    // ======================================================================================
    //  Favorites
    // ======================================================================================

    public bool IsSelectedFavorite => _selectedWallpaper?.IsFavorite == true;

    public bool HasFavorites => FavoriteCount > 0;

    private int FavoriteCount => Wallpapers.Count(item => item.IsFavorite);

    public string FavoritesSubtitle => FavoriteCount == 0
        ? "Wallpapers you marked as favorites."
        : $"{Plural(FavoriteCount, "wallpaper")} you marked as favorites.";

    private void ToggleSelectedFavorite()
    {
        if (_selectedWallpaper is null)
        {
            StatusText = "Select a wallpaper first.";
            return;
        }
        ToggleFavorite(_selectedWallpaper);
    }

    public void ToggleFavorite(WallpaperItem item)
    {
        item.IsFavorite = !item.IsFavorite;
        SaveLibrary();
        RebuildFavorites();
        OnPropertyChanged(nameof(IsSelectedFavorite));
        StatusText = item.IsFavorite
            ? $"Added “{item.Title}” to Favorites."
            : $"Removed “{item.Title}” from Favorites.";
    }

    internal void RebuildFavorites()
    {
        Favorites.Clear();
        foreach (var item in Wallpapers.Where(item => item.IsFavorite)) Favorites.Add(item);
        OnPropertyChanged(nameof(HasFavorites));
        OnPropertyChanged(nameof(FavoritesSubtitle));
        OnPropertyChanged(nameof(ItemCountText));
    }

    // ======================================================================================
    //  Playlists
    // ======================================================================================

    public bool HasOpenPlaylist => _selectedPlaylist is not null;
    public Playlist? SelectedPlaylist => _selectedPlaylist;
    public bool IsPlaylistsList => _selectedPlaylist is null;
    public bool HasPlaylists => Playlists.Count > 0;
    public bool HasPlaylistWallpapers => PlaylistWallpapers.Count > 0;

    public string PlaylistsSubtitle => Playlists.Count == 0
        ? "Collections of your wallpapers."
        : $"{Plural(Playlists.Count, "playlist")} of your wallpapers.";

    public string OpenPlaylistName => _selectedPlaylist?.Name ?? string.Empty;

    public string OpenPlaylistSubtitle => _selectedPlaylist?.CountText ?? string.Empty;

    public void OpenPlaylist(Playlist playlist)
    {
        _selectedPlaylist = playlist;
        RebuildPlaylists();
    }

    public void ClosePlaylist()
    {
        if (_selectedPlaylist is null) return;
        _selectedPlaylist = null;
        RebuildPlaylists();
    }

    public Playlist? CreatePlaylist(string name)
    {
        var clean = name.Trim();
        if (clean.Length == 0 || ValidatePlaylistName(clean, null) is not null) return null;
        var playlist = new Playlist { Name = clean };
        Playlists.Add(playlist);
        SaveLibrary();
        RebuildPlaylists();
        StatusText = $"Created playlist “{clean}”.";
        return playlist;
    }

    public bool RenamePlaylist(Playlist playlist, string name)
    {
        var clean = name.Trim();
        if (clean.Length == 0 || clean == playlist.Name || ValidatePlaylistName(clean, playlist) is not null) return false;
        playlist.Name = clean;
        SaveLibrary();
        RebuildPlaylists();
        StatusText = $"Renamed playlist to “{clean}”.";
        return true;
    }

    public void DeletePlaylist(Playlist playlist)
    {
        Playlists.Remove(playlist);
        if (ReferenceEquals(_selectedPlaylist, playlist)) _selectedPlaylist = null;
        SaveLibrary();
        RebuildPlaylists();
        StatusText = $"Deleted playlist “{playlist.Name}”.";
    }

    public string? ValidatePlaylistName(string name, Playlist? ignore)
    {
        var clean = name.Trim();
        if (clean.Length > 60) return "Use at most 60 characters.";
        if (clean.Length == 0) return "Enter a name.";
        var taken = Playlists.Where(p => !ReferenceEquals(p, ignore)).Select(p => p.Name);
        return taken.Any(existing => string.Equals(existing, clean, StringComparison.OrdinalIgnoreCase))
            ? "A playlist with this name already exists."
            : null;
    }

    /// <summary>Adds or removes one wallpaper in one playlist (never a duplicate entry).</summary>
    public void SetPlaylistMembership(WallpaperItem item, Playlist playlist, bool member)
    {
        var contains = playlist.Contains(item.FilePath);
        if (member && !contains)
        {
            playlist.Items.Add(item.FilePath);
            StatusText = $"Added “{item.Title}” to “{playlist.Name}”.";
        }
        else if (!member && contains)
        {
            playlist.Items.RemoveAll(path => SamePath(path, item.FilePath));
            StatusText = $"Removed “{item.Title}” from “{playlist.Name}”.";
        }
        else
        {
            return;
        }

        playlist.RaiseContentChanged();
        SaveLibrary();
        RefreshPlaylistCover(playlist);
        RebuildPlaylists();
    }

    public void RemoveFromOpenPlaylist(WallpaperItem item)
    {
        if (_selectedPlaylist is null) return;
        SetPlaylistMembership(item, _selectedPlaylist, false);
    }

    public void MovePlaylistItem(WallpaperItem item, int offset)
    {
        if (_selectedPlaylist is null) return;
        var from = _selectedPlaylist.Items.FindIndex(path => SamePath(path, item.FilePath));
        var to = from + offset;
        if (from < 0 || to < 0 || to >= _selectedPlaylist.Items.Count) return;
        (_selectedPlaylist.Items[from], _selectedPlaylist.Items[to]) =
            (_selectedPlaylist.Items[to], _selectedPlaylist.Items[from]);
        _selectedPlaylist.RaiseContentChanged();
        SavePlaylistOrder(_selectedPlaylist);
        SaveLibrary();
        RebuildPlaylists();
        StatusText = $"Moved “{item.Title}” {(offset < 0 ? "up" : "down")}.";
    }

    private void SavePlaylistOrder(Playlist playlist)
    {
        Settings.PlaylistOrders[playlist.Id] = playlist.Items.ToList();
        _settingsService.ScheduleSave();
    }

    /// <summary>Moves a card to another card's position (drag and drop reordering).</summary>
    /// <param name="persist">
    /// False while the pointer is moving: the in-memory order is updated for immediate feedback, but the JSON
    /// write and playlist rebuild happen once on release via <see cref="CommitPlaylistOrder"/>.
    /// </param>
    public void MovePlaylistItemTo(WallpaperItem item, WallpaperItem target, bool persist = true)
    {
        if (_selectedPlaylist is null || ReferenceEquals(item, target)) return;
        var from = _selectedPlaylist.Items.FindIndex(path => SamePath(path, item.FilePath));
        var to = _selectedPlaylist.Items.FindIndex(path => SamePath(path, target.FilePath));
        if (from < 0 || to < 0 || from == to) return;
        var entry = _selectedPlaylist.Items[from];
        _selectedPlaylist.Items.RemoveAt(from);
        _selectedPlaylist.Items.Insert(to, entry);
        _selectedPlaylist.RaiseContentChanged();

        if (!persist)
        {
            // Keep the visible list in step without touching disk or re-running metadata.
            var visualFrom = PlaylistWallpapers.IndexOf(item);
            var visualTo = PlaylistWallpapers.IndexOf(target);
            if (visualFrom >= 0 && visualTo >= 0 && visualFrom != visualTo)
                PlaylistWallpapers.Move(visualFrom, visualTo);
            return;
        }

        CommitPlaylistOrder();
        SelectedWallpaper = item;
        StatusText = $"Moved “{item.Title}”.";
    }

    /// <summary>Persists the order produced by a drag and rebuilds the derived collections once.</summary>
    public void CommitPlaylistOrder()
    {
        if (_selectedPlaylist is null) return;
        SavePlaylistOrder(_selectedPlaylist);
        SaveLibrary();
        RebuildPlaylists();
    }

    internal void RebuildPlaylists()
    {
        // One path→item map per rebuild: covers and the open playlist both need it, and resolving a path
        // per comparison made this O(playlists × items × library).
        var byPath = BuildPathMap();
        foreach (var playlist in Playlists) RefreshPlaylistCover(playlist, byPath);

        PlaylistWallpapers.Clear();
        if (_selectedPlaylist is not null)
        {
            if (!Playlists.Contains(_selectedPlaylist))
            {
                _selectedPlaylist = null;
            }
            else
            {
                foreach (var path in _selectedPlaylist.Items)
                    if (byPath.TryGetValue(path, out var wallpaper)) PlaylistWallpapers.Add(wallpaper);
            }
        }

        OnPropertyChanged(nameof(HasOpenPlaylist));
        OnPropertyChanged(nameof(IsPlaylistsList));
        OnPropertyChanged(nameof(HasPlaylists));
        OnPropertyChanged(nameof(HasPlaylistWallpapers));
        OnPropertyChanged(nameof(PlaylistsSubtitle));
        OnPropertyChanged(nameof(OpenPlaylistName));
        OnPropertyChanged(nameof(OpenPlaylistSubtitle));
        OnPropertyChanged(nameof(ItemCountText));
    }

    private Dictionary<string, WallpaperItem> BuildPathMap()
    {
        var byPath = new Dictionary<string, WallpaperItem>(PathIdentity.Comparer);
        foreach (var wallpaper in Wallpapers) byPath[wallpaper.FilePath] = wallpaper;
        return byPath;
    }

    internal void RefreshPlaylistCover(Playlist playlist, Dictionary<string, WallpaperItem>? byPath = null)
    {
        byPath ??= BuildPathMap();
        object? cover = null;
        foreach (var path in playlist.Items)
        {
            if (byPath.TryGetValue(path, out var wallpaper) && wallpaper.Thumbnail is { } thumbnail)
            {
                cover = thumbnail;
                break;
            }
        }
        playlist.Cover = cover;
    }

    // ======================================================================================
    //  Rename / delete a wallpaper
    // ======================================================================================

    public void RenameWallpaper(WallpaperItem item, string name)
    {
        var clean = name.Trim();
        if (clean.Length == 0 || clean == item.Title) return;
        item.Title = clean;
        SaveLibrary();
        RebuildVisibleWallpapers();
        OnPropertyChanged(nameof(SelectedTitle));
        StatusText = $"Renamed to “{clean}”.";
    }

    public void DeleteWallpaper(WallpaperItem item)
    {
        Wallpapers.Remove(item);
        Favorites.Remove(item);
        PlaylistWallpapers.Remove(item);
        foreach (var playlist in Playlists)
        {
            if (playlist.Items.RemoveAll(path => SamePath(path, item.FilePath)) > 0)
                playlist.RaiseContentChanged();
        }
        if (SamePath(Settings.LastAppliedWallpaperPath ?? string.Empty, item.FilePath))
            Settings.LastAppliedWallpaperPath = null;
        if (SamePath(Settings.LastSelectedPath ?? string.Empty, item.FilePath))
            Settings.LastSelectedPath = null;

        SaveLibrary();
        RebuildVisibleWallpapers();
        RebuildFavorites();
        RebuildPlaylists();
        RefreshCounts();
        if (ReferenceEquals(_selectedWallpaper, item)) SelectedWallpaper = Wallpapers.FirstOrDefault();
        StatusText = $"Removed “{item.Title}” from the library.";
    }

    // ======================================================================================
    //  Details metadata
    // ======================================================================================

    private async Task RefreshMetadataAsync(WallpaperItem? item)
    {
        var version = ++_metadataVersion;
        if (item is null)
        {
            SetMetadata(SelectedMetadata.Empty);
            return;
        }

        var path = item.FilePath;
        var fileSize = FormatFileSize(path);
        SetMetadata(new SelectedMetadata(
            item.Type == WallpaperType.Video ? "Reading…" : "—",
            item.Type == WallpaperType.Video ? "Reading…" : "—",
            fileSize));

        var resolution = "—";
        var duration = "—";

        if (item.Type == WallpaperType.Image)
        {
            await _metadataGate.WaitAsync();
            try
            {
                if (version != _metadataVersion) return;
                resolution = await Task.Run(() => ReadImageSize(path));
            }
            finally { _metadataGate.Release(); }
        }
        else if (item.Type == WallpaperType.Video)
        {
            await _metadataGate.WaitAsync();
            try
            {
                if (version != _metadataVersion) return;
                var probed = await Task.Run(() => ProbeVideo(path));
                resolution = probed.Resolution;
                duration = probed.Duration;
            }
            finally { _metadataGate.Release(); }
        }

        if (version != _metadataVersion) return;
        SetMetadata(new SelectedMetadata(resolution, duration, fileSize));
    }

    private void SetMetadata(SelectedMetadata metadata)
    {
        _selectedMetadata = metadata;
        OnPropertyChanged(nameof(SelectedResolution));
        OnPropertyChanged(nameof(SelectedDuration));
        OnPropertyChanged(nameof(SelectedFileSize));
    }

    private static string ReadImageSize(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var bitmap = new Bitmap(stream);
            return $"{bitmap.PixelSize.Width} × {bitmap.PixelSize.Height}";
        }
        catch (Exception)
        {
            return "—";
        }
    }

    private static (string Resolution, string Duration) ProbeVideo(string path)
    {
        try
        {
            var ffprobe = ExecutableLocator.Find("ffprobe");
            if (ffprobe is null) return ("—", "—");
            var result = ProcessRunner.RunAsync(
                ffprobe,
                ["-v", "error", "-select_streams", "v:0",
                 "-show_entries", "stream=width,height:format=duration",
                 "-of", "default=noprint_wrappers=1", path],
                default).GetAwaiter().GetResult();
            if (!result.Succeeded) return ("—", "—");

            int width = 0, height = 0;
            double seconds = 0;
            foreach (var line in result.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = line.Split('=', 2);
                if (parts.Length != 2) continue;
                var value = parts[1].Trim();
                switch (parts[0].Trim())
                {
                    case "width": int.TryParse(value, out width); break;
                    case "height": int.TryParse(value, out height); break;
                    case "duration":
                        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out seconds);
                        break;
                }
            }

            var resolution = width > 0 && height > 0 ? $"{width} × {height}" : "—";
            var duration = seconds > 0
                ? TimeSpan.FromSeconds(seconds).ToString(seconds >= 3600 ? @"h\:mm\:ss" : @"m\:ss")
                : "—";
            return (resolution, duration);
        }
        catch (Exception)
        {
            return ("—", "—");
        }
    }

    private static string FormatFileSize(string path)
    {
        try
        {
            var bytes = new FileInfo(path).Length;
            string[] units = ["B", "KB", "MB", "GB"];
            double value = bytes;
            var unit = 0;
            while (value >= 1024 && unit < units.Length - 1)
            {
                value /= 1024;
                unit++;
            }
            return unit == 0
                ? $"{bytes} B"
                : $"{value.ToString(value >= 100 ? "0" : "0.#", CultureInfo.InvariantCulture)} {units[unit]}";
        }
        catch (Exception)
        {
            return "—";
        }
    }

    private void BuildCollections()
    {
        // The collections are rebuilt from the loaded library by the Rebuild* methods.
    }

    private readonly record struct SelectedMetadata(string Resolution, string Duration, string FileSize)
    {
        public static SelectedMetadata Empty => new("—", "—", "—");
    }
}
