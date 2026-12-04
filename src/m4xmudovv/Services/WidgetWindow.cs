using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using m4xmudovv.Models;
using m4xmudovv.Views;

namespace m4xmudovv.Services;

internal sealed class WidgetWindow : Window
{
    private readonly WidgetDefinition _definition;
    private readonly WidgetInstanceState _state;
    private readonly Border _surface;
    private readonly TextBlock _status;
    private WebView2? _webView;
    private bool _closing;

    public WidgetWindow(WidgetDefinition definition, WidgetInstanceState state)
    {
        _definition = definition;
        _state = state;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.CanResizeWithGrip;
        ShowInTaskbar = false;
        ShowActivated = false;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = state.AlwaysOnTop;
        Left = state.Left; Top = state.Top; Width = state.Width; Height = state.Height;
        MinWidth = 160; MinHeight = 90;
        RestoreMonitorPlacement();

        _surface = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(232, 17, 19, 24)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(150, 190, 205, 235)),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Padding = new Thickness(12)
        };
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var title = new TextBlock { Text = definition.Name, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Margin = new Thickness(0, 0, 0, 8) };
        title.MouseLeftButtonDown += DragStart;
        root.Children.Add(title);
        _status = new TextBlock { Text = "Loading Rainmeter compatibility widget…", TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.FromRgb(225, 230, 240)), FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetRow(_status, 1); root.Children.Add(_status);
        _surface.Child = root; Content = _surface;
        ContextMenu = BuildContextMenu();
        Loaded += async (_, _) => { ConfigureNativeWindow(); await LoadRainmeterViewAsync(root); };
        Closed += (_, _) =>
        {
            _closing = true;
            try { _webView?.Dispose(); } catch { /* WebView2 may already be tearing down. */ }
        };
        LocationChanged += (_, _) => SaveBounds();
        SizeChanged += (_, _) => SaveBounds();
    }

    public WidgetInstanceState State => _state;
    public event Action<WidgetWindow>? WidgetStateChanged;
    public event Action<WidgetWindow>? HideRequested;
    public event Action<WidgetWindow>? RemoveRequested;

    private void ConfigureNativeWindow()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        var ex = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        ex |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
        NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(ex));
    }

    private async System.Threading.Tasks.Task LoadRainmeterViewAsync(Grid root)
    {
        try
        {
            if (_definition.Kind != WidgetKind.Rainmeter || string.IsNullOrWhiteSpace(_definition.PackageDirectory)) throw new InvalidOperationException("Not a Rainmeter widget.");
            var entry = Path.GetFullPath(Path.Combine(_definition.PackageDirectory, _definition.EntryPoint ?? "index.html"));
            var packageRoot = Path.GetFullPath(_definition.PackageDirectory) + Path.DirectorySeparatorChar;
            if (!entry.StartsWith(packageRoot, StringComparison.OrdinalIgnoreCase) || !File.Exists(entry))
                throw new FileNotFoundException("The generated Rainmeter widget entry file is missing.", entry);

            var web = new WebView2 { IsHitTestVisible = true };
            _webView = web;
            web.NavigationStarting += (_, args) => { if (!IsAllowedLocalUri(args.Uri)) args.Cancel = true; };
            web.NavigationCompleted += (_, args) =>
            {
                if (_closing) return;
                if (args.IsSuccess) root.Children.Remove(_status);
                else _status.Text = "This Rainmeter skin could not be displayed. Native scripts and plugins are not supported.";
            };

            // Add WebView2 before initialization. A stalled runtime must not leave a separate blank/loading window.
            Grid.SetRow(web, 1); root.Children.Add(web);
            var environment = await CoreWebView2Environment.CreateAsync(null, Path.Combine(_definition.PackageDirectory, ".webview"), new CoreWebView2EnvironmentOptions("--disable-features=msWebOOUI,msPdfOOUI"));
            var ensureTask = web.EnsureCoreWebView2Async(environment);
            if (await System.Threading.Tasks.Task.WhenAny(ensureTask, System.Threading.Tasks.Task.Delay(TimeSpan.FromSeconds(15))) != ensureTask)
                throw new TimeoutException("WebView2 initialization timed out.");
            await ensureTask;
            if (web.CoreWebView2 is null) throw new InvalidOperationException("WebView2 did not initialize.");
            web.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
            web.CoreWebView2.Settings.AreDevToolsEnabled = false;
            web.CoreWebView2.Settings.IsStatusBarEnabled = false;
            web.CoreWebView2.Settings.IsZoomControlEnabled = false;
            web.CoreWebView2.Settings.AreHostObjectsAllowed = false;
            web.CoreWebView2.Settings.IsGeneralAutofillEnabled = false;
            web.CoreWebView2.Settings.IsPasswordAutosaveEnabled = false;
            web.CoreWebView2.Navigate(new Uri(entry).AbsoluteUri);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Rainmeter widget view failed for '{_definition.Id}'.", ex);
            if (!_closing)
            {
                _status.Text = ex is FileNotFoundException
                    ? "The converted Rainmeter skin entry is missing. Re-import the skin."
                    : "This Rainmeter skin could not be displayed. Native scripts and plugins are not supported.";
            }
        }
    }

    private ContextMenu BuildContextMenu()
    {
        var menu = new ContextMenu();
        var lockItem = new MenuItem { Header = "Lock position", IsCheckable = true, IsChecked = _state.Locked };
        lockItem.Click += (_, _) => { _state.Locked = lockItem.IsChecked; WidgetStateChanged?.Invoke(this); };
        var topItem = new MenuItem { Header = "Always on top", IsCheckable = true, IsChecked = _state.AlwaysOnTop };
        topItem.Click += (_, _) => { _state.AlwaysOnTop = topItem.IsChecked; Topmost = _state.AlwaysOnTop; WidgetStateChanged?.Invoke(this); };
        var hide = new MenuItem { Header = "Hide" }; hide.Click += (_, _) => HideRequested?.Invoke(this);
        var remove = new MenuItem { Header = "Remove" }; remove.Click += (_, _) => RemoveRequested?.Invoke(this);
        menu.Items.Add(lockItem); menu.Items.Add(topItem); menu.Items.Add(hide); menu.Items.Add(remove);
        return menu;
    }

    private void DragStart(object sender, MouseButtonEventArgs e)
    {
        if (_state.Locked || e.LeftButton != MouseButtonState.Pressed) return;
        try { DragMove(); } catch (InvalidOperationException) { }
        SaveBounds();
    }

    private void SaveBounds()
    {
        if (!IsLoaded) return;
        _state.Left = Left; _state.Top = Top; _state.Width = Width; _state.Height = Height;
        var centerX = Left + Width / 2; var centerY = Top + Height / 2;
        var monitor = DesktopWallpaperApi.GetMonitors().FirstOrDefault(item => centerX >= item.Left && centerX < item.Right && centerY >= item.Top && centerY < item.Bottom);
        if (monitor is not null) _state.MonitorId = monitor.Id;
        WidgetStateChanged?.Invoke(this);
    }

    private void RestoreMonitorPlacement()
    {
        var monitors = DesktopWallpaperApi.GetMonitors();
        if (monitors.Count == 0) return;
        var monitor = monitors.FirstOrDefault(item => string.Equals(item.Id, _state.MonitorId, StringComparison.OrdinalIgnoreCase))
                      ?? monitors.FirstOrDefault(item => _state.Left + Width / 2 >= item.Left && _state.Left + Width / 2 < item.Right && _state.Top + Height / 2 >= item.Top && _state.Top + Height / 2 < item.Bottom)
                      ?? monitors[0];
        _state.MonitorId = monitor.Id;
        Left = Math.Clamp(_state.Left, monitor.Left, Math.Max(monitor.Left, monitor.Right - Width));
        Top = Math.Clamp(_state.Top, monitor.Top, Math.Max(monitor.Top, monitor.Bottom - Height));
    }

    private bool IsAllowedLocalUri(string uri)
    {
        if (string.IsNullOrWhiteSpace(_definition.PackageDirectory) || !Uri.TryCreate(uri, UriKind.Absolute, out var candidate) || !candidate.IsFile) return false;
        var root = Path.GetFullPath(_definition.PackageDirectory) + Path.DirectorySeparatorChar;
        try { return Path.GetFullPath(candidate.LocalPath).StartsWith(root, StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }
}
