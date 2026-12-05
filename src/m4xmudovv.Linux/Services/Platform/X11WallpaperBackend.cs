using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using m4xmudovv.Models;
using m4xmudovv.Services;

namespace m4xmudovv.Linux.Services.Platform;

/// <summary>
/// Plain X11 integration: <c>feh</c> (or <c>nitrogen</c>) for images and <c>xwinwrap</c> plus <c>mpv</c> for video.
/// </summary>
internal sealed class X11WallpaperBackend : WallpaperBackendBase
{
    private static readonly Regex GeometryPattern = new(
        @"(?<w>\d+)x(?<h>\d+)(?<x>[+-]\d+)(?<y>[+-]\d+)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly string? _feh;
    private readonly string? _nitrogen;
    private readonly string? _xwinwrap;
    private readonly string? _mpv;

    public X11WallpaperBackend(string? feh, string? nitrogen, string? xwinwrap, string? mpv, string? limitation)
        : base("X11 (feh/nitrogen, xwinwrap+mpv)", feh is not null || nitrogen is not null, xwinwrap is not null && mpv is not null, false, limitation)
    {
        _feh = feh;
        _nitrogen = nitrogen;
        _xwinwrap = xwinwrap;
        _mpv = mpv;
    }

    protected override async Task<WallpaperApplyResult> ApplyCoreAsync(
        WallpaperItem wallpaper,
        WallpaperApplyOptions options,
        CancellationToken cancellationToken)
    {
        if (wallpaper.Type == WallpaperType.Video)
            return await ApplyVideoAsync(wallpaper, options, cancellationToken).ConfigureAwait(false);

        StopHelpers();
        var attempts = new List<string>();

        if (_feh is not null)
        {
            var result = await RunToolAsync(_feh, [FehMode(options.FitMode), wallpaper.FilePath], cancellationToken).ConfigureAwait(false);
            if (result.Succeeded)
            {
                var message = $"X11 wallpaper set to “{wallpaper.Title}” with feh ({options.FitMode}).";
                AppLog.Info("=== Image wallpaper OK via feh: " + message);
                return WallpaperApplyResult.Ok(message);
            }
            attempts.Add("feh: " + result.Describe());
        }

        if (_nitrogen is not null)
        {
            var result = await RunToolAsync(_nitrogen, [NitrogenMode(options.FitMode), wallpaper.FilePath], cancellationToken).ConfigureAwait(false);
            if (result.Succeeded)
            {
                var message = $"X11 wallpaper set to “{wallpaper.Title}” with nitrogen ({options.FitMode}).";
                AppLog.Info("=== Image wallpaper OK via nitrogen: " + message);
                return WallpaperApplyResult.Ok(message);
            }
            attempts.Add("nitrogen: " + result.Describe());
        }

        return WallpaperApplyResult.FailWithLog(
            $"No X11 wallpaper tool applied “{wallpaper.Title}”.\n\n{string.Join("\n", attempts)}");
    }

    private async Task<WallpaperApplyResult> ApplyVideoAsync(
        WallpaperItem wallpaper,
        WallpaperApplyOptions options,
        CancellationToken cancellationToken)
    {
        if (_xwinwrap is null || _mpv is null)
            return WallpaperApplyResult.Fail(Limitation ?? "Video wallpapers require xwinwrap and mpv.");

        StopHelpers();
        var geometry = await ResolveGeometryAsync(cancellationToken).ConfigureAwait(false);

        var arguments = new List<string> { "-g", geometry, "-ov", "-ni", "-s", "-nf", "--", _mpv, "--loop" };
        if (options.Volume <= 0)
        {
            arguments.Add("--no-audio");
        }
        else
        {
            var volume = (int)Math.Round(Math.Clamp(options.Volume, 0, 1) * 100);
            arguments.Add("--volume=" + volume.ToString(CultureInfo.InvariantCulture));
        }

        arguments.Add("--wid");
        arguments.Add("WID");

        if (options.SpeedRatio > 0 && Math.Abs(options.SpeedRatio - 1.0) > 0.001)
            arguments.Add("--speed=" + options.SpeedRatio.ToString("0.###", CultureInfo.InvariantCulture));

        switch (options.FitMode)
        {
            case WallpaperFitMode.Fill:
                arguments.Add("--panscan=1.0");
                break;
            case WallpaperFitMode.Stretch:
                arguments.Add("--keepaspect=no");
                break;
        }

        arguments.Add(wallpaper.FilePath);

        var helper = StartHelper(_xwinwrap, arguments, canPause: false);
        if (helper is null)
            return WallpaperApplyResult.FailWithLog($"xwinwrap could not be started for “{wallpaper.Title}”.");

        var earlyFailure = await WaitForEarlyExitAsync(helper, wallpaper.Title, cancellationToken).ConfigureAwait(false);
        if (earlyFailure is not null) return earlyFailure;

        var message = $"Video wallpaper “{wallpaper.Title}” is playing through xwinwrap+mpv on {geometry} ({options.SpeedRatio:0.##}x).";
        AppLog.Info("=== Video wallpaper OK via xwinwrap+mpv: " + message);
        return WallpaperApplyResult.Ok(message);
    }

    private async Task<string> ResolveGeometryAsync(CancellationToken cancellationToken)
    {
        var xrandr = ExecutableLocator.Find("xrandr");
        if (xrandr is null)
        {
            AppLog.Warn("xrandr was not found; assuming a 1920x1080 virtual screen for the video wallpaper.");
            return "1920x1080+0+0";
        }

        var result = await RunToolAsync(xrandr, ["--query"], cancellationToken).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            AppLog.Warn($"xrandr --query failed; assuming a 1920x1080 virtual screen: {result.Describe()}");
            return "1920x1080+0+0";
        }

        var left = int.MaxValue;
        var top = int.MaxValue;
        var right = int.MinValue;
        var bottom = int.MinValue;

        foreach (var rawLine in result.StandardOutput.Split('\n'))
        {
            var line = rawLine.Trim();
            if (!line.Contains(" connected", StringComparison.Ordinal)) continue;

            var match = GeometryPattern.Match(line);
            if (!match.Success) continue;

            var x = int.Parse(match.Groups["x"].Value, CultureInfo.InvariantCulture);
            var y = int.Parse(match.Groups["y"].Value, CultureInfo.InvariantCulture);
            var width = int.Parse(match.Groups["w"].Value, CultureInfo.InvariantCulture);
            var height = int.Parse(match.Groups["h"].Value, CultureInfo.InvariantCulture);

            left = Math.Min(left, x);
            top = Math.Min(top, y);
            right = Math.Max(right, x + width);
            bottom = Math.Max(bottom, y + height);
        }

        if (right <= left || bottom <= top)
        {
            AppLog.Warn("No connected output geometry was found in xrandr; assuming a 1920x1080 virtual screen.");
            return "1920x1080+0+0";
        }

        return $"{right - left}x{bottom - top}{FormatOffset(left)}{FormatOffset(top)}";
    }

    /// <summary>Formats an X geometry offset: a negative coordinate is written as <c>-1920</c>, not <c>+-1920</c>.</summary>
    private static string FormatOffset(int value) =>
        value >= 0
            ? "+" + value.ToString(CultureInfo.InvariantCulture)
            : value.ToString(CultureInfo.InvariantCulture);

    private static string FehMode(WallpaperFitMode fit) => fit switch
    {
        WallpaperFitMode.Fit => "--bg-max",
        WallpaperFitMode.Stretch => "--bg-scale",
        WallpaperFitMode.Center => "--bg-center",
        WallpaperFitMode.Span => "--bg-scale",
        _ => "--bg-fill"
    };

    private static string NitrogenMode(WallpaperFitMode fit) => fit switch
    {
        WallpaperFitMode.Fit => "--set-scaled",
        WallpaperFitMode.Stretch => "--set-scaled",
        WallpaperFitMode.Center => "--set-centered",
        WallpaperFitMode.Span => "--set-scaled",
        _ => "--set-zoom-fill"
    };
}
