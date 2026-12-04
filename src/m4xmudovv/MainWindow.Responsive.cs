using System.Windows;

namespace m4xmudovv;

/// <summary>Collapses the navigation rail at compact window widths without changing application behavior.</summary>
public partial class MainWindow
{
    private const double CompactBreakpoint = 1280;
    private const double SidebarWidthFull = 236;
    private const double SidebarWidthCompact = 76;
    private const double DetailsWidthFull = 388;
    private const double DetailsWidthCompact = 344;
    private bool? _compactLayout;

    private void Window_OnResponsiveSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var compact = e.NewSize.Width < CompactBreakpoint;
        if (_compactLayout == compact) return;
        _compactLayout = compact;
        SidebarColumn.Width = new GridLength(compact ? SidebarWidthCompact : SidebarWidthFull);
        DetailsColumn.Width = new GridLength(compact ? DetailsWidthCompact : DetailsWidthFull);
        Resources["NavLabelVisibility"] = compact ? Visibility.Collapsed : Visibility.Visible;
    }
}
