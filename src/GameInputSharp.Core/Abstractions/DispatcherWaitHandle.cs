// GameInputSharp.Abstractions — advanced dispatcher wait handle.
// This is a third-party C# wrapper library. It requires the official Microsoft.GameInput NuGet package.

using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using GameInputSharp.Core.Native;
using Microsoft.Win32.SafeHandles;

namespace GameInputSharp.Abstractions;

/// <summary>
/// Holds a GameInput dispatcher and its wait handle. Wait on <see cref="WaitHandle"/> between calls to <see cref="GameInputManager.DispatchCallbacks"/> instead of polling.
/// Dispose to release the native dispatcher and close the handle.
/// </summary>
/// <remarks>
/// Created via <see cref="GameInputManager.CreateDispatcherWaitHandle"/> and disposed with that manager at the latest.
/// Dispatch first and wait afterwards, because the first call to <see cref="GameInputManager.DispatchCallbacks"/> is what
/// registers for <see cref="GameInputManager.DeviceCallback"/>:
/// <code>
/// while (running)
/// {
///     while (manager.DispatchCallbacks()) { }
///     waitHandle.WaitHandle.WaitOne(100);
/// }
/// </code>
/// </remarks>
[SupportedOSPlatform("windows")]
public sealed class DispatcherWaitHandle : IDisposable
{
    // Every dispatcher in the process. GameInput delivers callbacks on a worker thread until the application creates a
    // dispatcher; from then on it delivers the callbacks of all managers only from Dispatch. All dispatchers share one queue,
    // so any of them serves every manager. The list is also the lock for using and releasing a dispatcher.
    private static readonly List<DispatcherWaitHandle> s_live = new();

    private readonly GameInputManager _owner;
    private IntPtr _dispatcherPtr;
    private readonly EventWaitHandle _waitHandle;

    internal DispatcherWaitHandle(GameInputManager owner, IntPtr dispatcherPtr, IntPtr waitHandlePtr)
    {
        _owner = owner;
        _dispatcherPtr = dispatcherPtr;
        _waitHandle = new EventWaitHandle(false, EventResetMode.AutoReset);
        _waitHandle.SafeWaitHandle.Dispose();
        _waitHandle.SafeWaitHandle = new SafeWaitHandle(waitHandlePtr, ownsHandle: true);
        lock (s_live)
            s_live.Add(this);
        Signal();  // for an application that waits first: DispatchCallbacks has to run once to register for events
    }

    /// <summary>Runs the native dispatcher if one exists in this process, whoever created it. Returns true if the quota ran out before the work did.</summary>
    internal static bool Dispatch(GameInputManager manager, ulong quotaMicroseconds)
    {
        lock (s_live)
        {
            var handle = s_live.Find(h => h._owner == manager) ?? s_live.FirstOrDefault();
            if (handle == null)
                return false;
            bool more = new IGameInputDispatcher(handle._dispatcherPtr).Dispatch(quotaMicroseconds);

            // GameInput signals one dispatcher per callback, and only once. Wake whoever still has something to do: the
            // caller if the quota ran out, and the managers whose events this call has just put into their queues.
            foreach (var h in s_live)
            {
                if (h._owner == manager ? more : h._owner.HasQueuedEvents)
                    h.Signal();
            }
            return more;
        }
    }

    private void Signal()
    {
        try { _waitHandle.Set(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* GameInput does not promise the right to do this; the wait then ends with its timeout */ }
    }

    /// <summary>Disposes the handles that a manager created. Without this, the other managers would stay dependent on them.</summary>
    internal static void DisposeAll(GameInputManager owner)
    {
        DispatcherWaitHandle[] handles;
        lock (s_live)
            handles = s_live.Where(h => h._owner == owner).ToArray();
        foreach (var handle in handles)
            handle.Dispose();
    }

    /// <summary>
    /// Wait on this with <see cref="System.Threading.WaitHandle.WaitOne(int)"/>, or together with a stop event with
    /// <see cref="System.Threading.WaitHandle.WaitAny(System.Threading.WaitHandle[])"/>. Do not dispose; it is owned by this object.
    /// </summary>
    public WaitHandle WaitHandle => _waitHandle;

    /// <summary>The same handle in raw form, for native interop. Do not dispose; it is owned by this object.</summary>
    public SafeWaitHandle SafeWaitHandle => _waitHandle.SafeWaitHandle;

    /// <inheritdoc />
    public void Dispose()
    {
        lock (s_live)
        {
            if (s_live.Remove(this))
            {
                // Without a dispatcher, GameInput goes back to its worker thread, but forgets the callbacks that wait here.
                var dispatcher = new IGameInputDispatcher(_dispatcherPtr);
                while (s_live.Count == 0 && dispatcher.Dispatch(1000)) { }
                Marshal.Release(_dispatcherPtr);
            }
            _dispatcherPtr = IntPtr.Zero;
        }
        _waitHandle.Dispose();
        GC.SuppressFinalize(this);
    }
}
