# GameInputSharp.Core — game and desktop usage

This guide is for **game developers and PC application developers** using GameInputSharp.Core for input devices (gamepads, keyboards, mice) and haptics on Windows. It covers device enumeration, polling, rumble, advanced haptics, and device connect/disconnect callbacks.

---

## Installation and requirements

1. **Add the NuGet packages** to your project:

   ```xml
   <ItemGroup>
     <PackageReference Include="GameInputSharp.Core" Version="2.0.0" />
     <PackageReference Include="Microsoft.GameInput" Version="3.4.218" />
   </ItemGroup>
   ```

2. **Target .NET 8 or later** and **Windows** (e.g. `net10.0-windows`). Version 2.0 is the last one that supports .NET 8 and .NET 9; later versions need .NET 10 or newer. The library also loads on other systems, but returns no devices there.

3. **GameInput runtime 3.0 or later** must be on the machine. Install the redistributable with your application (`GameInputRedist.msi` from the Microsoft.GameInput package, or `winget install Microsoft.GameInput`); the GameInput.dll that ships with Windows can be too old. If no usable runtime is found, `GetDevices()` returns an empty list and does not throw. See [DISTRIBUTION.md](DISTRIBUTION.md).

---

## Manager and device enumeration

Create a `GameInputManager` and enumerate devices. Prefer `using` so the manager is disposed and native resources are released.

```csharp
using GameInputSharp.Abstractions;
using GameInputSharp.Devices;

using var manager = new GameInputManager();
IReadOnlyList<IInputDevice> devices = manager.GetDevices();

foreach (var device in devices)
{
    Console.WriteLine($"{device.DisplayName} — {device.DeviceId}");
    Console.WriteLine($"  Connected: {device.IsConnected}");

    if (device is GamepadDevice gamepad)
        Console.WriteLine("  Type: Gamepad");
    else if (device is KeyboardDevice keyboard)
        Console.WriteLine("  Type: Keyboard");
    else if (device is MouseDevice mouse)
        Console.WriteLine("  Type: Mouse");
}
```

**The first call takes about one second.** GameInput needs that long to discover the devices, and the wrapper waits for it. A device can still appear later, for example a wireless controller that is waking up, so subscribe to `DeviceCallback` as well. Make the first call while loading, or on a background thread in a desktop application. Later calls return immediately and include devices that were connected in the meantime.

**You own the devices:** each call returns new wrapper instances that hold a native reference, so dispose them when done. Do not call `GetDevices()` every frame. Call it once, keep the devices you need, and call it again when `DeviceCallback` reports a change (see [Device connect/disconnect callbacks](#device-connectdisconnect-callbacks)). Use `DeviceId` to match devices between calls.

One physical device can appear as several devices: many gaming mice also contain a keyboard, for example.

| Class | Devices |
|-------|---------|
| `GamepadDevice` | Gamepads, arcade sticks, flight sticks, racing wheels, other controllers, and motion sensors. Check `GetDeviceInfo().SupportedInput` against `GameInputKinds` to tell them apart. |
| `KeyboardDevice` | Keyboards |
| `MouseDevice` | Mice |

All three derive from `InputDevice`, which holds the members they share.

---

## Polling gamepad state

Poll the current gamepad state each frame. Use a `GamepadDevice` from `GetDevices()`.

```csharp
using GameInputSharp.Abstractions;
using GameInputSharp.Devices;

using var manager = new GameInputManager();
var gamepad = manager.GetDevices().OfType<GamepadDevice>().FirstOrDefault();
if (gamepad == null)
    return;

// In your game loop:
GamepadState? state = manager.GetCurrentGamepadState(gamepad);
if (state == null)
    return; // no reading for this frame

// Triggers [0,1] and thumbsticks [-1,1]
float leftTrigger  = state.Value.LeftTrigger;
float rightTrigger = state.Value.RightTrigger;
float leftX        = state.Value.LeftThumbstickX;
float leftY        = state.Value.LeftThumbstickY;
float rightX       = state.Value.RightThumbstickX;
float rightY       = state.Value.RightThumbstickY;

// Buttons: bitmask — use GameInputGamepadButtons (see MAPPING_REFERENCE.md)
bool aPressed = (state.Value.Buttons & (uint)GameInputGamepadButtons.A) != 0;
bool bPressed = (state.Value.Buttons & (uint)GameInputGamepadButtons.B) != 0;
```

Use the `GameInputGamepadButtons` enum (e.g. `GameInputGamepadButtons.A`, `GameInputGamepadButtons.DPadUp`) for the button bitmask; see [MAPPING_REFERENCE.md](MAPPING_REFERENCE.md) for the full list of axes and buttons for all device types.

---

## Polling mouse state

Use a `MouseDevice` from `GetDevices()` and poll each frame.

```csharp
var mouse = manager.GetDevices().OfType<MouseDevice>().FirstOrDefault();
if (mouse == null)
    return;

MouseState? state = manager.GetCurrentMouseState(mouse);
if (state == null)
    return;

bool left = (state.Value.Buttons & (uint)GameInputMouseButtons.Left) != 0;

// Movement and wheel values add up over time: subtract the previous frame's values to get this frame's movement.
long moveX = state.Value.PositionX - previous.PositionX;
long moveY = state.Value.PositionY - previous.PositionY;
long wheel = state.Value.WheelY - previous.WheelY;
previous = state.Value;

// Absolute position, if this device reports one
if ((state.Value.Positions & (uint)GameInputMousePositions.Absolute) != 0)
{
    long absX = state.Value.AbsolutePositionX;
    long absY = state.Value.AbsolutePositionY;
}
```

`previous` is a `MouseState` field that you keep between frames; initialize it with the first reading.

---

## Polling keyboard state

Use a `KeyboardDevice` and request a maximum number of keys per reading.

```csharp
var keyboard = manager.GetDevices().OfType<KeyboardDevice>().FirstOrDefault();
if (keyboard == null)
    return;

const int maxKeys = 32;
KeyState[] keys = manager.GetCurrentKeyboardState(keyboard, maxKeys);
if (keys.Length == 0)
    return;

foreach (KeyState key in keys)
{
    uint scanCode = key.ScanCode;
    uint codePoint = key.CodePoint;
    byte virtualKey = key.VirtualKey;
    bool isDeadKey = key.IsDeadKey;
    // Map VirtualKey to your key bindings
}
```

---

## Polling other controllers

A controller that is not a gamepad (`GetCurrentGamepadState` returns null) still reports numbered axes, buttons and switches. Read them with `GetCurrentReading`:

```csharp
using GameInputReadingHandle? reading = manager.GetCurrentReading(controller, GameInputKinds.Controller);
if (reading != null)
{
    var axes = new float[manager.GetControllerAxisCount(reading)];
    manager.GetControllerAxisState(reading, axes);

    var buttons = new uint[manager.GetControllerButtonCount(reading)];   // 1 = pressed
    manager.GetControllerButtonState(reading, buttons);

    var switches = new int[manager.GetControllerSwitchCount(reading)];   // GameInputSwitchPosition
    manager.GetControllerSwitchState(reading, switches);
}
```

For dedicated arcade sticks, flight sticks and racing wheels, use the typed methods under [Additional input kinds](#additional-input-kinds-and-apis-full-surface).

---

## Basic haptics (rumble)

Simple left/right rumble on a gamepad. Values are 0–1; 0 stops the motor.

```csharp
var gamepad = manager.GetDevices().OfType<GamepadDevice>().FirstOrDefault();
if (gamepad == null)
    return;

gamepad.Haptics.SetVibration(0.5f, 0.5f);   // left (low-freq), right (high-freq)
gamepad.Haptics.SetVibration(0f, 0f);       // stop

// Controllers with trigger motors: left, right, left trigger, right trigger
gamepad.Haptics.SetVibration(0.5f, 0.5f, 0.2f, 0.2f);
```

---

## Advanced haptics (waveforms, multiple motors)

Use `AdvancedHaptics` for per-motor effects and optional waveform data (duration + intensity). Each device supports up to 8 haptic locations (`HapticLocation`).

**This section needs a device with force feedback motors** (typically racing wheels and flight sticks): check `gamepad.GetDeviceInfo().ForceFeedbackMotorCount`. Xbox-style gamepads usually report none; use `Haptics.SetVibration` for them.

```csharp
using GameInputSharp.Haptics;

var gamepad = manager.GetDevices().OfType<GamepadDevice>().FirstOrDefault();
if (gamepad == null)
    return;

var advanced = gamepad.AdvancedHaptics ?? new AdvancedHaptics(gamepad);

// Optional 8-byte header: 4 bytes duration (ms, little-endian), 4 bytes intensity (float)
byte[]? waveformData = new byte[8];
uint durationMs = 150;
float intensity = 0.7f;
BitConverter.TryWriteBytes(waveformData.AsSpan(0, 4), durationMs);
BitConverter.TryWriteBytes(waveformData.AsSpan(4, 4), intensity);

HapticLocation[] locations = { HapticLocation.LeftLowFrequency, HapticLocation.RightHighFrequency };
advanced.PlayHapticWaveform(waveformData, locations);

// Defaults (100 ms, 0.5 intensity) when waveformData is null
advanced.PlayHapticWaveform(null, new[] { HapticLocation.LeftLowFrequency });
```

`HapticLocation` values 0–7 map to device motors; see the enum for `LeftLowFrequency`, `RightHighFrequency`, and `Location2`–`Location7`.

**Granular control (same as C++ IGameInputForceFeedbackEffect)** — To pause, resume, change gain, or query state of an effect, create a **controllable** effect and keep a reference:

```csharp
using GameInputSharp.Haptics;

// Create effect (not started yet)
using var effect = gamepad.CreateForceFeedbackEffect(
    motorIndex: 0,
    durationMicroseconds: 500_000,  // 0.5 s
    intensity: 0.8f);
if (effect == null)
    return;

effect.Start();           // run
effect.Pause();           // pause (can resume)
effect.Start();           // resume
effect.SetGain(0.5f);     // reduce intensity
if (effect.State == ForceFeedbackEffectState.Running)
    ; // still playing
effect.Stop();            // stop
// Dispose when done (releases native effect)
```

Use this when you need the same control as the C++ API (pause/resume, per-effect gain, state query). For one-shot “fire and forget” use `AdvancedHaptics.PlayHapticWaveform`.

### All force feedback effect kinds (full complexity)

The wrapper exposes **all 11 effect kinds** from the GameInput API: **Constant**, **Ramp**, **SineWave**, **SquareWave**, **TriangleWave**, **SawtoothUpWave**, **SawtoothDownWave**, **Spring**, **Friction**, **Damper**, **Inertia**. Create with the right params, then `Start()` / `Pause()` / `Stop()` / `SetGain()`; **dispose** when done.

- **Constant:** `CreateForceFeedbackEffect(motorIndex, durationMicroseconds, intensity)` or `(motorIndex, in ForceFeedbackConstantParams)`.
- **Ramp:** `(motorIndex, in ForceFeedbackRampParams)` — start/end magnitude.
- **Periodic (sine, square, triangle, sawtooth):** `(motorIndex, ForceFeedbackEffectKind.SineWave|...|SawtoothDownWave, in ForceFeedbackPeriodicParams)` — set `Frequency`, `Phase`, `Bias`.
- **Condition (spring, friction, damper, inertia):** `(motorIndex, ForceFeedbackEffectKind.Spring|Friction|Damper|Inertia, in ForceFeedbackConditionParams)` — set `PositiveCoefficient`, `NegativeCoefficient`, `DeadZone`, `Bias`. Common for racing wheels and flight sticks.

Envelope durations are in **microseconds**. See `ForceFeedbackParams.cs` and `ForceFeedbackEffectKind` for all struct fields.

---

## Device connect/disconnect callbacks

Subscribe to `DeviceCallback` and call `DispatchCallbacks` from your game loop. The devices that are already connected are reported first. When the event is raised, `GetDevices()` already reflects the change.

```csharp
using var manager = new GameInputManager();

manager.DeviceCallback += (sender, args) =>
{
    // args.DeviceId matches IInputDevice.DeviceId
    bool connected = (args.CurrentStatus & GameInputDeviceStatus.Connected) != 0;
    Console.WriteLine($"Device {args.DeviceId}: Connected={connected}");
    devicesChanged = true;  // call GetDevices() again from your game loop
};

// In your game loop (e.g. every frame):
manager.DispatchCallbacks(quotaMicroseconds: 1000);
```

`DeviceCallbackEventArgs` exposes `DeviceId` (matches `IInputDevice.DeviceId` for correlation), `Timestamp` (microseconds), and `CurrentStatus` / `PreviousStatus` (native status flags).

---

## Additional input kinds and APIs (full surface)

The wrapper exposes the rest of the GameInput API so C# developers can use all supported input kinds and device features.

**Timestamp and device lookup**

```csharp
ulong timestampUs = manager.GetCurrentTimestamp();

// Find a device by 32-byte app-local ID (e.g. from DeviceId hex-decoded, or from CreateAggregateDevice)
byte[] idBytes = new byte[32]; // fill from your source
IInputDevice? device = manager.FindDeviceFromId(idBytes);
if (device != null) { /* use; dispose when done */ }

// Find by platform string
IInputDevice? dev2 = manager.FindDeviceFromPlatformString(@"\\?\USB#VID_045E&PID_0B13#...");
```

**Focus policy**

```csharp
using GameInputSharp.Abstractions;
// By default the application gets input only while it is in the foreground.
manager.SetFocusPolicy(GameInputFocusPolicy.Background);
```

The policies are flags; see [API_REFERENCE.md](API_REFERENCE.md).

**Sensors (motion), arcade stick, flight stick, racing wheel**

Use a device that supports the input kind (often a gamepad or dedicated controller):

```csharp
SensorsState? sensors = manager.GetCurrentSensorsState(gamepad);
ArcadeStickState? arcade = manager.GetCurrentArcadeStickState(gamepad);
FlightStickState? flight = manager.GetCurrentFlightStickState(gamepad);
RacingWheelState? wheel = manager.GetCurrentRacingWheelState(gamepad);
```

**Device status and haptic info (gamepad)**

```csharp
uint status = gamepad.GetDeviceStatus();
bool connected = (status & GameInputDeviceStatus.Connected) != 0;  // see API_REFERENCE.md
HapticInfo haptic = gamepad.GetHapticInfo();  // LocationCount, LocationIds, AudioEndpointId
gamepad.SetForceFeedbackMotorGain(motorIndex: 0, gain: 0.8f);
bool on = gamepad.IsForceFeedbackMotorPoweredOn(0);
```

**Aggregate devices (native)**

```csharp
if (manager.CreateAggregateDevice(GameInputKinds.Gamepad, out byte[] aggregateId))
{
    IInputDevice? agg = manager.FindDeviceFromId(aggregateId);
    // ... use aggregate device ...
    manager.DisableAggregateDevice(aggregateId);
}
```

**Reading every change since the last frame**

Polling returns only the newest state. To see every change in between (a very short key press, for example), walk through the history with `GetNextReading`:

```csharp
// Once: the starting point
GameInputReadingHandle? last = manager.GetCurrentReading(mouse, GameInputKinds.Mouse);

// Each frame:
while (last != null && manager.GetNextReading(last, mouse, GameInputKinds.Mouse) is { } next)
{
    last.Dispose();
    last = next;
    MouseState? state = manager.GetMouseStateFromReading(next);
}
```

GameInput keeps only a short history. If `last` is no longer in it, `GetNextReading` continues with the newest reading. `GetPreviousReading` walks in the other direction. Dispose every reading.

---

## Reading, system button, and keyboard layout callbacks

**Reading callback** — get notified when new input readings arrive (per device, per input kind):

```csharp
manager.ReadingCallback += (sender, args) =>
{
    using (args.Reading)
    {
        // Typed state from the reading (no polling):
        GamepadState? state = manager.GetGamepadStateFromReading(args.Reading);
        if (state.HasValue)
            ; // use state.Value.Buttons, .LeftTrigger, etc.
        // Or: GetMouseStateFromReading, GetKeyboardStateFromReading, GetSensorsStateFromReading, etc.
        // args.HasOverrunOccurred: more than 1024 readings arrived since the last dispatch, and the oldest were dropped.
    }
};
manager.RegisterReadingCallback(gamepad, GameInputKinds.Gamepad);
// Call DispatchCallbacks() each frame to pump
```

**System button (e.g. Xbox guide)** and **keyboard layout change**:

```csharp
manager.SystemButtonPressed += (s, e) =>
{
    bool guide = (e.CurrentButtons & GameInputSystemButtons.Guide) != 0;  // raised on press, not on release
};
manager.RegisterSystemButtonCallback(gamepad, buttonFilter: 0); // 0 = Guide and Share

manager.KeyboardLayoutChanged += (s, e) => { /* e.CurrentLayout, e.PreviousLayout */ };
manager.RegisterKeyboardLayoutCallback(keyboard);
```

**Callback tokens and StopCallback / UnregisterCallback**

Register overloads can return a callback token so you can stop or unregister later:

```csharp
if (manager.RegisterReadingCallback(gamepad, GameInputKinds.Gamepad, out ulong readingToken))
{
    // Later: stop without waiting for in-flight callbacks; events that are already queued are still raised
    manager.StopCallback(readingToken);
    // Or wait for completion and discard queued events: manager.UnregisterCallback(readingToken);
}
manager.RegisterSystemButtonCallback(gamepad, 0, out ulong systemToken);
manager.RegisterKeyboardLayoutCallback(keyboard, out ulong layoutToken);
```

---

## Advanced: dispatcher wait handle, reading device/axis/button/switch/raw

**Dispatcher wait handle** — block a thread on the dispatcher instead of polling `DispatchCallbacks`:

```csharp
// On the thread that owns the manager:
using DispatcherWaitHandle? waitHandle = manager.CreateDispatcherWaitHandle();
while (waitHandle != null && running)
{
    while (manager.DispatchCallbacks()) { }  // true: the quota ran out, but more callbacks are waiting
    waitHandle.WaitHandle.WaitOne(100);      // or WaitHandle.WaitAny with your own stop event
}
```

Dispatch first and wait afterwards. The handle is signalled when new work arrives, not for work that is left over, and the first `DispatchCallbacks` is what registers for `DeviceCallback`.

While a wait handle exists, GameInput delivers callbacks only during `DispatchCallbacks`, so `GetDevices()` does not see new devices until you call it. This applies to every `GameInputManager` in the process; a call on any of them delivers the callbacks for all. The wait handle is disposed with its manager at the latest.

**Typed state and device/raw report from a reading**

In a reading callback you can get **typed state** directly from the reading (no polling): `GetGamepadStateFromReading(args.Reading)`, `GetMouseStateFromReading(args.Reading)`, `GetKeyboardStateFromReading(args.Reading, maxKeys)`, `GetSensorsStateFromReading`, `GetArcadeStickStateFromReading`, `GetFlightStickStateFromReading`, `GetRacingWheelStateFromReading`. Or get the device pointer or raw report:

```csharp
manager.ReadingCallback += (s, args) =>
{
    using (args.Reading)
    {
        GamepadState? state = manager.GetGamepadStateFromReading(args.Reading);
        // Or: IntPtr devicePtr = manager.GetDeviceFromReading(args.Reading);  // you own the reference: Marshal.Release
        // Or: if (manager.GetRawReportFromReading(args.Reading, out IntPtr reportPtr))
        //         using (var report = new RawDeviceReport(reportPtr)) { ... }  // releases it for you
    }
};
```

**Generic controller axis/button/switch state**

For readings that expose generic controller state (any device type):

```csharp
uint axisCount = manager.GetControllerAxisCount(args.Reading);
var axisValues = new float[axisCount];
uint written = manager.GetControllerAxisState(args.Reading, axisValues);

uint buttonCount = manager.GetControllerButtonCount(args.Reading);
var buttonValues = new uint[buttonCount];
manager.GetControllerButtonState(args.Reading, buttonValues);

uint switchCount = manager.GetControllerSwitchCount(args.Reading);
var switchPositions = new int[switchCount];
manager.GetControllerSwitchState(args.Reading, switchPositions);
```

---

## Low-level device APIs (extra axes/buttons, DirectInput, raw reports)

On any device (gamepad, keyboard, mouse) you get full access to:

**Extra axis/button indexes** (for controllers that expose more than the standard set):

```csharp
uint axisCount = gamepad.GetExtraAxisCount(GameInputKinds.Gamepad);
uint[] axisIndexes = gamepad.GetExtraAxisIndexes(GameInputKinds.Gamepad);
uint buttonCount = gamepad.GetExtraButtonCount(GameInputKinds.Gamepad);
uint[] buttonIndexes = gamepad.GetExtraButtonIndexes(GameInputKinds.Gamepad);
```

**DirectInput escape** (send custom commands to the device):

```csharp
var (success, bytesWritten) = gamepad.DirectInputEscape(command: 1, bufferIn: null, bufferOut: new byte[64]);
```

**Input mapper** (query how axes/buttons are mapped; dispose when done):

```csharp
using (InputMapper? mapper = gamepad.CreateInputMapper())
{
    if (mapper != null)
    {
        AxisMappingInfo? leftStickX = mapper.GetGamepadAxisMappingInfo((int)GameInputGamepadAxes.LeftThumbstickX);
        ButtonMappingInfo? buttonA = mapper.GetGamepadButtonMappingInfo((int)GameInputGamepadButtons.A);
    }
}
```

All axis/button constants: see [MAPPING_REFERENCE.md](MAPPING_REFERENCE.md) (gamepad, flight stick, racing wheel, arcade stick).

**Full device info** (vendor ID, product ID, firmware version, capabilities):

```csharp
DeviceInfo? info = gamepad.GetDeviceInfo();
if (info != null)
{
    ushort vid = info.VendorId, pid = info.ProductId;
    string name = info.DisplayName;
    uint motorCount = info.ForceFeedbackMotorCount;
}
```

**Raw device reports** (create and send HID-style reports; get/set report data):

```csharp
using var report = gamepad.CreateRawDeviceReport(reportId: 0, reportKind: 0);
if (report != null)
{
    if (report.GetReportInfo(out var info))
        ; // info.Kind, info.Id, info.Size
    uint size = report.GetRawDataSize();
    var buffer = new byte[size];
    uint read = report.GetRawData(buffer);
    report.SetRawData(buffer);  // write back if needed
    gamepad.SendRawDeviceOutput(report);  // report is not disposed by this call
}
// Optional: IntPtr overload and Marshal.Release for low-level use
```

---

## Optional: logging (diagnostics)

You can pass an `ILogger` into the manager for diagnostics (e.g. when devices fail to wrap or GameInput is unavailable).

```csharp
using Microsoft.Extensions.Logging;

ILogger logger = LoggerFactory.Create(b => b.AddConsole()).CreateLogger<GameInputManager>();
using var manager = new GameInputManager(logger);
```

---

## Disposal and lifecycle

- **GameInputManager:** Implements `IDisposable`. Use `using var manager = new GameInputManager();` or call `Dispose()` when done so native callbacks and the GameInput instance are released.
- **Devices:** GamepadDevice, KeyboardDevice, MouseDevice implement `IDisposable`. If you keep references beyond the manager’s scope, dispose them when no longer needed.

```csharp
using (var manager = new GameInputManager())
{
    var devices = manager.GetDevices();
    // ... use devices
    foreach (var device in devices) device.Dispose();
}
```

GameInput shuts down when the last manager in the process is disposed. After that, devices report `IsConnected == false` and return no data. Disposing them at that point is still safe.

### Thread safety and callback rules

- **Not thread-safe:** Use the manager from a **single thread** (e.g. game loop) or synchronize access externally. Call `DispatchCallbacks` only from that thread.
- **Do not call `Dispose()` from inside a callback:** Do not dispose the manager (or devices) from a handler of any `GameInputManager` event. Unregister or shut down on your main loop instead.
- **Do not call `UnregisterCallback` from inside that same callback:** The native API does not allow unregistering a callback from within its own handler. Stop or unregister from your main loop after the callback returns.
- **Device ownership:** You own device wrappers returned from `GetDevices()`. Dispose them when done, or scope use to the manager’s lifetime. Each call to `GetDevices()` returns **new** wrapper instances; use `DeviceId` to correlate or call `TryGetDeviceByDeviceId(deviceId)` to retrieve a device by ID.
- **Return values:** Check return values where provided (e.g. `SendRawDeviceOutput` returns `bool`). Use `GameInputManager(logger)` when debugging to see why initialization or a callback registration failed.

### Security and safety

- **Callback lifetime:** On `Dispose()`, the wrapper unregisters all callbacks and then releases GameInput. A callback that is still running at that moment is ignored. Do not call `Dispose` or `UnregisterCallback` from inside a callback handler.
- **DLL loading:** By default, the wrapper uses the newest runtime from several folders, including the application folder; see [DISTRIBUTION.md](DISTRIBUTION.md#where-the-wrapper-looks-for-the-runtime). For maximum security (e.g. to reduce DLL hijacking risk), create the manager with **load-only-from-System32**: `new GameInputManager(logger, loadOnlyFromSystem32: true)`. The DLL is then loaded only from System32, also by the load diagnostics; if it is not there, init fails and `GetDevices()` returns an empty list. See [SECURITY.md](SECURITY.md).

---

## Samples and compatibility

- **Samples (Core repo):** `samples/GameInputSharp.Samples.Console` (enumeration and rumble), `samples/GameInputSharp.Samples.MonoGame` (game loop integration).
- **Engines and desktop:** See [COMPATIBILITY.md](COMPATIBILITY.md) for Unity, MonoGame, Godot, Stride, and WPF/WinUI.

For full API details, see the XML documentation on the types in your IDE or in the packaged assembly.
