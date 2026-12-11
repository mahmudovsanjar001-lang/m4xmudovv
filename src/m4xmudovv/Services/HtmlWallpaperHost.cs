using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

namespace m4xmudovv.Services;

/// <summary>Creates one WebView2 HTML wallpaper window per monitor.</summary>
internal sealed class HtmlWallpaperHost
{
    private static readonly TimeSpan OpenTimeout = TimeSpan.FromSeconds(15);
    private readonly List<HtmlWallpaperWindow> _windows = new();

    // One environment per running HTML wallpaper set = one browser process for all monitors.
    // The default EnsureCoreWebView2Async() would create one environment (and browser process) per
    // control, which multiplies memory and background processes on multi-monitor systems.
    private Task<CoreWebView2Environment>? _environment;

    public bool IsRunning => _windows.Count > 0;

    public async Task<WallpaperApplyResult> StartAsync(string path, string title, CancellationToken cancellationToken)
    {
        Stop();
        AppLog.Info($"=== HTML wallpaper requested: '{title}' path='{path}'");
        if (!File.Exists(path)) return WallpaperApplyResult.FailWithLog(LocalizationService.F("host.html.fileMissing", title));

        var layout = NativeMethods.DiscoverShell();
        for (var attempt = 2; !layout.IsValid && attempt <= 5; attempt++)
        {
            AppLog.Warn($"HTML shell discovery attempt {attempt - 1} failed: {layout.Error}. Retrying…");
            await Task.Delay(300, cancellationToken);
            layout = NativeMethods.DiscoverShell();
        }
        if (!layout.IsValid) return WallpaperApplyResult.FailWithLog(LocalizationService.F("host.html.startFailed", layout.Error));

        var monitors = DesktopWallpaperApi.GetMonitors();
        if (monitors.Count == 0) return WallpaperApplyResult.FailWithLog(LocalizationService.T("host.html.noMonitors"));
        var targets = layout.IsRaisedDesktop && layout.ShellDefView != IntPtr.Zero
            ? new List<AttachTarget> { new(layout.Progman, layout.ShellDefView, LocalizationService.T("attach.target.raisedDesktop"), UseLayeredParenting: true) }
            : new List<AttachTarget> { new(layout.WorkerW, IntPtr.Zero, LocalizationService.T("attach.target.workerw")) };
        if (layout.IsProgmanChild && !layout.IsRaisedDesktop)
            targets.Add(new AttachTarget(layout.Progman, NativeMethods.HWND_BOTTOM, LocalizationService.T("attach.target.progmanBottom")));

        try
        {
            // Local per-attempt list: Stop() can clear _windows while the WebView2 ready await is in flight.
            _environment = CoreWebView2Environment.CreateAsync();
            var attemptWindows = new List<HtmlWallpaperWindow>();
            foreach (var monitor in monitors)
            {
                var window = new HtmlWallpaperWindow(path, monitor, targets, _environment);
                attemptWindows.Add(window);
                _windows.Add(window);
                window.Show();
            }
            var all = Task.WhenAll(attemptWindows.Select(window => window.Ready));
            var finished = await Task.WhenAny(all, Task.Delay(OpenTimeout, cancellationToken));
            cancellationToken.ThrowIfCancellationRequested();
            if (!ReferenceEquals(finished, all))
                return Fail(LocalizationService.T("host.html.timeout"));

            var results = await all;
            var failures = new List<string>();
            var survivors = new List<HtmlWallpaperWindow>();
            for (var i = 0; i < attemptWindows.Count; i++)
            {
                if (results[i] is null) survivors.Add(attemptWindows[i]);
                else
                {
                    failures.Add(LocalizationService.F("host.monitorFailed", attemptWindows[i].Monitor.Id, results[i]));
                    attemptWindows[i].Stop();
                }
            }
            _windows.Clear();
            _windows.AddRange(survivors);
            if (_windows.Count == 0)
            {
                var detail = failures.Count > 0 ? failures[0] : LocalizationService.T("host.html.allFailed");
                return Fail(LocalizationService.F("host.html.loadFailed", detail));
            }

            var attached = string.Join(", ", _windows.Select(window => window.AttachedTo).Distinct());
            var message = LocalizationService.F("host.html.success", title, _windows.Count, monitors.Count, attached);
            if (failures.Count > 0) message += LocalizationService.F("host.problems", string.Join("; ", failures));
            AppLog.Info("=== HTML wallpaper OK: " + message);
            return WallpaperApplyResult.Ok(message);
        }
        catch (OperationCanceledException)
        {
            Stop();
            throw;
        }
        catch (Exception ex)
        {
            AppLog.Error("HTML wallpaper start failed.", ex);
            return Fail(LocalizationService.F("host.html.startFailed", ex.Message));
        }
    }

    public void Stop()
    {
        foreach (var window in _windows) window.Stop();
        _windows.Clear();
        // Drop the shared environment so the WebView2 browser process can exit when the wallpaper is stopped.
        _environment = null;
    }

    private WallpaperApplyResult Fail(string message)
    {
        Stop();
        DesktopWallpaperApi.ReapplyCurrent();
        return WallpaperApplyResult.FailWithLog(message);
    }
}
