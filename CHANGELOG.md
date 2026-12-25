# Changelog

All notable product changes to **GameInputSharp.Core** are documented here.

This changelog intentionally excludes workflow, CI, publishing, and package-distribution automation changes. Those are repository operations, not package behavior.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.0.0/).

## [Unreleased]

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

## [1.0.1] - 2026-06-14

### Fixed

- Treat unsupported GameInput COM interfaces as an unavailable runtime instead of throwing during initialization. This keeps `GetDevices()` and related APIs aligned with the documented behavior: if the GameInput runtime is missing or incompatible, calls return empty/null results rather than crashing.
- Validate null, empty, or short inputs in `FindDeviceFromId` and `FindDeviceFromPlatformString` before attempting GameInput initialization.

### Changed

- Removed documentation references that directed medical, simulation, or robotics use cases to a separate Enterprise package.
- Added a NuGet-specific package README without GitHub badges while keeping the repository README optimized for GitHub.

## [1.0.0] - 2026-06-14

### Added

- Added public and internal constants for GameInput raw/controller subflags:
  - `RawDeviceReport`
  - `ControllerAxis`
  - `ControllerButton`
  - `ControllerSwitch`

### Changed

- Promoted GameInputSharp.Core from alpha to stable version 1.0.0.
- Updated the Microsoft.GameInput dependency from 3.2.138 to 3.4.218.
- Updated the console sample to use Microsoft.GameInput 3.4.218.

### Security

- Capped native-derived extra axis/button counts at 1024 before allocating managed or native buffers.
- Limited `DirectInputEscape` input and output buffers to 64 KB each.
- Limited raw device report buffers to 8192 bytes.
- Rejected platform strings longer than 2048 characters.
- Capped keyboard `maxKeys` reads at 1024.
- Added a System32-only GameInput DLL loading option.
- Added callback re-entrancy guards that prevent `Dispose()` or `UnregisterCallback(ulong)` from being called inside a callback.
- Rejected all-zero device IDs for `FindDeviceFromId` and `DisableAggregateDevice`.

## [2026-02] - 2026-02

### Changed

- Switched initialization to the official `GameInputCreate(IGameInput**)` API.
- Fixed device enumeration to use an explicit device kind filter for common gamepad, controller, keyboard, and mouse devices.
- Aligned `GameInputDeviceInfo` layout and string encoding handling with Microsoft.GameInput documentation while avoiding unsafe display name and PNP path reads on PC runtimes.

### Added

- Added API alignment documentation for initialization, COM methods, struct layout, and future interop changes.
