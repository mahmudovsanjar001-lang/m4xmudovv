using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using m4xmudovv.Linux.Services;
using m4xmudovv.Models;
using m4xmudovv.Services;
using m4xmudovv.ViewModels;

namespace m4xmudovv.Linux.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    private readonly LinuxSettingsService _settingsService;
    private readonly AppSettings _settings;
    private readonly LibraryData _library;
    private readonly WallpaperLibraryStore _libraryStore;
    private readonly ILinuxWallpaperHost _host;
    private readonly WallpaperImportService _importService = new();
    private readonly LinuxThumbnailService _thumbnailService = new();

    private WallpaperItem? _selectedWallpaper;
    private string _statusText = "Ready";
    private bool _isBusy;

    public MainViewModel(
        LinuxSettingsService settingsService,
        WallpaperLibraryStore libraryStore,
        ILinuxWallpaperHost wallpaperHost)
    {
        _settingsService = settingsService;
        _settings = settingsService.Settings;
        _libraryStore = libraryStore;
        _host = wallpaperHost;

        var library = _libraryStore.Load();
        _library = library;
        Wallpapers = new ObservableCollection<WallpaperItem>(library.Wallpapers);
        Capabilities = wallpaperHost.Capabilities;

        ApplyCommand = new AsyncRelayCommand(ApplySelectedAsync);
        StopCommand = new AsyncRelayCommand(StopAsync);
        RemoveCommand = new RelayCommand(RemoveSelected, () => _selectedWallpaper is not null);
        CheckUpdatesCommand = new AsyncRelayCommand(CheckForUpdatesAsync);

        if (_settings.LastSelectedPath is { } last)
            _selectedWallpaper = Wallpapers.FirstOrDefault(item => SamePath(item.FilePath, last));
        _selectedWallpaper ??= Wallpapers.FirstOrDefault();
        // The command was created before the initial selection, so its CanExecute must be refreshed once.
        ((RelayCommand)RemoveCommand).RaiseCanExecuteChanged();
    }

    public AppSettings Settings => _settingsService.Settings;

    public ObservableCollection<WallpaperItem> Wallpapers { get; }

    public LinuxCapabilities Capabilities { get; }

    public string CapabilitySummary => string.IsNullOrEmpty(Capabilities.SessionType)
        ? $"{Capabilities.BackendName} · Linux"
        : $"{Capabilities.BackendName} · {char.ToUpperInvariant(Capabilities.SessionType[0])}{Capabilities.SessionType[1..]}";

    public string CapabilityDetail => Capabilities.Limitation ?? Capabilities.Summary;

    public WallpaperItem? SelectedWallpaper
    {
        get => _selectedWallpaper;
        set
        {
            if (ReferenceEquals(_selectedWallpaper, value)) return;
            _selectedWallpaper = value;
            _settings.LastSelectedPath = value?.FilePath;
            _settingsService.ScheduleSave();
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasSelection));
            OnPropertyChanged(nameof(HasNoSelection));
            OnPropertyChanged(nameof(IsSelectedVideo));
            OnPropertyChanged(nameof(SelectedTitle));
            OnPropertyChanged(nameof(SelectedPath));
            OnPropertyChanged(nameof(SelectedType));
            ((RelayCommand)RemoveCommand).RaiseCanExecuteChanged();
        }
    }

    public bool HasSelection => _selectedWallpaper is not null;
    public bool HasNoSelection => _selectedWallpaper is null;

    /// <summary>Volume, speed and sound only apply to video wallpapers; images ignore them.</summary>
    public bool IsSelectedVideo => _selectedWallpaper?.Type == WallpaperType.Video;

    public string LibraryCount => Wallpapers.Count switch
    {
        0 => "No wallpapers yet",
        1 => "1 wallpaper",
        _ => $"{Wallpapers.Count} wallpapers"
    };

    public bool IsLibraryEmpty => Wallpapers.Count == 0;

    public bool HasWallpapers => Wallpapers.Count > 0;

    public string SelectedTitle => _selectedWallpaper?.Title ?? "No wallpaper selected";
    public string SelectedPath => _selectedWallpaper?.FilePath ?? "Add a video, image or HTML file to get started.";
    public string SelectedType => _selectedWallpaper?.TypeLabel ?? string.Empty;

    public string StatusText
    {
        get => _statusText;
        private set { if (_statusText == value) return; _statusText = value; OnPropertyChanged(); }
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set { if (_isBusy == value) return; _isBusy = value; OnPropertyChanged(); }
    }

    public string[] FitModes { get; } = ["Fill", "Fit", "Stretch", "Center"];

    public string SelectedFitMode
    {
        get => Settings.LastFitMode is "Fit" or "Stretch" or "Center" or "Span" ? Settings.LastFitMode : "Fill";
        set
        {
            if (Settings.LastFitMode == value) return;
            Settings.LastFitMode = value;
            _settingsService.ScheduleSave();
            OnPropertyChanged();
        }
    }

    public double Volume
    {
        get => Settings.DefaultVolume;
        set
        {
            if (Math.Abs(Settings.DefaultVolume - value) < 0.001) return;
            Settings.DefaultVolume = Math.Clamp(value, 0, 1);
            _settingsService.ScheduleSave();
            OnPropertyChanged();
        }
    }

    public double Speed
    {
        get => Settings.DefaultSpeed;
        set
        {
            if (Math.Abs(Settings.DefaultSpeed - value) < 0.001) return;
            Settings.DefaultSpeed = Math.Clamp(value, 0.25, 4);
            _settingsService.ScheduleSave();
            OnPropertyChanged();
        }
    }

    public bool SoundEnabled
    {
        get => Settings.DesktopWallpaperSoundEnabled;
        set
        {
            if (Settings.DesktopWallpaperSoundEnabled == value) return;
            Settings.DesktopWallpaperSoundEnabled = value;
            _settingsService.ScheduleSave();
            OnPropertyChanged();
        }
    }

    /// <summary>An XDG autostart entry, the Linux equivalent of "Start with Windows".</summary>
    public bool StartWithSystem
    {
        get => LinuxAutostart.IsEnabled;
        set
        {
            if (LinuxAutostart.SetEnabled(value)) StatusText = value
                ? "m4xmudovv will start with your desktop."
                : "m4xmudovv will not start automatically.";
            OnPropertyChanged();
        }
    }

    public RelayCommand RemoveCommand { get; }
    public AsyncRelayCommand ApplyCommand { get; }
    public AsyncRelayCommand StopCommand { get; }
    public AsyncRelayCommand CheckUpdatesCommand { get; }

    public async Task InitializeAsync()
    {
        foreach (var item in Wallpapers) _ = LoadThumbnailAsync(item);
        if (Wallpapers.Count == 0) { StatusText = "Add a wallpaper to begin."; return; }

        // Restore the wallpaper that was applied before the last quit, like the Windows app does.
        if (Settings.LastAppliedWallpaperPath is { } lastPath)
        {
            var item = Wallpapers.FirstOrDefault(w => SamePath(w.FilePath, lastPath));
            if (item is not null && File.Exists(item.FilePath))
            {
                SelectedWallpaper = item;
                await ApplyAsync(item, announce: false);
            }
        }
    }

    public async Task AddFilesAsync(IEnumerable<string> paths)
    {
        var added = 0;
        foreach (var path in paths.Where(File.Exists))
        {
            if (Wallpapers.Any(item => SamePath(item.FilePath, path))) continue;
            var item = _importService.CreateItem(path);
            Wallpapers.Add(item);
            _ = LoadThumbnailAsync(item);
            added++;
        }
        if (added == 0) { StatusText = "Those files are already in the library."; return; }
        SaveLibrary();
        OnPropertyChanged(nameof(LibraryCount));
        OnPropertyChanged(nameof(IsLibraryEmpty));
        OnPropertyChanged(nameof(HasWallpapers));
        SelectedWallpaper ??= Wallpapers[^1];
        StatusText = $"Added {added} wallpaper{(added == 1 ? "" : "s")}.";
        await Task.CompletedTask;
    }

    private async Task ApplySelectedAsync()
    {
        if (_selectedWallpaper is null) { StatusText = "Select a wallpaper first."; return; }
        await ApplyAsync(_selectedWallpaper, announce: true);
    }

    private async Task ApplyAsync(WallpaperItem item, bool announce)
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            var options = new WallpaperApplyOptions(
                WallpaperApplyOptions.ParseFitMode(Settings.LastFitMode),
                Settings.DefaultSpeed,
                Settings.DesktopWallpaperSoundEnabled ? Settings.DefaultVolume : 0);

            StatusText = $"Applying “{item.Title}”…";
            var result = await _host.ApplyAsync(item, options);
            StatusText = result.Message;

            if (result.Success)
            {
                Settings.LastAppliedWallpaperPath = item.FilePath;
                Settings.LastAppliedFitMode = Settings.LastFitMode;
                Settings.LastAppliedSpeed = Settings.DefaultSpeed;
                _settingsService.ScheduleSave();
            }
            else if (!announce)
            {
                AppLog.Warn($"Last wallpaper could not be restored: {result.Message}");
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task StopAsync()
    {
        IsBusy = true;
        try
        {
            await _host.StopAsync();
            Settings.LastAppliedWallpaperPath = null;
            _settingsService.ScheduleSave();
            StatusText = "Video wallpaper playback stopped. A static desktop image stays until you change it.";
        }
        finally { IsBusy = false; }
    }

    private void RemoveSelected()
    {
        if (_selectedWallpaper is null) return;
        var removed = _selectedWallpaper;
        Wallpapers.Remove(removed);
        OnPropertyChanged(nameof(LibraryCount));
        OnPropertyChanged(nameof(IsLibraryEmpty));
        OnPropertyChanged(nameof(HasWallpapers));
        SelectedWallpaper = Wallpapers.FirstOrDefault();
        if (SamePath(Settings.LastAppliedWallpaperPath ?? string.Empty, removed.FilePath))
            Settings.LastAppliedWallpaperPath = null;
        SaveLibrary();
        StatusText = $"Removed “{removed.Title}” from the library.";
    }

    private async Task CheckForUpdatesAsync()
    {
        var version = typeof(MainViewModel).Assembly.GetName().Version ?? new Version(3, 3, 2);
        StatusText = await UpdateChecker.CheckAsync(Settings.UpdateFeedUrl, version);
    }

    private async Task LoadThumbnailAsync(WallpaperItem item)
    {
        if (item.Thumbnail is not null) return;
        try
        {
            var bitmap = await _thumbnailService.LoadAsync(item);
            if (bitmap is null) return;
            item.Thumbnail = bitmap;
            if (ReferenceEquals(item, _selectedWallpaper)) OnPropertyChanged(nameof(SelectedWallpaper));
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Could not load a thumbnail for '{item.FilePath}'.", ex);
        }
    }

    private void SaveLibrary() => _libraryStore.Save(Wallpapers, _library.Playlists);

    private static bool SamePath(string a, string b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
        try
        {
            return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception)
        {
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }
    }
}
