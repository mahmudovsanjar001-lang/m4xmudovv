using System;
using System.Threading;

namespace m4xmudovv.Services;

/// <summary>
/// Only one copy may run: two copies would fight over library.json/settings.json and show two tray icons.
/// A second launch asks the first one to show its window.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private readonly Mutex _mutex;
    private readonly EventWaitHandle _showSignal;
    private RegisteredWaitHandle? _registration;

    public SingleInstance(string name)
    {
        // Windows uses the per-session "Local\" namespace. On Unix, named mutexes/events are already user-scoped
        // and the Windows prefix would become part of the file name, so use a portable prefix there.
        var scope = OperatingSystem.IsWindows() ? "Local\\" : "m4xmudovv.";
        _mutex = new Mutex(true, scope + name, out var created);
        IsFirst = created;
        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, scope + name + ".show");
    }

    public bool IsFirst { get; }

    public void SignalFirstInstance() => _showSignal.Set();

    /// <summary>Calls <paramref name="onSignal"/> (on a thread-pool thread) whenever another launch is attempted.</summary>
    public void ListenForSignal(Action onSignal)
    {
        _registration = ThreadPool.RegisterWaitForSingleObject(_showSignal, (_, _) => onSignal(), null, Timeout.Infinite, false);
    }

    public void Dispose()
    {
        _registration?.Unregister(null);
        _showSignal.Dispose();
        if (IsFirst)
        {
            try { _mutex.ReleaseMutex(); } catch (ApplicationException) { }
        }
        _mutex.Dispose();
    }
}
