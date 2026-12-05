using System;
using System.Collections.Generic;
using System.Linq;
using m4xmudovv.Models;
using m4xmudovv.Services;
using m4xmudovv.ViewModels;

namespace m4xmudovv.Linux.ViewModels;

/// <summary>Sidebar navigation, the category filter and the searchable wallpaper grid.</summary>
public sealed partial class MainViewModel
{
    public enum ShellPage { Wallpapers, Favorites, Playlists, Settings, About }

    private ShellPage _page = ShellPage.Wallpapers;
    private string _searchText = string.Empty;
    private LibraryCategory _category = LibraryCategory.All;

    // ---------------- Current page ----------------

    public bool IsWallpapersPage => _page == ShellPage.Wallpapers;
    public bool IsFavoritesPage => _page == ShellPage.Favorites;
    public bool IsPlaylistsPage => _page == ShellPage.Playlists;
    public bool IsSettingsPage => _page == ShellPage.Settings;
    public bool IsAboutPage => _page == ShellPage.About;

    /// <summary>The details column belongs to the three library pages, exactly as on Windows.</summary>
    public bool IsDetailsVisible => _page is ShellPage.Wallpapers or ShellPage.Favorites or ShellPage.Playlists;

    public bool IsStatusBarVisible => IsDetailsVisible;

    public RelayCommand NavigateWallpapersCommand { get; private set; } = null!;
    public RelayCommand NavigateFavoritesCommand { get; private set; } = null!;
    public RelayCommand NavigatePlaylistsCommand { get; private set; } = null!;
    public RelayCommand NavigateSettingsCommand { get; private set; } = null!;
    public RelayCommand NavigateAboutCommand { get; private set; } = null!;

    public RelayCommand ShowAllCategoryCommand { get; private set; } = null!;
    public RelayCommand ShowImagesCategoryCommand { get; private set; } = null!;
    public RelayCommand ShowVideosCategoryCommand { get; private set; } = null!;

    private void BuildNavigation()
    {
        NavigateWallpapersCommand = new RelayCommand(() => ShowWallpapers());
        NavigateFavoritesCommand = new RelayCommand(() => ShowPage(ShellPage.Favorites));
        NavigatePlaylistsCommand = new RelayCommand(() =>
        {
            ClosePlaylist();
            ShowPage(ShellPage.Playlists);
        });
        NavigateSettingsCommand = new RelayCommand(() => ShowPage(ShellPage.Settings));
        NavigateAboutCommand = new RelayCommand(() => ShowPage(ShellPage.About));

        ShowAllCategoryCommand = new RelayCommand(() => SetCategory(LibraryCategory.All));
        ShowImagesCategoryCommand = new RelayCommand(() => SetCategory(LibraryCategory.Images));
        ShowVideosCategoryCommand = new RelayCommand(() => SetCategory(LibraryCategory.Videos));
    }

    public void ShowWallpapers(bool silent = false)
    {
        if (!silent) ClosePlaylist();
        ShowPage(ShellPage.Wallpapers, silent);
    }

    public void ShowPage(ShellPage page, bool silent = false)
    {
        if (_page == page) return;
        _page = page;
        if (!silent && page == ShellPage.Wallpapers) StatusText = "Ready to preview";
        OnPageChanged();
    }

    private void OnPageChanged()
    {
        OnPropertyChanged(nameof(IsWallpapersPage));
        OnPropertyChanged(nameof(IsFavoritesPage));
        OnPropertyChanged(nameof(IsPlaylistsPage));
        OnPropertyChanged(nameof(IsSettingsPage));
        OnPropertyChanged(nameof(IsAboutPage));
        OnPropertyChanged(nameof(IsDetailsVisible));
        OnPropertyChanged(nameof(IsStatusBarVisible));

        if (_page == ShellPage.Favorites) RebuildFavorites();
        if (_page == ShellPage.Playlists) RebuildPlaylists();
        RefreshCounts();
    }

    // ---------------- Search + category ----------------

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (_searchText == value) return;
            _searchText = value ?? string.Empty;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsSearchActive));
            OnPropertyChanged(nameof(SearchPlaceholderVisible));
            RebuildVisibleWallpapers();
        }
    }

    public bool IsSearchActive => !string.IsNullOrWhiteSpace(_searchText);

    public bool SearchPlaceholderVisible => string.IsNullOrEmpty(_searchText);

    public LibraryCategory Category
    {
        get => _category;
        private set
        {
            if (_category == value) return;
            _category = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsAllCategory));
            OnPropertyChanged(nameof(IsImagesCategory));
            OnPropertyChanged(nameof(IsVideosCategory));
            if (Settings.RememberLastCategory)
            {
                Settings.LastCategory = value;
                _settingsService.ScheduleSave();
            }
        }
    }

    public bool IsAllCategory => _category == LibraryCategory.All;
    public bool IsImagesCategory => _category == LibraryCategory.Images;
    public bool IsVideosCategory => _category == LibraryCategory.Videos;

    private void SetCategory(LibraryCategory category)
    {
        Category = category;
        RebuildVisibleWallpapers();
    }

    // ---------------- Computed page state ----------------

    public bool HasVisibleWallpapers => VisibleWallpapers.Count > 0;

    public bool HasWallpapers => Wallpapers.Count > 0;

    public bool ShowLibraryEmptyPanel => VisibleWallpapers.Count == 0;

    public string LibraryEmptyTitle => IsSearchActive
        ? "No wallpapers match your search"
        : "Your library is empty";

    public string LibraryEmptyMessage => IsSearchActive
        ? $"Nothing matches “{_searchText}”. Try another word or switch the category filter."
        : "Import an image or video to start building your wallpaper library.";

    public bool ShowImportShortcut => !IsSearchActive;

    public string WallpaperCountText => Plural(Wallpapers.Count, "wallpaper");

    public string ItemCountText => _page switch
    {
        ShellPage.Favorites => Plural(Wallpapers.Count(item => item.IsFavorite), "favorite"),
        ShellPage.Playlists => HasOpenPlaylist
            ? Plural(PlaylistWallpapers.Count, "wallpaper")
            : Plural(Playlists.Count, "playlist"),
        _ => Plural(VisibleWallpapers.Count, "wallpaper")
    };

    public string LibraryCountText => $"{Plural(Wallpapers.Count, "wallpaper")} · " +
                                      $"{Wallpapers.Count(item => item.Type == WallpaperType.Image)} images · " +
                                      $"{Wallpapers.Count(item => item.Type == WallpaperType.Video)} videos";

    private static string Plural(int count, string noun) => count == 1 ? $"1 {noun}" : $"{count} {noun}s";

    internal void RefreshCounts()
    {
        OnPropertyChanged(nameof(HasWallpapers));
        OnPropertyChanged(nameof(HasVisibleWallpapers));
        OnPropertyChanged(nameof(ShowLibraryEmptyPanel));
        OnPropertyChanged(nameof(LibraryEmptyTitle));
        OnPropertyChanged(nameof(LibraryEmptyMessage));
        OnPropertyChanged(nameof(ShowImportShortcut));
        OnPropertyChanged(nameof(WallpaperCountText));
        OnPropertyChanged(nameof(ItemCountText));
        OnPropertyChanged(nameof(LibraryCountText));
        OnPropertyChanged(nameof(FavoritesSubtitle));
        OnPropertyChanged(nameof(PlaylistsSubtitle));
        OnPropertyChanged(nameof(HasFavorites));
        OnPropertyChanged(nameof(HasPlaylists));
        OnPropertyChanged(nameof(HasPlaylistWallpapers));
    }

    // ---------------- Visible wallpapers ----------------

    internal void RebuildVisibleWallpapers()
    {
        VisibleWallpapers.Clear();

        IEnumerable<WallpaperItem> source = Wallpapers;
        if (_category == LibraryCategory.Images)
            source = source.Where(item => item.Type == WallpaperType.Image);
        else if (_category == LibraryCategory.Videos)
            source = source.Where(item => item.Type is WallpaperType.Video or WallpaperType.Html);

        var query = _searchText.Trim();
        if (query.Length > 0)
        {
            source = source.Where(item =>
                item.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                item.FilePath.Contains(query, StringComparison.OrdinalIgnoreCase));
        }

        foreach (var item in source) VisibleWallpapers.Add(item);
        RefreshCounts();
    }
}
