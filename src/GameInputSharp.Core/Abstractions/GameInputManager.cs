// GameInputSharp.Abstractions — high-level public APIs.
// This is a third-party C# wrapper library. It requires the official Microsoft.GameInput NuGet package.
// Not affiliated with, endorsed by, or supported by Microsoft Corporation. Intended for Windows PC development.

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using GameInputSharp.Core;
using GameInputSharp.Core.Native;
using GameInputSharp.Devices;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace GameInputSharp.Abstractions;

/// <summary>
/// Central manager for GameInput: device discovery, polling, and lifecycle.
/// </summary>
/// <remarks>
/// On Windows with the GameInput runtime installed, <see cref="GetDevices"/> returns gamepads and other controllers, keyboards, and mice.
/// If the runtime is missing or init fails, <see cref="GetDevices"/> returns an empty list without throwing.
/// Subscribe to <see cref="DeviceCallback"/> and call <see cref="DispatchCallbacks"/> from your game loop for connect/disconnect events.
/// Dispose the manager when done to release native references.
/// <para><strong>Thread safety:</strong> This manager is not thread-safe. Use it from a single thread (e.g. game loop) or synchronize access externally. Call <see cref="DispatchCallbacks"/> only from one thread.</para>
/// <para><strong>Disposal:</strong> On <see cref="Dispose"/>, the manager unregisters all callbacks and releases its native references. Do not call <see cref="Dispose"/> or <see cref="UnregisterCallback(ulong)"/> from inside a <see cref="DeviceCallback"/> or <see cref="ReadingCallback"/> handler. Callers own device wrappers returned from <see cref="GetDevices"/> and must dispose them when done. See docs/SECURITY.md.</para>
/// </remarks>
public sealed class GameInputManager : IDisposable
{
    private readonly ILogger _logger;
    private readonly Func<IGameInput?> _createGameInput;
    private readonly TimeSpan _firstDeviceTimeout;
    private bool _disposed;
    private IGameInput? _gameInput;
    private long _lastInitAttempt;
    private DeviceTracker? _deviceTracker;

    // Queues filled by native callbacks and drained by DispatchCallbacks, each with the context ID that native code passes back.
    private readonly DeviceEventQueue _deviceEvents = new();
    private readonly ReadingQueue _readings = new();
    private readonly ConcurrentQueue<SystemButtonEventArgs> _systemButtonEvents = new();
    private readonly ConcurrentQueue<KeyboardLayoutEventArgs> _keyboardLayoutEvents = new();
    private IntPtr _deviceEventsContext, _readingsContext, _systemButtonContext, _keyboardLayoutContext;
    private readonly List<ulong> _callbackTokens = new();
    private readonly List<DispatcherWaitHandle> _waitHandles = new();
    private bool _deviceCallbackRegistered;
    private bool _inCallback;

    /// <summary>Raised when a device connects or disconnects. Call <see cref="DispatchCallbacks"/> to pump.</summary>
    public event EventHandler<DeviceCallbackEventArgs>? DeviceCallback;

    /// <summary>Raised when a new input reading is available (after <see cref="RegisterReadingCallback(IInputDevice?, uint)"/> and <see cref="DispatchCallbacks"/>). Dispose <see cref="ReadingCallbackEventArgs.Reading"/> when done.</summary>
    public event EventHandler<ReadingCallbackEventArgs>? ReadingCallback;

    /// <summary>Creates a manager with optional logging.</summary>
    /// <param name="logger">Logger for diagnostics; uses NullLogger if not provided.</param>
    public GameInputManager(ILogger? logger = null)
        : this(logger, loadOnlyFromSystem32: false)
    {
    }

    /// <summary>Creates a manager with optional logging and DLL load policy.</summary>
    /// <param name="logger">Logger for diagnostics; uses NullLogger if not provided.</param>
    /// <param name="loadOnlyFromSystem32">If true, load GameInput DLL only from System32 (no app directory). Use for maximum security against DLL hijacking; see docs/SECURITY.md.</param>
    public GameInputManager(ILogger? logger, bool loadOnlyFromSystem32)
    {
        _logger = logger ?? NullLogger.Instance;
        _createGameInput = () => GameInputInterop.TryCreateGameInput(loadOnlyFromSystem32);
        _firstDeviceTimeout = TimeSpan.FromSeconds(2);
    }

    /// <summary>For tests: uses a given IGameInput implementation instead of loading the runtime.</summary>
    internal GameInputManager(ILogger? logger, Func<IGameInput?> createGameInput, TimeSpan firstDeviceTimeout)
    {
        _logger = logger ?? NullLogger.Instance;
        _createGameInput = createGameInput;
        _firstDeviceTimeout = firstDeviceTimeout;
    }

    /// <summary>
    /// Gets the currently connected input devices (gamepads and other controllers, keyboards, mice).
    /// </summary>
    /// <remarks>
    /// The first call waits for GameInput's device discovery, which takes about one second. Later calls return immediately and
    /// include devices that were connected in the meantime. One physical device can appear as several devices (for example a
    /// gaming mouse that also exposes a keyboard). While a <see cref="DispatcherWaitHandle"/> exists, the list changes only when
    /// you call <see cref="DispatchCallbacks"/>.
    /// </remarks>
    /// <returns>Collection of connected devices; the caller must dispose each one. Empty if the GameInput runtime is unavailable.</returns>
    /// <exception cref="ObjectDisposedException">Thrown if the manager has been disposed.</exception>
    public IReadOnlyList<IInputDevice> GetDevices()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var tracker = GetOrStartDeviceTracker();
        if (tracker == null)
        {
            _logger.LogDebug("GameInput not available (DLL missing or init failed).");
            return Array.Empty<IInputDevice>();
        }

        var list = new List<IInputDevice>();
        foreach (IntPtr ptr in tracker.GetDevices())
        {
            if (WrapDevice(ptr) is { } device)
                list.Add(device);
        }
        return list;
    }

    /// <summary>Wraps a device pointer and takes ownership of the reference; releases it if the device cannot be wrapped.</summary>
    private IInputDevice? WrapDevice(IntPtr devicePtr)
    {
        if (devicePtr == IntPtr.Zero)
            return null;
        var device = DeviceFactory.CreateFromNative(devicePtr);
        if (device == null)
        {
            _logger.LogDebug("Ignoring a device that is not a gamepad, controller, keyboard or mouse.");
            GameInputInterop.ReleaseDevice(devicePtr);
        }
        return device;
    }

    /// <summary>Tries to get a device by its stable ID (e.g. from <see cref="DeviceCallbackEventArgs.DeviceId"/>). Returns the first connected device that matches; use when you need a wrapper for a known ID without holding a reference.</summary>
    /// <param name="deviceId">Stable device ID string (same as <see cref="IInputDevice.DeviceId"/>).</param>
    /// <param name="device">Receives the device wrapper when found; caller owns and should dispose when done.</param>
    /// <returns>True if a device with the given ID was found.</returns>
    public bool TryGetDeviceByDeviceId(string? deviceId, out IInputDevice? device)
    {
        device = null;
        if (string.IsNullOrEmpty(deviceId)) return false;
        foreach (var d in GetDevices())
        {
            if (device == null && d.DeviceId == deviceId)
                device = d;
            else
                d.Dispose();
        }
        return device != null;
    }

    /// <summary>Diagnostic: paths and file existence for GameInput DLLs, and process bitness. Call when DLL fails to load.</summary>
    public (string GameInputDllPath, string GameInputRedistPath, bool GameInputDllExists, bool GameInputRedistExists, bool Is64BitProcess) GetLoadPaths()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return GameInputInterop.GetLoadPaths();
    }

    /// <summary>When the DLL file exists but load failed: returns the Win32 error and a short message (e.g. 126 = missing dependency).</summary>
    public (int Win32Error, string Message) GetLastLoadError()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return GameInputInterop.GetLastLoadError();
    }

    /// <summary>After init fails: returns the Win32 error and/or exception from the main load path (TryLoadByPath). Call this first before other load diagnostics so the value from the initial load attempt is still present.</summary>
    public (int Win32Error, string? ExceptionMessage) GetMainPathLoadFailure()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return GameInputInterop.GetMainPathLoadFailure();
    }

    /// <summary>Diagnostic: reports why GameInput might have failed to load. Call when init fails to see if the DLL is missing or initialization returned an error code.</summary>
    /// <returns>DllLoaded true if the native DLL was found and loaded; InitHResult is 0 on success, or the HRESULT from GameInputInitialize (e.g. 0x80004002 = E_NOINTERFACE when the runtime does not support the v3 API), or -1 if the DLL has no GameInputInitialize export (runtime older than 3.0).</returns>
    public (bool DllLoaded, int InitHResult) GetLoadDiagnostics()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return GameInputInterop.GetLoadDiagnostics();
    }

    /// <summary>Diagnostic: reports whether GameInput init succeeded and how many raw devices the API returned. Use when GetDevices() is empty to see if the DLL/init works but no devices are exposed (e.g. some controllers only appear under XInput).</summary>
    /// <returns>InitSucceeded true if the native runtime loaded and initialized; RawDeviceCount is the number of devices enumerated (before wrapping).</returns>
    public (bool InitSucceeded, int RawDeviceCount) GetDiagnostics()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var tracker = GetOrStartDeviceTracker();
        return (_gameInput != null, tracker?.Count ?? 0);
    }

    /// <summary>Gets the current timestamp in microseconds (for latency/timing).</summary>
    public ulong GetCurrentTimestamp()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var gi = GetOrCreateGameInput();
        return gi != null ? GameInputInterop.GetCurrentTimestamp(gi) : 0;
    }

    /// <summary>Finds a device by its app-local ID (e.g. from a previous enumeration). Caller owns the returned device; dispose when done. All-zero device IDs are rejected. See docs/SECURITY.md.</summary>
    /// <param name="deviceIdBytes">32-byte device ID (e.g. from <see cref="IInputDevice.DeviceId"/> decoded from hex, or from <see cref="CreateAggregateDevice"/>).</param>
    public IInputDevice? FindDeviceFromId(byte[] deviceIdBytes)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (deviceIdBytes == null || deviceIdBytes.Length < 32) return null;
        var gi = GetOrCreateGameInput();
        if (gi == null) return null;
        return WrapDevice(GameInputInterop.FindDeviceFromId(gi, deviceIdBytes));
    }

    /// <summary>Finds a device by platform-specific string. Caller owns the returned device; dispose when done.</summary>
    public IInputDevice? FindDeviceFromPlatformString(string platformString)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (string.IsNullOrEmpty(platformString)) return null;
        var gi = GetOrCreateGameInput();
        if (gi == null) return null;
        return WrapDevice(GameInputInterop.FindDeviceFromPlatformString(gi, platformString));
    }

    /// <summary>Sets the input focus policy. By default an application receives input only while it is in the foreground.</summary>
    /// <param name="policy"><see cref="GameInputFocusPolicy"/> flags, e.g. <see cref="GameInputFocusPolicy.Background"/>.</param>
    public void SetFocusPolicy(uint policy)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var gi = GetOrCreateGameInput();
        if (gi != null) GameInputInterop.SetFocusPolicy(gi, policy);
    }

    /// <summary>Gets the most recent reading from a device. Works for every input kind, including generic controllers.</summary>
    /// <param name="device">The device to read, or null for the most recent reading from any device.</param>
    /// <param name="inputKind"><see cref="GameInputKinds"/> flags the reading must contain, e.g. <see cref="GameInputKinds.Controller"/>.</param>
    /// <returns>The reading, or null if there is none. Dispose it when done.</returns>
    public GameInputReadingHandle? GetCurrentReading(IInputDevice? device, uint inputKind)
    {
        if (!TryGetReadingSource(device, out var gi, out IntPtr devicePtr))
            return null;
        IntPtr reading = GameInputInterop.GetCurrentReading(gi, devicePtr, inputKind);
        GC.KeepAlive(device);
        return WrapReading(reading);
    }

    /// <summary>Gets the reading that follows a reference reading. Use it to process every reading since the last frame instead of only the most recent one.</summary>
    /// <param name="reference">The reading to start from, usually the last one that was processed.</param>
    /// <param name="device">The device to read, or null for any device.</param>
    /// <param name="inputKind"><see cref="GameInputKinds"/> flags the reading must contain.</param>
    /// <remarks>GameInput keeps a limited history. If the reference is no longer part of it, this continues with the most recent reading; the readings in between are lost.</remarks>
    /// <returns>The next reading, or null if there is none yet. Dispose it when done.</returns>
    public GameInputReadingHandle? GetNextReading(GameInputReadingHandle reference, IInputDevice? device, uint inputKind)
    {
        ArgumentNullException.ThrowIfNull(reference);
        if (!TryGetReadingSource(device, out var gi, out IntPtr devicePtr) || reference.UnsafePointer == IntPtr.Zero)
            return null;
        IntPtr reading = GameInputInterop.GetNextReading(gi, reference.UnsafePointer, inputKind, devicePtr, out bool referenceTooOld);
        if (referenceTooOld)
        {
            // Also happens for the placeholder reading that exists before a device has sent any input.
            reading = GameInputInterop.GetCurrentReading(gi, devicePtr, inputKind);
            if (GameInputInterop.GetReadingTimestamp(reading) <= GameInputInterop.GetReadingTimestamp(reference.UnsafePointer))
            {
                GameInputInterop.ReleaseReading(reading);
                reading = IntPtr.Zero;
            }
        }
        GC.KeepAlive(device);
        return WrapReading(reading);
    }

    /// <summary>Gets the reading that precedes a reference reading. See <see cref="GetNextReading"/>.</summary>
    /// <param name="reference">The reading to start from.</param>
    /// <param name="device">The device to read, or null for any device.</param>
    /// <param name="inputKind"><see cref="GameInputKinds"/> flags the reading must contain.</param>
    /// <returns>The previous reading, or null if there is none. Dispose it when done.</returns>
    public GameInputReadingHandle? GetPreviousReading(GameInputReadingHandle reference, IInputDevice? device, uint inputKind)
    {
        ArgumentNullException.ThrowIfNull(reference);
        if (!TryGetReadingSource(device, out var gi, out IntPtr devicePtr) || reference.UnsafePointer == IntPtr.Zero)
            return null;
        IntPtr reading = GameInputInterop.GetPreviousReading(gi, reference.UnsafePointer, inputKind, devicePtr);
        GC.KeepAlive(device);
        return WrapReading(reading);
    }

    /// <summary>Resolves what to read from. Fails for a disposed device: its null pointer would mean "any device" to GameInput.</summary>
    private bool TryGetReadingSource(IInputDevice? device, [NotNullWhen(true)] out IGameInput? gameInput, out IntPtr devicePtr)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        devicePtr = device?.GetDevicePointer() ?? IntPtr.Zero;
        gameInput = device == null || devicePtr != IntPtr.Zero ? GetOrCreateGameInput() : null;
        return gameInput != null;
    }

    private static GameInputReadingHandle? WrapReading(IntPtr reading) =>
        reading != IntPtr.Zero ? new GameInputReadingHandle(reading, GameInputInterop.ReleaseReading) : null;

    /// <summary>Gets the current reading of one device and converts it. Returns null if the device is null or has no such reading.</summary>
    private T? ReadCurrentState<T>(IInputDevice? device, uint inputKind, Func<IntPtr, T?> read) where T : struct
    {
        if (device == null)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return null;
        }
        using var reading = GetCurrentReading(device, inputKind);
        return reading != null ? read(reading.UnsafePointer) : null;
    }

    /// <summary>Converts a reading. Returns null if the reading is null.</summary>
    private T? ReadState<T>(GameInputReadingHandle? reading, Func<IntPtr, T?> read) where T : struct
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return reading != null ? read(reading.UnsafePointer) : null;
    }

    /// <summary>Gets the current gamepad state (buttons, triggers, thumbsticks).</summary>
    /// <param name="gamepad">The gamepad device to poll.</param>
    /// <returns>Current state, or null if unavailable or device is not a gamepad.</returns>
    public GamepadState? GetCurrentGamepadState(GamepadDevice? gamepad) =>
        ReadCurrentState(gamepad, GameInputNative.GameInputKindGamepad, ToGamepadState);

    /// <summary>Gets the current mouse state (buttons, position, wheel).</summary>
    /// <param name="mouse">The mouse device to poll.</param>
    /// <returns>Current state, or null if unavailable.</returns>
    public MouseState? GetCurrentMouseState(MouseDevice? mouse) =>
        ReadCurrentState(mouse, GameInputNative.GameInputKindMouse, ToMouseState);

    /// <summary>Gets the current keyboard key states.</summary>
    /// <param name="keyboard">The keyboard device to poll.</param>
    /// <param name="maxKeys">Maximum number of key states to return (default 256). Capped at 1024. See docs/SECURITY.md.</param>
    /// <returns>Array of key states (may be empty if not a keyboard or no keys pressed).</returns>
    public KeyState[] GetCurrentKeyboardState(KeyboardDevice? keyboard, int maxKeys = 256)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (keyboard == null)
            return Array.Empty<KeyState>();
        using var reading = GetCurrentReading(keyboard, GameInputNative.GameInputKindKeyboard);
        return GetKeyboardStateFromReading(reading, maxKeys);
    }

    /// <summary>Gets the current sensors (motion) state for a device that supports sensors (e.g. gamepad with gyro).</summary>
    public SensorsState? GetCurrentSensorsState(GamepadDevice? device) =>
        ReadCurrentState(device, GameInputNative.GameInputKindSensors, ToSensorsState);

    /// <summary>Gets the current arcade stick state for a device that supports it.</summary>
    public ArcadeStickState? GetCurrentArcadeStickState(GamepadDevice? device) =>
        ReadCurrentState(device, GameInputNative.GameInputKindArcadeStick, ToArcadeStickState);

    /// <summary>Gets the current flight stick state for a device that supports it.</summary>
    public FlightStickState? GetCurrentFlightStickState(GamepadDevice? device) =>
        ReadCurrentState(device, GameInputNative.GameInputKindFlightStick, ToFlightStickState);

    /// <summary>Gets the current racing wheel state for a device that supports it.</summary>
    public RacingWheelState? GetCurrentRacingWheelState(GamepadDevice? device) =>
        ReadCurrentState(device, GameInputNative.GameInputKindRacingWheel, ToRacingWheelState);

    /// <summary>Creates an aggregate device for the given input kind. Returns the 32-byte device ID; use <see cref="FindDeviceFromId"/> to get the device.</summary>
    public bool CreateAggregateDevice(uint inputKind, out byte[] deviceIdOut)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var gi = GetOrCreateGameInput();
        if (gi == null) { deviceIdOut = Array.Empty<byte>(); return false; }
        return GameInputInterop.CreateAggregateDevice(gi, inputKind, out deviceIdOut);
    }

    /// <summary>Disables an aggregate device by its 32-byte ID. All-zero device IDs are rejected. See docs/SECURITY.md.</summary>
    public bool DisableAggregateDevice(byte[] deviceIdBytes)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var gi = GetOrCreateGameInput();
        return gi != null && GameInputInterop.DisableAggregateDevice(gi, deviceIdBytes);
    }

    /// <summary>Creates a wait handle for the GameInput dispatcher. Wait on it instead of polling <see cref="DispatchCallbacks"/>; when signalled, call <see cref="DispatchCallbacks"/>. While the returned object exists, GameInput delivers callbacks in the whole process only from <see cref="DispatchCallbacks"/>, so keep calling it, and dispose the object when done.</summary>
    /// <returns>A disposable wrapper holding the dispatcher and wait handle, or null if creation failed.</returns>
    public DispatcherWaitHandle? CreateDispatcherWaitHandle()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var gi = GetOrCreateGameInput();
        if (gi == null) return null;
        if (!GameInputInterop.CreateDispatcherWaitHandle(gi, out IntPtr dispatcherPtr, out IntPtr waitHandlePtr))
            return null;
        var waitHandle = new DispatcherWaitHandle(dispatcherPtr, waitHandlePtr);
        _waitHandles.Add(waitHandle);
        return waitHandle;
    }

    /// <summary>Dispatches pending device and reading callbacks (call from game loop). Raises <see cref="DeviceCallback"/>, <see cref="ReadingCallback"/>, <see cref="SystemButtonPressed"/> and <see cref="KeyboardLayoutChanged"/>. After the first subscription to <see cref="DeviceCallback"/>, it is also raised for each device that is already connected. An exception thrown by a <see cref="ReadingCallback"/> handler is logged; exceptions from other handlers reach the caller. Call from a single thread only; the manager is not thread-safe.</summary>
    /// <param name="quotaMicroseconds">Max time to spend in the native dispatcher (e.g. 1000). Only used while a <see cref="DispatcherWaitHandle"/> exists; otherwise GameInput delivers callbacks on its own thread and this method only raises the events.</param>
    public void DispatchCallbacks(ulong quotaMicroseconds = 1000)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var gi = GetOrCreateGameInput();
        if (gi == null) return;

        if (!_deviceCallbackRegistered && DeviceCallback != null)
        {
            IntPtr context = GetContext(ref _deviceEventsContext, _deviceEvents);
            _deviceCallbackRegistered = GameInputInterop.RegisterDeviceCallback(
                gi, GameInputNative.GameInputDeviceAnyStatus, GameInputNative.GameInputAsyncEnumeration, context, out ulong token);
            if (_deviceCallbackRegistered)
                _callbackTokens.Add(token);
            else
                _logger.LogDebug("RegisterDeviceCallback failed.");
        }

        RunNativeDispatcher(quotaMicroseconds);

        while (_deviceEvents.TryDequeue(out var deviceArgs))
            Raise(DeviceCallback, deviceArgs!);

        while (_readings.TryDequeue(out IntPtr readingPtr, out bool hasOverrun))
        {
            var handle = new GameInputReadingHandle(readingPtr, GameInputInterop.ReleaseReading);
            if (ReadingCallback == null)
            {
                handle.Dispose();
                continue;
            }
            try
            {
                Raise(ReadingCallback, new ReadingCallbackEventArgs(handle, hasOverrun));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "A ReadingCallback handler threw an exception.");
                handle.Dispose();
            }
        }

        while (_systemButtonEvents.TryDequeue(out var buttonArgs))
        {
            // The native callback also reports releases.
            if ((buttonArgs.CurrentButtons & ~buttonArgs.PreviousButtons) != 0)
                Raise(SystemButtonPressed, buttonArgs);
        }

        while (_keyboardLayoutEvents.TryDequeue(out var layoutArgs))
            Raise(KeyboardLayoutChanged, layoutArgs);
    }

    /// <summary>
    /// GameInput delivers callbacks on a worker thread until the application creates a dispatcher; from then on it delivers them
    /// only from Dispatch. So this is needed (and does something) only while a <see cref="DispatcherWaitHandle"/> exists. All
    /// dispatchers share one queue, so it does not matter which one is used.
    /// </summary>
    private void RunNativeDispatcher(ulong quotaMicroseconds)
    {
        _waitHandles.RemoveAll(h => h.IsDisposed);
        if (_waitHandles.Count != 0)
            _waitHandles[0].Dispatch(quotaMicroseconds);
    }

    private void Raise<T>(EventHandler<T>? handler, T args)
    {
        _inCallback = true;
        try { handler?.Invoke(this, args); }
        finally { _inCallback = false; }
    }

    private static IntPtr GetContext(ref IntPtr contextId, object sink)
    {
        if (contextId == IntPtr.Zero)
            contextId = GameInputInterop.AddCallbackContext(sink);
        return contextId;
    }

    /// <summary>Registers for reading callbacks for the given device and input kind. Call <see cref="DispatchCallbacks"/> to pump; <see cref="ReadingCallback"/> will be raised. Dispose the reading handle in the handler. If <see cref="DispatchCallbacks"/> is not called often enough, the oldest readings are dropped and <see cref="ReadingCallbackEventArgs.HasOverrunOccurred"/> is set.</summary>
    /// <param name="device">The device to receive readings for (use <see cref="IInputDevice.GetDevicePointer"/> if passing a raw pointer from elsewhere).</param>
    /// <param name="inputKind">Input kind (e.g. <see cref="GameInputKinds.Gamepad"/>, <see cref="GameInputKinds.Keyboard"/>).</param>
    /// <returns>True if registration succeeded.</returns>
    public bool RegisterReadingCallback(IInputDevice? device, uint inputKind)
    {
        return RegisterReadingCallback(device, inputKind, out _);
    }

    /// <summary>Registers for reading callbacks and returns the callback token for use with <see cref="StopCallback"/>.</summary>
    /// <param name="device">The device to receive readings for.</param>
    /// <param name="inputKind">Input kind (e.g. <see cref="GameInputKinds.Gamepad"/>).</param>
    /// <param name="callbackToken">Receives the token to pass to <see cref="StopCallback"/> for fire-and-forget stop, or <see cref="UnregisterCallback(ulong)"/> to wait for completion.</param>
    public bool RegisterReadingCallback(IInputDevice? device, uint inputKind, out ulong callbackToken)
    {
        callbackToken = 0;
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (device == null) return false;
        var gi = GetOrCreateGameInput();
        if (gi == null) return false;
        IntPtr ptr = device.GetDevicePointer();
        if (ptr == IntPtr.Zero) return false;
        bool registered = GameInputInterop.RegisterReadingCallback(gi, ptr, inputKind, GetContext(ref _readingsContext, _readings), out ulong token);
        GC.KeepAlive(device);
        if (!registered)
        {
            _logger.LogDebug("RegisterReadingCallback failed for device {DeviceId} inputKind {InputKind}.", device.DeviceId, inputKind);
            return false;
        }
        callbackToken = token;
        _callbackTokens.Add(token);
        return true;
    }

    /// <summary>Registers for system button (e.g. Xbox guide) callbacks. Call <see cref="DispatchCallbacks"/> to pump; <see cref="SystemButtonPressed"/> is raised.</summary>
    public bool RegisterSystemButtonCallback(IInputDevice? device, uint buttonFilter)
    {
        return RegisterSystemButtonCallback(device, buttonFilter, out _);
    }

    /// <summary>Registers for system button callbacks and returns the callback token for use with <see cref="StopCallback"/>.</summary>
    /// <param name="device">The device to receive system button events for.</param>
    /// <param name="buttonFilter"><see cref="GameInputSystemButtons"/> flags (0 = all).</param>
    /// <param name="callbackToken">Receives the token to pass to <see cref="StopCallback"/> or <see cref="UnregisterCallback(ulong)"/>.</param>
    public bool RegisterSystemButtonCallback(IInputDevice? device, uint buttonFilter, out ulong callbackToken)
    {
        callbackToken = 0;
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (device == null) return false;
        var gi = GetOrCreateGameInput();
        if (gi == null) return false;
        IntPtr ptr = device.GetDevicePointer();
        if (ptr == IntPtr.Zero) return false;
        if (buttonFilter == 0)
            buttonFilter = GameInputSystemButtons.Guide | GameInputSystemButtons.Share;
        bool registered = GameInputInterop.RegisterSystemButtonCallback(gi, ptr, buttonFilter, GetContext(ref _systemButtonContext, _systemButtonEvents), out ulong token);
        GC.KeepAlive(device);
        if (!registered)
        {
            _logger.LogDebug("RegisterSystemButtonCallback failed for device {DeviceId} buttonFilter {ButtonFilter}.", device.DeviceId, buttonFilter);
            return false;
        }
        callbackToken = token;
        _callbackTokens.Add(token);
        return true;
    }

    /// <summary>Registers for keyboard layout change callbacks. Call <see cref="DispatchCallbacks"/> to pump; <see cref="KeyboardLayoutChanged"/> is raised.</summary>
    public bool RegisterKeyboardLayoutCallback(IInputDevice? device)
    {
        return RegisterKeyboardLayoutCallback(device, out _);
    }

    /// <summary>Registers for keyboard layout callbacks and returns the callback token for use with <see cref="StopCallback"/>.</summary>
    /// <param name="device">The keyboard device.</param>
    /// <param name="callbackToken">Receives the token to pass to <see cref="StopCallback"/> or <see cref="UnregisterCallback(ulong)"/>.</param>
    public bool RegisterKeyboardLayoutCallback(IInputDevice? device, out ulong callbackToken)
    {
        callbackToken = 0;
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (device == null) return false;
        var gi = GetOrCreateGameInput();
        if (gi == null) return false;
        IntPtr ptr = device.GetDevicePointer();
        if (ptr == IntPtr.Zero) return false;
        bool registered = GameInputInterop.RegisterKeyboardLayoutCallback(gi, ptr, GetContext(ref _keyboardLayoutContext, _keyboardLayoutEvents), out ulong token);
        GC.KeepAlive(device);
        if (!registered)
        {
            _logger.LogDebug("RegisterKeyboardLayoutCallback failed for device {DeviceId}.", device.DeviceId);
            return false;
        }
        callbackToken = token;
        _callbackTokens.Add(token);
        return true;
    }

    /// <summary>Stops a callback without waiting for in-flight callbacks. Use <see cref="UnregisterCallback"/> to wait for completion. Pass a token from Register* overloads.</summary>
    public void StopCallback(ulong callbackToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var gi = GetOrCreateGameInput();
        if (gi != null) GameInputInterop.StopCallback(gi, callbackToken);
    }

    /// <summary>Unregisters a callback and waits for any in-flight callbacks to complete. Pass a token from Register* overloads. Do not call from inside that same callback handler.</summary>
    /// <exception cref="InvalidOperationException">Thrown if called from inside a DeviceCallback or ReadingCallback handler (re-entrancy guard).</exception>
    public bool UnregisterCallback(ulong callbackToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_inCallback)
            throw new InvalidOperationException("Do not call UnregisterCallback from inside a DeviceCallback or ReadingCallback handler. Unregister from your main loop after the callback returns. See docs/SECURITY.md.");
        var gi = GetOrCreateGameInput();
        if (gi == null) return false;
        _callbackTokens.Remove(callbackToken);
        return GameInputInterop.UnregisterCallback(gi, callbackToken);
    }

    /// <summary>Gets the device pointer from a reading. Caller must release the returned pointer when done (e.g. wrap in a device and dispose, or release the native reference).</summary>
    public IntPtr GetDeviceFromReading(GameInputReadingHandle reading)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (reading == null) return IntPtr.Zero;
        return GameInputInterop.GetDeviceFromReading(reading.UnsafePointer);
    }

    /// <summary>Gets the number of controller axes in the reading.</summary>
    public uint GetControllerAxisCount(GameInputReadingHandle reading)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return reading == null ? 0 : GameInputInterop.GetControllerAxisCount(reading.UnsafePointer);
    }

    /// <summary>Gets controller axis state (floats). Returns number of values written.</summary>
    public uint GetControllerAxisState(GameInputReadingHandle reading, float[] buffer)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return reading == null || buffer == null ? 0 : GameInputInterop.GetControllerAxisState(reading.UnsafePointer, buffer);
    }

    /// <summary>Gets the number of controller buttons in the reading.</summary>
    public uint GetControllerButtonCount(GameInputReadingHandle reading)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return reading == null ? 0 : GameInputInterop.GetControllerButtonCount(reading.UnsafePointer);
    }

    /// <summary>Gets controller button state (1 = pressed, 0 = released). Returns number of values written.</summary>
    public uint GetControllerButtonState(GameInputReadingHandle reading, uint[] buffer)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return reading == null || buffer == null ? 0 : GameInputInterop.GetControllerButtonState(reading.UnsafePointer, buffer);
    }

    /// <summary>Gets the number of controller switches in the reading.</summary>
    public uint GetControllerSwitchCount(GameInputReadingHandle reading)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return reading == null ? 0 : GameInputInterop.GetControllerSwitchCount(reading.UnsafePointer);
    }

    /// <summary>Gets controller switch state (positions as int). Returns number of values written.</summary>
    public uint GetControllerSwitchState(GameInputReadingHandle reading, int[] buffer)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return reading == null || buffer == null ? 0 : GameInputInterop.GetControllerSwitchState(reading.UnsafePointer, buffer);
    }

    /// <summary>Gets the raw report for the reading. The caller owns the returned pointer: wrap it in a <see cref="RawDeviceReport"/> and dispose that when done.</summary>
    public bool GetRawReportFromReading(GameInputReadingHandle reading, out IntPtr reportPtr)
    {
        reportPtr = IntPtr.Zero;
        ObjectDisposedException.ThrowIf(_disposed, this);
        return reading != null && GameInputInterop.GetRawReportFromReading(reading.UnsafePointer, out reportPtr);
    }

    /// <summary>Gets gamepad state from a reading (e.g. from <see cref="ReadingCallback"/>). Returns null if the reading is not gamepad or fails.</summary>
    public GamepadState? GetGamepadStateFromReading(GameInputReadingHandle? reading) => ReadState(reading, ToGamepadState);

    private static GamepadState? ToGamepadState(IntPtr reading) =>
        GameInputInterop.GetGamepadStateFromReading(reading, out var native)
            ? new GamepadState
            {
                Buttons = native.Buttons,
                LeftTrigger = native.LeftTrigger,
                RightTrigger = native.RightTrigger,
                LeftThumbstickX = native.LeftThumbstickX,
                LeftThumbstickY = native.LeftThumbstickY,
                RightThumbstickX = native.RightThumbstickX,
                RightThumbstickY = native.RightThumbstickY
            }
            : null;

    /// <summary>Gets mouse state from a reading (e.g. from <see cref="ReadingCallback"/>). Returns null if the reading is not mouse or fails.</summary>
    public MouseState? GetMouseStateFromReading(GameInputReadingHandle? reading) => ReadState(reading, ToMouseState);

    private static MouseState? ToMouseState(IntPtr reading) =>
        GameInputInterop.GetMouseStateFromReading(reading, out var native)
            ? new MouseState
            {
                Buttons = native.Buttons,
                Positions = native.Positions,
                PositionX = native.PositionX,
                PositionY = native.PositionY,
                AbsolutePositionX = native.AbsolutePositionX,
                AbsolutePositionY = native.AbsolutePositionY,
                WheelX = native.WheelX,
                WheelY = native.WheelY
            }
            : null;

    /// <summary>Gets keyboard state from a reading (e.g. from <see cref="ReadingCallback"/>). Returns empty array if not keyboard or fails.</summary>
    /// <param name="reading">The reading handle (e.g. from <see cref="ReadingCallbackEventArgs.Reading"/>).</param>
    /// <param name="maxKeys">Maximum number of keys to return (default 256). Capped at 1024. See docs/SECURITY.md.</param>
    public KeyState[] GetKeyboardStateFromReading(GameInputReadingHandle? reading, int maxKeys = 256)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (reading == null || maxKeys <= 0) return Array.Empty<KeyState>();
        maxKeys = Math.Min(maxKeys, 1024);  // Security: cap to reduce DoS (docs/SECURITY.md)
        uint keyCount = GameInputInterop.GetKeyCountFromReading(reading.UnsafePointer);
        if (keyCount == 0) return Array.Empty<KeyState>();
        int toRead = (int)Math.Min(keyCount, (uint)maxKeys);
        var nativeKeys = new GameInputKeyState[toRead];
        uint written = GameInputInterop.GetKeyStateFromReading(reading.UnsafePointer, nativeKeys);
        var result = new KeyState[written];
        for (int i = 0; i < written; i++)
        {
            result[i] = new KeyState
            {
                ScanCode = nativeKeys[i].ScanCode,
                CodePoint = nativeKeys[i].CodePoint,
                VirtualKey = nativeKeys[i].VirtualKey,
                IsDeadKey = nativeKeys[i].IsDeadKey != 0
            };
        }
        return result;
    }

    /// <summary>Gets sensors (motion) state from a reading. Returns null if the reading does not contain sensors data or fails.</summary>
    public SensorsState? GetSensorsStateFromReading(GameInputReadingHandle? reading) => ReadState(reading, ToSensorsState);

    private static SensorsState? ToSensorsState(IntPtr reading) =>
        GameInputInterop.GetSensorsStateFromReading(reading, out var native)
            ? new SensorsState
            {
                AccelerationInGX = native.AccelerationInGX, AccelerationInGY = native.AccelerationInGY, AccelerationInGZ = native.AccelerationInGZ,
                AngularVelocityInRadPerSecX = native.AngularVelocityInRadPerSecX, AngularVelocityInRadPerSecY = native.AngularVelocityInRadPerSecY, AngularVelocityInRadPerSecZ = native.AngularVelocityInRadPerSecZ,
                HeadingInDegreesFromMagneticNorth = native.HeadingInDegreesFromMagneticNorth, HeadingAccuracy = native.HeadingAccuracy,
                OrientationW = native.OrientationW, OrientationX = native.OrientationX, OrientationY = native.OrientationY, OrientationZ = native.OrientationZ
            }
            : null;

    /// <summary>Gets arcade stick state from a reading. Returns null if the reading does not contain arcade stick data or fails.</summary>
    public ArcadeStickState? GetArcadeStickStateFromReading(GameInputReadingHandle? reading) => ReadState(reading, ToArcadeStickState);

    private static ArcadeStickState? ToArcadeStickState(IntPtr reading) =>
        GameInputInterop.GetArcadeStickStateFromReading(reading, out var native)
            ? new ArcadeStickState
            {
                Buttons = native.Buttons
            }
            : null;

    /// <summary>Gets flight stick state from a reading. Returns null if the reading does not contain flight stick data or fails.</summary>
    public FlightStickState? GetFlightStickStateFromReading(GameInputReadingHandle? reading) => ReadState(reading, ToFlightStickState);

    private static FlightStickState? ToFlightStickState(IntPtr reading) =>
        GameInputInterop.GetFlightStickStateFromReading(reading, out var native)
            ? new FlightStickState
            {
                Buttons = native.Buttons, HatSwitch = native.HatSwitch,
                Roll = native.Roll, Pitch = native.Pitch, Yaw = native.Yaw, Throttle = native.Throttle
            }
            : null;

    /// <summary>Gets racing wheel state from a reading. Returns null if the reading does not contain racing wheel data or fails.</summary>
    public RacingWheelState? GetRacingWheelStateFromReading(GameInputReadingHandle? reading) => ReadState(reading, ToRacingWheelState);

    private static RacingWheelState? ToRacingWheelState(IntPtr reading) =>
        GameInputInterop.GetRacingWheelStateFromReading(reading, out var native)
            ? new RacingWheelState
            {
                Buttons = native.Buttons, PatternShifterGear = native.PatternShifterGear,
                Wheel = native.Wheel, Throttle = native.Throttle, Brake = native.Brake, Clutch = native.Clutch, Handbrake = native.Handbrake
            }
            : null;

    /// <summary>Gets the timestamp of a reading in microseconds (for input latency or replay). Use with <see cref="GetGamepadStateFromReading"/> etc. to pair state with time.</summary>
    /// <param name="reading">The reading handle (e.g. from <see cref="ReadingCallbackEventArgs.Reading"/>).</param>
    /// <returns>Timestamp in microseconds, or 0 if reading is null or the call fails.</returns>
    public ulong GetReadingTimestamp(GameInputReadingHandle? reading)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return reading == null ? 0 : GameInputInterop.GetReadingTimestamp(reading.UnsafePointer);
    }

    /// <summary>Gets the <see cref="GameInputKinds"/> flags of the data that a reading contains. Returns 0 if reading is null.</summary>
    public uint GetReadingInputKind(GameInputReadingHandle? reading)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return reading == null ? 0 : GameInputInterop.GetReadingInputKind(reading.UnsafePointer);
    }

    /// <summary>Raised when a system button (e.g. Xbox guide) is pressed (if registered).</summary>
    public event EventHandler<SystemButtonEventArgs>? SystemButtonPressed;

    /// <summary>Raised when the keyboard layout changes (if registered).</summary>
    public event EventHandler<KeyboardLayoutEventArgs>? KeyboardLayoutChanged;

    private IGameInput? GetOrCreateGameInput()
    {
        if (_gameInput != null)
            return _gameInput;
        // A failed attempt probes several DLLs; do not repeat that on every frame of a game loop.
        if (_lastInitAttempt != 0 && Stopwatch.GetElapsedTime(_lastInitAttempt) < TimeSpan.FromSeconds(1))
            return null;
        _gameInput = _createGameInput();
        _lastInitAttempt = Stopwatch.GetTimestamp();
        return _gameInput;
    }

    private DeviceTracker? GetOrStartDeviceTracker()
    {
        if (_deviceTracker != null)
            return _deviceTracker;
        var gi = GetOrCreateGameInput();
        if (gi == null)
            return null;
        _deviceTracker = DeviceTracker.TryStart(gi);
        if (_deviceTracker == null)
        {
            _logger.LogWarning("GameInput refused to register a device callback; no devices can be listed.");
            return null;
        }

        // The initial enumeration can return before discovery has found anything, so give it a little longer in that case.
        long start = Stopwatch.GetTimestamp();
        while (_deviceTracker.Count == 0 && Stopwatch.GetElapsedTime(start) < _firstDeviceTimeout)
        {
            RunNativeDispatcher(quotaMicroseconds: 1000);
            Thread.Sleep(10);
        }
        return _deviceTracker;
    }

    /// <summary>Disposes the manager and releases native resources. GameInput shuts down with the last manager: devices from <see cref="GetDevices"/> then report as disconnected and can only be disposed. Do not call from inside a <see cref="DeviceCallback"/> or <see cref="ReadingCallback"/> handler.</summary>
    /// <exception cref="InvalidOperationException">Thrown if called from inside a callback handler (re-entrancy guard).</exception>
    public void Dispose()
    {
        if (_disposed) return;
        if (_inCallback)
            throw new InvalidOperationException("Do not call Dispose from inside a DeviceCallback or ReadingCallback handler. See docs/SECURITY.md.");
        _disposed = true;
        if (_gameInput != null)
        {
            foreach (ulong token in _callbackTokens)
                GameInputInterop.UnregisterCallback(_gameInput, token);
            _callbackTokens.Clear();
        }
        foreach (IntPtr context in new[] { _deviceEventsContext, _readingsContext, _systemButtonContext, _keyboardLayoutContext })
            GameInputInterop.RemoveCallbackContext(context);
        _readings.Dispose();
        _deviceTracker?.Dispose();
        _deviceTracker = null;
        _gameInput?.Dispose();
        _gameInput = null;
        GC.SuppressFinalize(this);
    }
}
