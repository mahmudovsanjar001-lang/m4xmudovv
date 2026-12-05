using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using m4xmudovv.Services;
using m4xmudovv.ViewModels;

namespace m4xmudovv.Linux.ViewModels;

/// <summary>About page: version, system information, updates and credits.</summary>
public sealed partial class MainViewModel
{
    private string _updateStatusText = "Check whether a newer version of m4xmudovv is available.";

    public string AppName => "m4xmudovv";

    public Version AppVersion => Assembly.GetExecutingAssembly().GetName().Version ?? new Version(3, 3, 2, 0);

    public string VersionText => $"{AppVersion.Major}.{AppVersion.Minor}.{AppVersion.Build}";

    public string ArchitectureText =>
        $"{RuntimeInformation.OSDescription.Trim()} • system {RuntimeInformation.OSArchitecture} • app {RuntimeInformation.ProcessArchitecture}";

    public string TaglineText => "Live wallpapers for the Linux desktop";

    public string UpdateStatusText
    {
        get => _updateStatusText;
        private set => SetField(ref _updateStatusText, value);
    }

    public string LicenseText =>
        "No license file is bundled with this build. Until the author adds one, all rights remain with the author.";

    public string AcknowledgementsText =>
        ".NET 8 and Avalonia UI are © their respective authors and released under the MIT License. " +
        "Card and navigation icons use Material Design geometry (Apache-2.0) and are drawn as vectors, not a system icon font. " +
        "Video thumbnails and metadata optionally use FFmpeg/ffprobe, which are not bundled with this build.";

    public string SupportEmail => "sanjarplus14@gmail.com";

    public string TelegramUrl => "https://t.me/m4xmudovv";

    public RelayCommand OpenSupportCommand { get; private set; } = null!;
    public RelayCommand OpenTelegramCommand { get; private set; } = null!;

    private void BuildAbout()
    {
        OpenSupportCommand = new RelayCommand(() => OpenExternal($"mailto:{SupportEmail}"));
        OpenTelegramCommand = new RelayCommand(() => OpenExternal(TelegramUrl));
    }

    private static void OpenExternal(string target)
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = "xdg-open",
                UseShellExecute = false,
            };
            startInfo.ArgumentList.Add(target);
            Process.Start(startInfo);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Could not open '{target}'.", ex);
        }
    }
}
