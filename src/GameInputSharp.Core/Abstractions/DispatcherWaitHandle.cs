// GameInputSharp.Abstractions — advanced dispatcher wait handle.
// This is a third-party C# wrapper library. It requires the official Microsoft.GameInput NuGet package.

using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using GameInputSharp.Core.Native;
using Microsoft.Win32.SafeHandles;

namespace GameInputSharp.Abstractions;

/// <summary>
/// Holds a GameInput dispatcher and its wait handle. Wait on <see cref="WaitHandle"/> (e.g. <c>WaitHandle.WaitOne(100)</c>) instead of polling <see cref="GameInputManager.DispatchCallbacks"/>.
/// Dispose to release the native dispatcher and close the handle.
/// </summary>
/// <remarks>
/// Created via <see cref="GameInputManager.CreateDispatcherWaitHandle"/>. The wait handle is signalled when the dispatcher has work to process.
/// Useful for threading: block a thread on the handle and call <see cref="GameInputManager.DispatchCallbacks"/> when signalled.
/// </remarks>
[SupportedOSPlatform("windows")]
public sealed class DispatcherWaitHandle : IDisposable
{
    private IntPtr _dispatcherPtr;
    private readonly NativeWaitHandle _waitHandle;

    internal DispatcherWaitHandle(IntPtr dispatcherPtr, IntPtr waitHandlePtr)
    {
        _dispatcherPtr = dispatcherPtr;
        _waitHandle = new NativeWaitHandle(waitHandlePtr);
    }

    internal bool IsDisposed => _dispatcherPtr == IntPtr.Zero;

    internal void Dispatch(ulong quotaMicroseconds) => new IGameInputDispatcher(_dispatcherPtr).Dispatch(quotaMicroseconds);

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
        if (_dispatcherPtr != IntPtr.Zero)
        {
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
