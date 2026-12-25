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
/// The wait handle is signalled when new work arrives, not while old work is left over. So dispatch first, until
/// <see cref="GameInputManager.DispatchCallbacks"/> returns false, and then wait:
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
    private readonly NativeWaitHandle _waitHandle;

    internal DispatcherWaitHandle(GameInputManager owner, IntPtr dispatcherPtr, IntPtr waitHandlePtr)
    {
        _owner = owner;
        _dispatcherPtr = dispatcherPtr;
        _waitHandle = new NativeWaitHandle(waitHandlePtr);
        lock (s_live)
            s_live.Add(this);
    }

    /// <summary>Runs the native dispatcher if one exists in this process, whoever created it. Returns true if the quota ran out before the work did.</summary>
    internal static bool Dispatch(GameInputManager manager, ulong quotaMicroseconds)
    {
        lock (s_live)
        {
            var handle = s_live.Find(h => h._owner == manager) ?? s_live.FirstOrDefault();
            return handle != null && new IGameInputDispatcher(handle._dispatcherPtr).Dispatch(quotaMicroseconds);
        }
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
                Marshal.Release(_dispatcherPtr);
            _dispatcherPtr = IntPtr.Zero;
        }
        _waitHandle.Dispose();
        GC.SuppressFinalize(this);
    }

    private sealed class NativeWaitHandle : WaitHandle
    {
        public NativeWaitHandle(IntPtr handle) => SafeWaitHandle = new SafeWaitHandle(handle, ownsHandle: true);
    }
}
