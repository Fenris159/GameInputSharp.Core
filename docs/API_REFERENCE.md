# API constants and flags reference

Quick reference for **input kinds**, **focus policy**, **device status**, and pointers to other references. All constants are in `GameInputSharp.Abstractions` unless noted.

---

## Input kinds (`GameInputKinds`)

Used for: `GetCurrentReading` / state APIs, `RegisterReadingCallback`, `CreateAggregateDevice`, `GetExtraAxisCount` / `GetExtraButtonCount` (and indexes), device filtering. Values are flags; combine with bitwise OR if needed.

| Constant | Value | Use |
|----------|-------|-----|
| Unknown | 0x00000000 | No specific kind |
| Controller | 0x0000000E | Generic controller (axis/button/switch) |
| Keyboard | 0x00000010 | Keyboard |
| Mouse | 0x00000020 | Mouse |
| Sensors | 0x00000040 | Motion, gyro, orientation |
| ArcadeStick | 0x00010000 | Arcade stick |
| FlightStick | 0x00020000 | Flight stick |
| Gamepad | 0x00040000 | Gamepad |
| RacingWheel | 0x00080000 | Racing wheel |
| RawDeviceReport | 0x00000001 | Raw device reports |
| ControllerAxis | 0x00000002 | Generic controller axes |
| ControllerButton | 0x00000004 | Generic controller buttons |
| ControllerSwitch | 0x00000008 | Generic controller switches |
| UiNavigation | 0x01000000 | Not part of the v3 API; some runtimes still report it in `DeviceInfo.SupportedInput` |

---

## Focus policy (`GameInputFocusPolicy`)

Pass to `GameInputManager.SetFocusPolicy(uint)`. Values are flags; combine with bitwise OR.

| Constant | Value | Description |
|----------|-------|--------------|
| Default | 0x00000000 | Receive input only while in the foreground |
| Exclusive | 0x00000002 | While in the foreground, stop other processes from receiving input |
| ExclusiveForegroundGuideButton | 0x00000008 | While in the foreground, stop other processes from receiving the Guide button |
| ExclusiveForegroundShareButton | 0x00000020 | While in the foreground, stop other processes from receiving the Share button |
| Background | 0x00000040 | Receive input while in the background |
| EnableBackgroundGuideButton | 0x00000080 | Receive the Guide button while in the background |
| EnableBackgroundShareButton | 0x00000100 | Receive the Share button while in the background |

---

## System buttons (`GameInputSystemButtons`)

Used for the filter of `RegisterSystemButtonCallback` and in `SystemButtonEventArgs`.

| Constant | Value | Description |
|----------|-------|--------------|
| None | 0 | No button |
| Guide | 0x00000001 | Guide (Xbox) button |
| Share | 0x00000002 | Share button |

---

## Mouse (`GameInputMouseButtons`, `GameInputMousePositions`)

Flags in `MouseState.Buttons` and `MouseState.Positions`.

| Button | Value | | Position | Value |
|--------|-------|-|----------|-------|
| Left | 0x01 | | Absolute | 0x01 |
| Right | 0x02 | | Relative | 0x02 |
| Middle | 0x04 | | | |
| Button4 | 0x08 | | | |
| Button5 | 0x10 | | | |
| WheelTiltLeft | 0x20 | | | |
| WheelTiltRight | 0x40 | | | |

---

## Device status (`GameInputDeviceStatus`)

Returned by `GetDeviceStatus()` and in `DeviceCallbackEventArgs.CurrentStatus` / `PreviousStatus`. Use when filtering device callbacks or checking connection.

| Constant | Value | Description |
|----------|-------|--------------|
| NoStatus | 0x00000000 | No status / disconnected |
| Connected | 0x00000001 | Device is connected |
| HapticInfoReady | 0x00200000 | Haptic info is available from `GamepadDevice.GetHapticInfo()` |
| AnyStatus | 0xFFFFFFFF | Match any status (e.g. callback registration filter) |

Example:

```csharp
uint status = gamepad.GetDeviceStatus();
bool connected = (status & GameInputDeviceStatus.Connected) != 0;

// In device callback
if ((args.CurrentStatus & GameInputDeviceStatus.Connected) != 0)
    Console.WriteLine("Device connected");
```

---

## Force feedback

- **Effect kinds:** `GameInputSharp.Haptics.ForceFeedbackEffectKind` (Constant, Ramp, SineWave, SquareWave, TriangleWave, SawtoothUpWave, SawtoothDownWave, Spring, Friction, Damper, Inertia).
- **Params and envelope:** `ForceFeedbackEnvelope`, `ForceFeedbackConstantParams`, etc. in `GameInputSharp.Haptics`. Envelope durations are in **microseconds**.
- **Usage:** See [USAGE.md](USAGE.md) — “All force feedback effect kinds (full complexity)”.

---

## Axis and button mapping

- **Device control layouts** (gamepad, flight stick, racing wheel, arcade stick): [MAPPING_REFERENCE.md](MAPPING_REFERENCE.md).
- **Enums:** `GameInputGamepadAxes`, `GameInputGamepadButtons`, `GameInputFlightStickAxes`, `GameInputFlightStickButtons`, `GameInputRacingWheelAxes`, `GameInputRacingWheelButtons`, `GameInputArcadeStickButtons`, `GameInputElementKind`, `GameInputSwitchPosition` in `GameInputSharp.Abstractions`.

---

## Other docs

| Topic | Document |
|-------|----------|
| Setup, polling, haptics, callbacks | [USAGE.md](USAGE.md) |
| Device control layouts (axes/buttons) | [MAPPING_REFERENCE.md](MAPPING_REFERENCE.md) |
| Audit and gaps | [AUDIT.md](AUDIT.md) |
| API alignment with Microsoft docs | [API_ALIGNMENT.md](API_ALIGNMENT.md) |
| Changelog (Core only) | [CHANGELOG.md](CHANGELOG.md) |
| Security and safety | [SECURITY.md](SECURITY.md) |
| Unity, MonoGame, WPF, etc. | [COMPATIBILITY.md](COMPATIBILITY.md) |
