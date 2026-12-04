using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using m4xmudovv.Linux.ViewModels;
using m4xmudovv.Services;

namespace m4xmudovv.Linux.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Opened += async (_, _) =>
        {
            if (DataContext is MainViewModel viewModel) await viewModel.InitializeAsync();
        };
    }

    private async void AddFiles_OnClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel viewModel) return;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Add wallpapers",
                AllowMultiple = true,
                FileTypeFilter =
                [
                    new FilePickerFileType("Wallpapers")
                    {
                        Patterns =
                        [
                            "*.jpg", "*.jpeg", "*.png", "*.bmp", "*.gif",
                            "*.mp4", "*.webm", "*.mkv", "*.mov", "*.wmv",
                            "*.html", "*.htm"
                        ]
                    }
                ]
            });

            var paths = files.Select(file => file.Path.LocalPath).ToArray();
            if (paths.Length == 0) return;
            await viewModel.AddFilesAsync(paths);
        }
        catch (Exception ex)
        {
            AppLog.Error("Adding wallpapers failed.", ex);
        }
    }
}
