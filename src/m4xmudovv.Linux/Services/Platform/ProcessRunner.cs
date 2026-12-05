using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using m4xmudovv.Services;

namespace m4xmudovv.Linux.Services.Platform;

/// <summary>Outcome of a short-lived helper command.</summary>
internal sealed record ToolResult(int ExitCode, string StandardOutput, string StandardError)
{
    public bool Succeeded => ExitCode == 0;

    /// <summary>Best available diagnostic text (stderr first, then stdout), trimmed and length-limited.</summary>
    public string Describe()
    {
        var text = string.IsNullOrWhiteSpace(StandardError) ? StandardOutput : StandardError;
        text = text.Trim();
        if (text.Length == 0) return "The command exited with code " + ExitCode + ".";
        return text.Length <= 800 ? text : text[..800] + "...";
    }
}

/// <summary>
/// Runs short-lived desktop helper commands. Arguments are always passed through
/// <see cref="ProcessStartInfo.ArgumentList"/> so no shell quoting or injection is possible.
/// Failures are returned, never thrown, except a cancellation requested by the caller.
/// </summary>
internal static class ProcessRunner
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(15);

    public static async Task<ToolResult> RunAsync(
        string executable,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken,
        TimeSpan? timeout = null)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var argument in arguments) startInfo.ArgumentList.Add(argument);

        using var process = new Process { StartInfo = startInfo };
        try
        {
            if (!process.Start())
                return new ToolResult(-1, string.Empty, $"Could not start '{executable}'.");

            var stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var stderr = process.StandardError.ReadToEndAsync(cancellationToken);

            using var timeoutSource = new CancellationTokenSource(timeout ?? DefaultTimeout);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutSource.Token);
            try
            {
                await process.WaitForExitAsync(linked.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                TryKill(process);
                // A killed child may have left a grandchild holding the pipe open. Bound the drain so the
                // timeout path can never hang the caller forever.
                var drain = Task.WhenAll(SafeReadAsync(stdout), SafeReadAsync(stderr));
                try { await drain.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); }
                catch (TimeoutException) { }
                return new ToolResult(-1, string.Empty, $"'{executable}' timed out after {(timeout ?? DefaultTimeout).TotalSeconds:0.#} seconds.");
            }

            var result = new ToolResult(
                process.ExitCode,
                await SafeReadAsync(stdout).ConfigureAwait(false),
                await SafeReadAsync(stderr).ConfigureAwait(false));

            if (!result.Succeeded)
                AppLog.Warn($"Command failed ({result.ExitCode}): {executable} {string.Join(' ', arguments)} — {result.Describe()}");
            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            TryKill(process);
            throw;
        }
        catch (Exception exception)
        {
            AppLog.Warn($"Could not run '{executable}'.", exception);
            return new ToolResult(-1, string.Empty, exception.Message);
        }
    }

    private static async Task<string> SafeReadAsync(Task<string> read)
    {
        try { return await read.ConfigureAwait(false); }
        catch (Exception) { return string.Empty; }
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch (Exception)
        {
            // Already exited or no longer killable.
        }
    }
}

/// <summary>
/// A long-running helper (for example <c>mpvpaper</c>) with best-effort pause/resume and reliable teardown.
/// </summary>
internal sealed class ManagedProcess : IDisposable
{
    private const int SigStop = 19;
    private const int SigCont = 18;

    private readonly Process _process;
    private readonly StringBuilder _stderr = new();
    private readonly object _stderrGate = new();
    private bool _paused;
    private bool _disposed;

    private ManagedProcess(Process process, bool canPause)
    {
        _process = process;
        CanPause = canPause;
        try
        {
            _process.ErrorDataReceived += (_, args) =>
            {
                if (string.IsNullOrEmpty(args.Data)) return;
                lock (_stderrGate)
                {
                    if (_stderr.Length < 4000) _stderr.AppendLine(args.Data);
                }
            };
            _process.BeginErrorReadLine();
        }
        catch (Exception)
        {
            // Diagnostics are best-effort.
        }
    }

    /// <summary>Starts a helper process that stays alive for the duration of the wallpaper.</summary>
    public static ManagedProcess? Start(string executable, IReadOnlyList<string> arguments, bool canPause)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            UseShellExecute = false,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var argument in arguments) startInfo.ArgumentList.Add(argument);

        var process = new Process { StartInfo = startInfo };
        try
        {
            if (!process.Start())
            {
                process.Dispose();
                return null;
            }
            return new ManagedProcess(process, canPause);
        }
        catch (Exception exception)
        {
            AppLog.Warn($"Could not start helper '{executable}'.", exception);
            process.Dispose();
            return null;
        }
    }

    public bool CanPause { get; }

    public int Id
    {
        get
        {
            try { return _process.Id; }
            catch (Exception) { return -1; }
        }
    }

    public bool IsRunning
    {
        get
        {
            try { return !_process.HasExited; }
            catch (Exception) { return false; }
        }
    }

    /// <summary>Captured stderr, used to explain a helper that exited immediately.</summary>
    public string Diagnostics
    {
        get
        {
            lock (_stderrGate) return _stderr.ToString().Trim();
        }
    }

    public bool Pause()
    {
        if (!CanPause || _paused || !IsRunning) return false;
        if (!Signal(SigStop)) return false;
        _paused = true;
        return true;
    }

    public bool Resume()
    {
        if (!_paused || !IsRunning) return false;
        if (!Signal(SigCont)) return false;
        _paused = false;
        return true;
    }

    /// <summary>Kills the helper and every child it spawned without blocking the caller.</summary>
    public void Stop()
    {
        try
        {
            if (!_process.HasExited) _process.Kill(entireProcessTree: true);
        }
        catch (Exception)
        {
            // The process may have exited between the check and the kill.
        }
    }

    private bool Signal(int signal)
    {
        try
        {
            return kill(_process.Id, signal) == 0;
        }
        catch (Exception)
        {
            // libc is unavailable or the process is gone; pause/resume simply does nothing.
            return false;
        }
    }

    [System.Runtime.InteropServices.DllImport("libc", SetLastError = true)]
    private static extern int kill(int pid, int signal);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
        _process.Dispose();
    }
}
