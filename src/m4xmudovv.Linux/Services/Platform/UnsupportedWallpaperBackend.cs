using System.Threading;
using System.Threading.Tasks;
using m4xmudovv.Models;
using m4xmudovv.Services;

namespace m4xmudovv.Linux.Services.Platform;

/// <summary>Fallback for sessions without a known wallpaper integration. Reports why nothing can be applied.</summary>
internal sealed class UnsupportedWallpaperBackend : WallpaperBackendBase
{
    public UnsupportedWallpaperBackend(string limitation)
        : base("Unsupported Linux session", false, false, false, limitation)
    {
    }

    protected override Task<WallpaperApplyResult> ApplyCoreAsync(
        WallpaperItem wallpaper,
        WallpaperApplyOptions options,
        CancellationToken cancellationToken) =>
        Task.FromResult(WallpaperApplyResult.Fail(Limitation ?? "This Linux session is not supported."));
}
