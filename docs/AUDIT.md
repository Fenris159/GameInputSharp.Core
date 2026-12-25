# GameInputSharp.Core — audit summary

State of the wrapper at version 2.0.0, compared with the **v3 API** in Microsoft.GameInput 3.4.218: what is covered, how it was checked, and what is missing.

See also [API_ALIGNMENT.md](API_ALIGNMENT.md) (how the interop works), [SECURITY.md](SECURITY.md) and [TEST_RESULTS.md](TEST_RESULTS.md).

---

## 1. Coverage

| Native interface | Covered by |
|------------------|------------|
| **IGameInput** | `GameInputManager`: device list and lookup, current/next/previous reading, reading, device, system button and keyboard layout callbacks, focus policy, aggregate devices, dispatcher |
| **IGameInputReading** | `GameInputManager.Get…FromReading` and `GetController…`: gamepad, mouse, keyboard, sensors, arcade stick, flight stick, racing wheel, generic axes/buttons/switches, raw report, device, timestamp |
| **IGameInputDevice** | `InputDevice` and `GamepadDevice`: info, status, haptic info, rumble, force feedback, mapper, extra axes and buttons, DirectInput escape, raw reports |
| **IGameInputForceFeedbackEffect** | `ForceFeedbackEffect`: all 11 effect kinds, start, pause, stop, gain, state |
| **IGameInputMapper** | `InputMapper`: all methods |
| **IGameInputRawDeviceReport** | `RawDeviceReport`: info, size, get and set data |
| **IGameInputDispatcher** | `DispatchCallbacks`, `DispatcherWaitHandle` |

---

## 2. Gaps

| Not covered | Effect |
|-------------|--------|
| **GameInput v4 API** | Runtime 4.x works, because it still supports v3 clients. New v4 features are not available. |
| **Nested device info** (labels, keyboard and mouse details, force feedback motor capabilities, report descriptions) | `DeviceInfo` tells only whether the information exists (`Has…` and counts), not its contents. |
| **Effect parameters after creation** (`GetParams`, `SetParams`) and `GetDevice` on effects and reports | Create a new effect instead. |
| **Devices that offer only raw reports** (`GameInputKindRawDeviceReport` and nothing else) | Not returned by `GetDevices()` and not counted by `GetDiagnostics()`. Raw reports of all other devices are available. |
| **v0-only features** (battery state, power off, exclusive raw access) | Removed by Microsoft in later versions. |

---

## 3. Behavior to know about

- **The first `GetDevices()` call takes about one second.** That is GameInput’s own discovery time. Microsoft says that blocking enumeration helps but does not guarantee that every device is found, so subscribe to `DeviceCallback` for devices that appear later.
- **Every call returns new device objects** that the caller must dispose. Use `DeviceId` to match them.
- **One physical device can appear as several devices.**
- **The manager is not thread-safe,** and events are raised on the thread that calls `DispatchCallbacks`.
- **Readings, mappers, reports and effects must be disposed.** Only the device classes have a finalizer.
- **Force feedback is not rumble.** `AdvancedHaptics` and `CreateForceFeedbackEffect` need force feedback motors, which Xbox-style gamepads usually do not have.
- **Failures return null, false or an empty list.** With an `ILogger`, `GameInputManager` logs failed initialization, failed callback registrations (with the HRESULT) and exceptions in `ReadingCallback` handlers. Other failed calls are not logged.
- **A `DispatcherWaitHandle` affects the whole process:** while one exists, callbacks of all managers are delivered only when some manager calls `DispatchCallbacks`.

---

## 4. Verification

| Check | Environment |
|-------|-------------|
| Unit tests against an in-memory GameInput with real vtables and reference counting | Any system, no runtime or hardware |
| Struct sizes, field offsets and vtable slots against Microsoft’s header | Any system |
| Unit tests on Windows Server without a GameInput runtime | GitHub Actions, for every pull request |
| Enumeration, polling, callbacks, simulated plugging in and out, reading history, mapper, wait handle, several managers and leak checks with keyboard, mouse, virtual gamepad and an Xbox Elite Series 2 connected by Bluetooth | Microsoft’s runtimes 3.4 and 4.1 under Wine |

**Not verified:** physical devices on Windows. Names and paths of real devices, actual rumble and force feedback, sensors, racing wheels, flight sticks, system buttons and keyboard layout changes still need a test on hardware.
