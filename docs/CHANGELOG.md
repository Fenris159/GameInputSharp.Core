# Changelog — GameInputSharp.Core

All notable product changes to the **GameInputSharp.Core** package are documented here.

This changelog intentionally excludes workflow, CI, publishing, and package-distribution automation changes. Those are repository operations, not package behavior.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.0.0/).

---

## [Unreleased]

---

## [2.0.0] - 2026-12-25

### Fixed

- `GetDevices()` returned only one device when several were connected ([#2](https://github.com/Fenris159/GameInputSharp.Core/issues/2)). Keyboards and mice were found but dropped, because the wrapper read the device kind from the wrong place. Devices that GameInput discovered a little later were missed as well. The first call now waits for device discovery (about one second); later calls return immediately and follow connects and disconnects.
- `DeviceCallback` was never raised for connected devices.
- `CreateInputMapper` could not be used: its methods called the wrong native functions.
- `GetControllerButtonState`, `GetExtraAxisIndexes` and `GetExtraButtonIndexes` read one-byte native values as four-byte values.
- Force feedback effects lasted ten times too long, and `PlayForceFeedbackConstant` released its effect while it was playing.
- `GameInputFocusPolicy.Background` had the wrong value and did nothing. `GameInputRacingWheelButtons.LeftThumbstick` and `RightThumbstick` had wrong values.
- Native reference leaks in enumeration, polling and device lookup.
- An old GameInput.dll in System32 no longer hides a newer redistributable. The wrapper uses the newest runtime from System32, the folder of Microsoft's installer, and the application folder.
- `DisplayName` and `PnpPath` are read again (they were always empty).
- `IsConnected` reports the current state of the device instead of whether the wrapper was disposed.
- An exception in a `ReadingCallback` handler is logged instead of being ignored silently.
- `DispatchCallbacks` returns even if input arrives as fast as the handlers process it.
- A `DispatcherWaitHandle` no longer stops the callbacks of other `GameInputManager` instances, and is disposed with its manager.
- `ReadingCallback`, `SystemButtonPressed` and `KeyboardLayoutChanged` are not raised any more after `UnregisterCallback` returns.
- `GetMainPathLoadFailure` keeps the first error, even if an older DLL could be loaded afterwards.

### Added

- `net10.0` target.
- `GetCurrentReading`, `GetNextReading`, `GetPreviousReading` and `GetReadingInputKind` on `GameInputManager`, for polling generic controllers and for reading every change since the last frame.
- Trigger rumble: `Haptics.SetVibration(left, right, leftTrigger, rightTrigger)`.
- `DispatcherWaitHandle.WaitHandle`, which can actually be waited on.
- `MouseState.Positions`, `GameInputMouseButtons`, `GameInputMousePositions`, `GameInputSystemButtons`, `GameInputDeviceStatus.HapticInfoReady`, the remaining focus policies, and the flight stick shoulder buttons.
- `InputDevice`, the common base class of `GamepadDevice`, `KeyboardDevice` and `MouseDevice`.

### Changed

- **Breaking:** recompile your application instead of only replacing the DLL. Some constants have new values, which the compiler copies into your code, and some methods have new signatures.
- **Breaking:** `DispatchCallbacks` returns `bool` instead of nothing: true if the quota ran out while more callbacks were waiting.
- **Breaking:** a keyboard or mouse that also reports controller inputs is a `KeyboardDevice` or `MouseDevice`, not a `GamepadDevice`. Arcade sticks, flight sticks, racing wheels and motion sensors without other controls are now listed, as `GamepadDevice`.
- **Breaking:** `SystemButtonPressed` and `KeyboardLayoutChanged` pass `SystemButtonEventArgs` and `KeyboardLayoutEventArgs`. `SystemButtonPressed` is raised on press only, and a filter of 0 means Guide and Share.
- **Breaking:** `ForceFeedbackEnvelope` durations are microseconds, as in the native API. Divide values that you passed as 100-nanosecond units by 10.
- **Breaking:** the caller owns the pointer returned by `GetRawReportFromReading`. Wrap it in `new RawDeviceReport(pointer)` or call `Marshal.Release`.

### Deprecated

- .NET 8 and .NET 9. **2.0 is the last version that supports them.** Microsoft ended support for both in November 2026; later versions need .NET 10 or newer.

### Removed

- **Breaking:** `GameInputRacingWheelButtons.LeftShoulder` and `RightShoulder`. Racing wheels have no such buttons in GameInput; the old values are those of the thumbstick buttons.
- The separate `net8.0-windows` target. Windows projects use `net8.0`, which contains the same code.

### Security

- A GameInput DLL in the application folder is now used if it is newer than the one in System32. Before, System32 always came first. Do not install to a folder that other users can write to, or use `loadOnlyFromSystem32: true`.
- `GetLoadDiagnostics` no longer loads a DLL from outside System32 if the manager was created with `loadOnlyFromSystem32: true`.

---

## [1.0.1] - 2026-06-14

### Fixed

- Treat unsupported GameInput COM interfaces as an unavailable runtime instead of throwing during initialization. This keeps `GetDevices()` and related APIs aligned with the documented behavior: if the GameInput runtime is missing or incompatible, calls return empty/null results rather than crashing.
- Validate null, empty, or short inputs in `FindDeviceFromId` and `FindDeviceFromPlatformString` before attempting GameInput initialization.

### Changed

- Removed documentation references that directed medical, simulation, or robotics use cases to a separate Enterprise package.
- Added a NuGet-specific package README without GitHub badges while keeping the repository README optimized for GitHub.

---

## [1.0.0] - 2026-06-14

### Changed

- Promoted GameInputSharp.Core from alpha to stable version 1.0.0.
- Updated the Microsoft.GameInput dependency from 3.2.138 to 3.4.218.
- Updated the console sample to use Microsoft.GameInput 3.4.218.

### Added

- Added public and internal constants for the GameInput raw/controller subflags:
  - `RawDeviceReport`
  - `ControllerAxis`
  - `ControllerButton`
  - `ControllerSwitch`

### Security and safety hardening

The following improvements were implemented so that the wrapper’s security posture matches [SECURITY.md](SECURITY.md). That document is reframed as **what is implemented** (current mitigations); this changelog records the changes that made it possible.

#### Buffer and size caps (DoS / memory exhaustion)

- **Native-derived counts:** In `GetExtraAxisIndexes` and `GetExtraButtonIndexes`, the `count` from native is **capped at 1024** before allocating `uint[count]` or `AllocHGlobal`. Prevents memory exhaustion from buggy or malicious drivers.
- **DirectInputEscape:** `bufferIn` and `bufferOut` are each limited to **64 KB**. Requests over the limit return failure (e.g. `(false, 0)`). Reduces DoS from large caller-supplied buffers.
- **RawDeviceReport:** `SetRawData(buffer)` and `GetRawData(buffer)` are limited to **8192 bytes**. Over limit returns `false` or `(false, 0)`.
- **Platform string:** `FindDeviceFromPlatformString(platformString)` rejects strings longer than **2048 characters** (returns `IntPtr.Zero`). Reduces stress or undefined behavior in the native API.
- **Keyboard maxKeys:** In `GetKeyboardStateFromReading(reading, maxKeys)` and `GetCurrentKeyboardState(device, maxKeys)`, `maxKeys` is **capped at 1024**. Default remains 256.

#### DLL loading

- **System32-only option:** Added `TryLoadGameInputDllFromSystem32Only(out IntPtr handle)` and `TryCreateGameInput(bool loadOnlyFromSystem32)` in `GameInputInterop`. When `loadOnlyFromSystem32` is true, the DLL is loaded only from `Environment.SystemDirectory`; if not found, init fails.
- **GameInputManager:** New constructor overload `GameInputManager(ILogger? logger, bool loadOnlyFromSystem32)`. Use `new GameInputManager(logger, loadOnlyFromSystem32: true)` for maximum protection against DLL hijacking. Documented in USAGE.md “Security and safety” and SECURITY.md.

#### Callbacks and lifetime

- **Documentation:** USAGE.md now includes a “Security and safety” subsection: callback lifetime (wrapper unregisters callbacks then frees context), rule not to call `Dispose` or `UnregisterCallback` from inside a callback, and link to SECURITY.md. XML on `GameInputManager` and `UnregisterCallback`/`Dispose` updated with the same rules and reference to docs/SECURITY.md.
- **Re-entrancy guard:** In `GameInputManager`, a flag is set while `DeviceCallback`, `ReadingCallback`, `SystemButtonPressed`, or `KeyboardLayoutChanged` is being invoked. If `UnregisterCallback(ulong)` or `Dispose()` is called while that flag is set, the wrapper throws `InvalidOperationException` with a message pointing to SECURITY.md. Prevents undefined behavior from the Microsoft API when callers re-enter from a callback.

#### Device ID validation

- **All-zero rejection:** `FindDeviceFromId` and `DisableAggregateDevice` (in both `GameInputInterop` and `GameInputManager`) now **reject all-zero** device IDs: no native call is made and the API returns `IntPtr.Zero` or `false`. Length requirement (≥ 32 bytes) was already enforced; all-zero check reduces accidental or nonsensical lookups. XML and SECURITY.md updated.

#### Documentation

- **SECURITY.md** reframed as “what is” implemented: risk areas with a single “Mitigation implemented” column, no pending task list. Removed the former “Hardening plan” tables; all completed items are recorded in this changelog.
- **USAGE.md:** “Security and safety” subsection and expanded “Thread safety and callback rules” (including “do not call UnregisterCallback from inside that same callback”).

---

## 2026-02 — API alignment and initialization fixes

### Changed

- **Initialization:** The wrapper uses the official **GameInputCreate(IGameInput\*\*)** API only. The undocumented GameInputInitialize path is not used; the DLL is loaded and GameInputCreate is resolved and called so init matches the Microsoft.GameInput PC runtime and other apps (e.g. EDForceFeedbackXinput).
- **Device enumeration:** Enumeration uses a proper device kind filter (**GameInputKindGamepad | GameInputKindController | GameInputKindKeyboard | GameInputKindMouse**) so connected gamepads, keyboards, and mice are reported. Previously using GameInputKindUnknown (0) resulted in no devices.
- **GameInputDeviceInfo:** Layout and string encoding follow the official GameInputDeviceInfo documentation (UTF-8 for string members). On PC, the wrapper does not read the `displayName` or `pnpPath` pointers from the struct to avoid AccessViolation; those fields are returned as empty strings. DeviceId and other fields are unchanged and work as documented.

### Added

- **docs/API_ALIGNMENT.md** — Documents how the wrapper aligns with Microsoft's official GameInput API (entry point, COM methods, struct layout, checklist for future changes). Historical details of the above corrections are recorded in this changelog.
