// GameInputSharp.Abstractions — high-level public APIs.
// This is a third-party C# wrapper library. It requires the official Microsoft.GameInput NuGet package.
// Not affiliated with, endorsed by, or supported by Microsoft Corporation. Intended for Windows PC development.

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
/// Dispose the manager when done to release native references. The garbage collector does not do that for you.
/// <para><strong>Thread safety:</strong> This manager is not thread-safe. Use it from a single thread (e.g. game loop) or synchronize access externally. Call <see cref="DispatchCallbacks"/> only from one thread.</para>
/// <para><strong>Disposal:</strong> On <see cref="Dispose"/>, the manager unregisters all callbacks and releases its native references. Do not call <see cref="Dispose"/> or <see cref="UnregisterCallback(ulong)"/> from inside a <see cref="DeviceCallback"/> or <see cref="ReadingCallback"/> handler. Callers own device wrappers returned from <see cref="GetDevices"/> and must dispose them when done. See docs/SECURITY.md.</para>
/// </remarks>
public sealed class GameInputManager : IDisposable
{
    private readonly ILogger _logger;
    private readonly Func<IGameInput?> _createGameInput;
    private readonly TimeSpan _discoveryTime;  // how long GameInput gets to find the devices; it needs about one second
    private readonly bool _loadOnlyFromSystem32;
    private bool _disposed;
    private IGameInput? _gameInput;
    private long _lastInitAttempt;

    // Filled by native callbacks and drained by DispatchCallbacks. Created when first needed.
    private DeviceTracker? _deviceTracker;
    private ReadingQueue? _readings;
    private EventQueue<SystemButtonEventArgs>? _systemButtonEvents;
    private EventQueue<KeyboardLayoutEventArgs>? _keyboardLayoutEvents;
    private readonly HashSet<ulong> _callbackTokens = new();
    private long _trackerStarted;
    private bool _initialEnumerationDone;
    private bool _inCallback;

    /// <summary>Raised when a device connects or disconnects. <see cref="GetDevices"/> already reflects the change. Call <see cref="DispatchCallbacks"/> to pump.</summary>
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
        _loadOnlyFromSystem32 = loadOnlyFromSystem32;
        _createGameInput = () => GameInputInterop.TryCreateGameInput(loadOnlyFromSystem32);
        _discoveryTime = TimeSpan.FromSeconds(2);
    }

    /// <summary>For tests: uses a given IGameInput implementation instead of loading the runtime.</summary>
    internal GameInputManager(ILogger? logger, Func<IGameInput?> createGameInput, TimeSpan discoveryTime)
    {
        _logger = logger ?? NullLogger.Instance;
        _createGameInput = createGameInput;
        _discoveryTime = discoveryTime;
    }

    /// <summary>
    /// Gets the currently connected input devices (gamepads and other controllers, keyboards, mice).
    /// </summary>
    /// <remarks>
    /// The first call waits for GameInput's device discovery, which takes about one second. Later calls return immediately and
    /// include devices that were connected in the meantime. One physical device can appear as several devices (for example a
    /// gaming mouse that also exposes a keyboard). Devices that offer nothing but raw reports are not included. While a
    /// <see cref="DispatcherWaitHandle"/> exists, new devices appear only when you call <see cref="DispatchCallbacks"/>.
    /// </remarks>
    /// <returns>Collection of connected devices; the caller must dispose each one. Empty if the GameInput runtime is unavailable.</returns>
    /// <exception cref="ObjectDisposedException">Thrown if the manager has been disposed.</exception>
    public IReadOnlyList<IInputDevice> GetDevices()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var tracker = GetDeviceTracker(waitForDevices: true);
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

    /// <summary>Diagnostic: where the runtime is normally installed (System32 or the folder of Microsoft's installer), whether the DLLs exist there, and process bitness. Does not cover a DLL next to the application. Call when the DLL fails to load.</summary>
    public (string GameInputDllPath, string GameInputRedistPath, bool GameInputDllExists, bool GameInputRedistExists, bool Is64BitProcess) GetLoadPaths()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return GameInputInterop.GetLoadPaths();
    }

    /// <summary>When the DLL file exists but load failed: returns the Win32 error and a short message (e.g. 126 = missing dependency).</summary>
    public (int Win32Error, string Message) GetLastLoadError()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return GameInputInterop.GetLastLoadError(_loadOnlyFromSystem32);
    }

    /// <summary>After init fails: returns the first Win32 error or exception from loading the runtime DLLs, which are tried from newest to oldest, or (0, null) if no DLL failed to load. Call this first, because other load diagnostics overwrite the value.</summary>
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
        return GameInputInterop.GetLoadDiagnostics(_loadOnlyFromSystem32);
    }

    /// <summary>Diagnostic: reports whether GameInput init succeeded and how many raw devices the API returned. Use when GetDevices() is empty to see if the DLL/init works but no devices are exposed (e.g. some controllers only appear under XInput).</summary>
    /// <returns>InitSucceeded true if the native runtime loaded and initialized; RawDeviceCount is the number of devices enumerated (before wrapping).</returns>
    public (bool InitSucceeded, int RawDeviceCount) GetDiagnostics()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var tracker = GetDeviceTracker(waitForDevices: true);
        return (_gameInput != null, tracker?.CountDevices() ?? 0);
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

    /// <summary>Creates a wait handle for the GameInput dispatcher. Wait on it between calls to <see cref="DispatchCallbacks"/> instead of polling; see <see cref="DispatcherWaitHandle"/> for the loop. While the returned object exists, GameInput delivers the callbacks of all managers in the process only from <see cref="DispatchCallbacks"/> (of any manager), so keep calling it, and dispose the object when done.</summary>
    /// <returns>A disposable wrapper holding the dispatcher and wait handle, or null if creation failed.</returns>
    public DispatcherWaitHandle? CreateDispatcherWaitHandle()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var gi = GetOrCreateGameInput();
        if (gi == null) return null;
        if (!GameInputInterop.CreateDispatcherWaitHandle(gi, out IntPtr dispatcherPtr, out IntPtr waitHandlePtr))
            return null;
        return new DispatcherWaitHandle(this, dispatcherPtr, waitHandlePtr);
    }

    // Short enough that one slice cannot overflow the reading queue (GameInput was measured to deliver fewer than 1000 readings per millisecond).
    private const ulong DispatchSliceMicroseconds = 250;

    /// <summary>Dispatches pending device and reading callbacks (call from game loop). Raises <see cref="DeviceCallback"/>, <see cref="ReadingCallback"/>, <see cref="SystemButtonPressed"/> and <see cref="KeyboardLayoutChanged"/>. After the first subscription to <see cref="DeviceCallback"/>, it is also raised for each device that is already connected. An exception thrown by a <see cref="ReadingCallback"/> handler is logged; exceptions from other handlers reach the caller. Call from a single thread only; the manager is not thread-safe.</summary>
    /// <param name="quotaMicroseconds">Time after which to stop taking callbacks from the native dispatcher (e.g. 1000). Only used while a <see cref="DispatcherWaitHandle"/> exists; otherwise GameInput delivers callbacks on its own thread and this method only raises the events.</param>
    /// <returns>True if the quota ran out and more callbacks are waiting. Always false while no <see cref="DispatcherWaitHandle"/> exists.</returns>
    public bool DispatchCallbacks(ulong quotaMicroseconds = 1000)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (GetOrCreateGameInput() == null) return false;
        if (DeviceCallback != null)
            GetDeviceTracker(waitForDevices: false)?.EnableEvents();

        long start = Stopwatch.GetTimestamp();
        while (true)
        {
            bool more = DispatcherWaitHandle.Dispatch(this, Math.Min(quotaMicroseconds, DispatchSliceMicroseconds));
            RaiseQueuedEvents();
            if (!more || Stopwatch.GetElapsedTime(start).TotalMicroseconds >= quotaMicroseconds)
                return more;
        }
    }

    /// <summary>True if <see cref="DispatchCallbacks"/> has events to raise. May be called on any thread.</summary>
    internal bool HasQueuedEvents =>
        _deviceTracker is { EventCount: > 0 } || _readings is { Count: > 0 } || _systemButtonEvents is { Count: > 0 } || _keyboardLayoutEvents is { Count: > 0 };

    /// <summary>Raises the events that are queued now. Not the ones that arrive meanwhile: with a slow handler that would never end.</summary>
    private void RaiseQueuedEvents()
    {
        for (int i = _deviceTracker?.EventCount ?? 0; i > 0 && _deviceTracker!.TryDequeueEvent(out var args); i--)
            Raise(DeviceCallback, args);

        for (int i = _readings?.Count ?? 0; i > 0 && _readings!.TryDequeue(out var item, out bool hasOverrun); i--)
        {
            var handle = new GameInputReadingHandle(item.Reading, GameInputInterop.ReleaseReading);
            if (ReadingCallback == null || !_callbackTokens.Contains(item.Token))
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

        for (int i = _systemButtonEvents?.Count ?? 0; i > 0 && _systemButtonEvents!.TryDequeue(out var item); i--)
        {
            // The native callback also reports releases.
            if (_callbackTokens.Contains(item.Token) && (item.Args.CurrentButtons & ~item.Args.PreviousButtons) != 0)
                Raise(SystemButtonPressed, item.Args);
        }

        for (int i = _keyboardLayoutEvents?.Count ?? 0; i > 0 && _keyboardLayoutEvents!.TryDequeue(out var item); i--)
        {
            if (_callbackTokens.Contains(item.Token))
                Raise(KeyboardLayoutChanged, item.Args);
        }
    }

    private void Raise<T>(EventHandler<T>? handler, T args)
    {
        bool outer = _inCallback;  // a handler may call DispatchCallbacks
        _inCallback = true;
        try { handler?.Invoke(this, args); }
        finally { _inCallback = outer; }
    }

    private delegate int NativeRegistration(IGameInput gameInput, IntPtr devicePtr, out ulong token);

    /// <summary>Registers a native callback for a device and remembers its token.</summary>
    private bool Register(string kind, IInputDevice? device, NativeRegistration register, out ulong callbackToken)
    {
        callbackToken = 0;
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (device == null || GetOrCreateGameInput() is not { } gi) return false;
        IntPtr devicePtr = device.GetDevicePointer();
        if (devicePtr == IntPtr.Zero) return false;
        int hr = register(gi, devicePtr, out ulong token);
        GC.KeepAlive(device);
        if (hr != 0)
        {
            _logger.LogDebug("Registering a {Kind} callback failed for device {DeviceId}: 0x{HResult:X8}.", kind, device.DeviceId, hr);
            return false;
        }
        _callbackTokens.Add(token);
        callbackToken = token;
        return true;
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
        var sink = _readings ??= new ReadingQueue();
        return Register("reading", device, (IGameInput gi, IntPtr ptr, out ulong token) => GameInputInterop.RegisterReadingCallback(gi, ptr, inputKind, sink, out token), out callbackToken);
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
        if (buttonFilter == 0)
            buttonFilter = GameInputSystemButtons.Guide | GameInputSystemButtons.Share;
        var sink = _systemButtonEvents ??= new EventQueue<SystemButtonEventArgs>();
        return Register("system button", device, (IGameInput gi, IntPtr ptr, out ulong token) => GameInputInterop.RegisterSystemButtonCallback(gi, ptr, buttonFilter, sink, out token), out callbackToken);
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
        var sink = _keyboardLayoutEvents ??= new EventQueue<KeyboardLayoutEventArgs>();
        return Register("keyboard layout", device, (IGameInput gi, IntPtr ptr, out ulong token) => GameInputInterop.RegisterKeyboardLayoutCallback(gi, ptr, sink, out token), out callbackToken);
    }

    /// <summary>Stops a callback without waiting for in-flight callbacks. Its events that are already queued are still raised. Use <see cref="UnregisterCallback"/> to wait for completion. Pass a token from Register* overloads.</summary>
    public void StopCallback(ulong callbackToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var gi = GetOrCreateGameInput();
        if (gi != null) GameInputInterop.StopCallback(gi, callbackToken);
    }

    /// <summary>Unregisters a callback and waits for any in-flight callbacks to complete. Its events that are still queued are discarded. Pass a token from Register* overloads. Do not call from inside that same callback handler.</summary>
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

    /// <summary>Gets the device tracker and starts it if necessary. Returns null if GameInput is unavailable.</summary>
    /// <param name="waitForDevices">True to make sure that the devices that are connected now are listed.</param>
    private DeviceTracker? GetDeviceTracker(bool waitForDevices)
    {
        // Blocking enumeration takes a second even if the devices are known already. Do not freeze a game that has been
        // listening for a while and calls GetDevices for the first time because a controller was plugged in.
        if (waitForDevices && _deviceTracker != null && !_initialEnumerationDone && Stopwatch.GetElapsedTime(_trackerStarted) >= _discoveryTime)
        {
            bool callbacksPending = DispatcherWaitHandle.Dispatch(this, DispatchSliceMicroseconds);
            _initialEnumerationDone = !callbacksPending && _deviceTracker.CountDevices() != 0;
        }
        if (_deviceTracker != null && (_initialEnumerationDone || !waitForDevices))
            return _deviceTracker;
        var gi = GetOrCreateGameInput();
        if (gi == null)
            return null;

        var tracker = _deviceTracker ?? new DeviceTracker(gi);
        int hr = tracker.Register(waitForDevices ? GameInputNative.GameInputBlockingEnumeration : GameInputNative.GameInputAsyncEnumeration);
        if (hr != 0)
        {
            _logger.Log(waitForDevices ? LogLevel.Warning : LogLevel.Debug, "GameInput refused to register a device callback: 0x{HResult:X8}.", hr);
            if (_deviceTracker == null)
                tracker.Dispose();
            return _deviceTracker;
        }
        if (_deviceTracker == null)
            _trackerStarted = Stopwatch.GetTimestamp();
        _deviceTracker = tracker;
        if (waitForDevices)
        {
            WaitForFirstDevices(tracker);
            _initialEnumerationDone = true;
        }
        return tracker;
    }

    /// <summary>
    /// The blocking enumeration can return before discovery has found anything. In that case, wait until devices arrive and no
    /// more follow. GameInput was measured to report a keyboard 300 ms after the other devices.
    /// </summary>
    private void WaitForFirstDevices(DeviceTracker tracker)
    {
        int count = tracker.CountDevices();
        if (count != 0)
            return;
        long start = Stopwatch.GetTimestamp(), lastArrival = start;
        while (Stopwatch.GetElapsedTime(start) < _discoveryTime && (count == 0 || Stopwatch.GetElapsedTime(lastArrival) < TimeSpan.FromMilliseconds(500)))
        {
            DispatcherWaitHandle.Dispatch(this, DispatchSliceMicroseconds);
            Thread.Sleep(10);
            int now = tracker.CountDevices();
            if (now != count)
                lastArrival = Stopwatch.GetTimestamp();
            count = now;
        }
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
        _readings?.Dispose();
        _systemButtonEvents?.Dispose();
        _keyboardLayoutEvents?.Dispose();
        _deviceTracker?.Dispose();
        _deviceTracker = null;
        DispatcherWaitHandle.DisposeAll(this);
        _gameInput?.Dispose();
        _gameInput = null;
        GC.SuppressFinalize(this);
    }
}
