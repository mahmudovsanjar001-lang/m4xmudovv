using System;
using System.IO;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace m4xmudovv.Services;

/// <summary>
/// Only one copy may run: two copies would fight over library.json/settings.json and show two tray icons.
/// A second launch asks the first one to show its window.
/// </summary>
/// <remarks>
/// Windows uses a named mutex plus a named event. Named events are not supported by .NET on Unix, so there the
/// signal travels over a per-user Unix domain socket in <c>XDG_RUNTIME_DIR</c>. The named mutex itself works on
/// both platforms and remains the single-instance authority.
/// </remarks>
public sealed class SingleInstance : IDisposable
{
    private readonly Mutex _mutex;
    private readonly string? _socketPath;
    private EventWaitHandle? _showSignal;
    private Socket? _listener;
    private CancellationTokenSource? _listenCancellation;
    private RegisteredWaitHandle? _registration;

    public SingleInstance(string name)
    {
        // Windows uses the per-session "Local\" namespace. On Unix, named mutexes are already user-scoped
        // and the Windows prefix would become part of the file name, so use a portable prefix there.
        var scope = OperatingSystem.IsWindows() ? "Local\\" : "m4xmudovv.";
        _mutex = new Mutex(true, scope + name, out var created);
        IsFirst = created;

        if (OperatingSystem.IsWindows())
        {
            _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, scope + name + ".show");
        }
        else
        {
            _socketPath = SocketPath(name);
        }
    }

    public bool IsFirst { get; }

    public void SignalFirstInstance()
    {
        if (_showSignal is not null)
        {
            _showSignal.Set();
            return;
        }

        if (_socketPath is null) return;

        // The first instance binds its socket after Avalonia has started, so a very quick second
        // launch (double-clicking the icon) can arrive before the listener exists. Retry briefly
        // instead of silently dropping the "show your window" request.
        for (var attempt = 0; attempt < 20; attempt++)
        {
            try
            {
                using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                socket.Connect(new UnixDomainSocketEndPoint(_socketPath));
                socket.Send([1]);
                return;
            }
            catch (SocketException)
            {
                Thread.Sleep(50);
            }
            catch (Exception)
            {
                return;
            }
        }
    }

    /// <summary>
    /// Asks an already-running copy to show its window and returns true when one answered. Named mutexes on Unix
    /// are scoped to a process session, so a copy started in another session (<c>setsid</c>, <c>systemd-run</c>,
    /// a launcher that daemonises) still sees itself as first. The signal socket is session-independent, so it
    /// is the fallback authority there. A stale socket from a crash fails to connect and is ignored.
    /// </summary>
    public bool TrySignalRunningInstance()
    {
        if (!IsFirst || _showSignal is not null || _socketPath is null) return false;

        try
        {
            using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            socket.Connect(new UnixDomainSocketEndPoint(_socketPath));
            socket.Send([1]);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Calls <paramref name="onSignal"/> (on a thread-pool thread) whenever another launch is attempted.</summary>
    public void ListenForSignal(Action onSignal)
    {
        if (!IsFirst) return;

        if (_showSignal is not null)
        {
            _registration = ThreadPool.RegisterWaitForSingleObject(_showSignal, (_, _) => onSignal(), null, Timeout.Infinite, false);
            return;
        }

        if (_socketPath is null) return;

        try
        {
            // We hold the mutex, so an existing socket file belongs to an instance that exited without cleanup.
            if (File.Exists(_socketPath)) File.Delete(_socketPath);

            _listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            _listener.Bind(new UnixDomainSocketEndPoint(_socketPath));
            if (!OperatingSystem.IsWindows())
            {
                try
                {
                    // The socket only carries a "show the window" byte; keep it private to this user.
                    File.SetUnixFileMode(_socketPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                }
                catch (Exception)
                {
                    // XDG_RUNTIME_DIR is already 0700; a filesystem without Unix modes still works.
                }
            }

            _listener.Listen(4);
            _listenCancellation = new CancellationTokenSource();
            _ = AcceptSignalsAsync(_listener, onSignal, _listenCancellation.Token);
        }
        catch (Exception)
        {
            // A desktop without a usable runtime directory still runs; a second launch just will not surface it.
            DisposeListener();
        }
    }

    private static async Task AcceptSignalsAsync(Socket listener, Action onSignal, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                using var client = await listener.AcceptAsync(cancellationToken).ConfigureAwait(false);
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    try { onSignal(); }
                    catch (Exception) { /* user callbacks must not kill the listener */ }
                }, null);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (ObjectDisposedException)
            {
                return;
            }
            catch (SocketException ex)
            {
                // One transient accept error must not disable "show the window" for the rest of the session.
                if (cancellationToken.IsCancellationRequested) return;
                AppLog.Warn("The single-instance listener hit a socket error; retrying.", ex);
                try { await Task.Delay(250, cancellationToken).ConfigureAwait(false); }
                catch (OperationCanceledException) { return; }
            }
        }
    }

    private static string SocketPath(string name)
    {
        var runtimeDirectory = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
        if (string.IsNullOrWhiteSpace(runtimeDirectory) || !Directory.Exists(runtimeDirectory))
            runtimeDirectory = Path.GetTempPath();

        var user = Environment.UserName;
        foreach (var invalid in Path.GetInvalidFileNameChars())
            user = user.Replace(invalid, '_');

        return Path.Combine(runtimeDirectory, $"m4xmudovv-{user}-{name}.sock");
    }

    private void DisposeListener()
    {
        _listenCancellation?.Cancel();
        _listenCancellation?.Dispose();
        _listenCancellation = null;

        _listener?.Dispose();
        _listener = null;

        // Only the first instance owns the socket file. A second launch calls SignalFirstInstance and then
        // Dispose; deleting the path here would unlink the running instance's socket and silently break every
        // later "show the window" request.
        if (_socketPath is not null && IsFirst)
        {
            try
            {
                if (File.Exists(_socketPath)) File.Delete(_socketPath);
            }
            catch (Exception)
            {
                // A leftover socket file is cleaned up by the next first instance.
            }
        }
    }

    public void Dispose()
    {
        _registration?.Unregister(null);
        _registration = null;

        DisposeListener();

        _showSignal?.Dispose();
        _showSignal = null;

        if (IsFirst)
        {
            try { _mutex.ReleaseMutex(); } catch (ApplicationException) { }
        }
        _mutex.Dispose();
    }
}
