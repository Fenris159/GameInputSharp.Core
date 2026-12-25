# GameInputSharp.Core — test results

This document describes the automated tests for the wrapper and how to run them.

---

## How to run

From the repository root, with the .NET 10 SDK. The tests run on .NET 8, 9 and 10; add `-f net10.0` if you do not have the older runtimes:

```bash
# No GameInput runtime, hardware or Windows needed
dotnet test tests/GameInputSharp.Tests/GameInputSharp.Tests.csproj --filter Category=CI

# Everything; the Hardware tests use the installed runtime and connected devices
dotnet test tests/GameInputSharp.Tests/GameInputSharp.Tests.csproj
```

On Linux or macOS, add `-p:EnableWindowsTargeting=true`.

---

## What is tested

| Tests | Contents |
|-------|----------|
| **FakeRuntimeTests** (CI) | The whole wrapper against `FakeGameInput`, an in-memory GameInput with real COM vtables and reference counts: enumeration (including issue #2), connect and disconnect, polling, callbacks, reading history, mapper, haptics, wait handle, several managers, leaks, behavior after dispose |
| **NativeLayoutTests** (CI) | Size and field offsets of every native struct against values that a C++ compiler computed from Microsoft’s 3.4 header |
| **VtableTests** (CI) | Every native method that the wrapper can call goes to the slot that Microsoft’s 3.4 header gives it |
| **GameInputManagerTests**, **DeviceWrapperTests** | Argument checks, behavior after dispose, constants; tests in the `Hardware` category use the real runtime |

Tests in the `Hardware` category pass without checking anything when no device is found.

---

## Latest run

2026-12-25:

| Run | Result |
|-----|--------|
| All tests on .NET 10, Linux; no runtime, so the Hardware tests find no devices | 112 of 112 passed (102 of them CI) |
| All tests on Windows builds of .NET 8, 9 and 10 under Wine, each with GameInput 3.4 and 4.1; keyboard, mouse and virtual gamepad present | 112 of 112 passed in all six runs |

GitHub Actions runs the CI tests on Windows Server with .NET 8, 9 and 10 for every pull request.

An earlier build from the same day also passed under Wine with an Xbox Elite Series 2 connected over Bluetooth.

Not run yet: Windows with physical devices.

---

## Testing with a connected gamepad

With a gamepad connected and the GameInput runtime available:

1. **Run the full test suite** — The tests `Gamepad_WhenConnected_GetCurrentGamepadState_ReturnsNonNull` and `TryGetDeviceByDeviceId_WhenDeviceExists_ReturnsTrueAndDevice` only assert when at least one device is present; they validate live state and device lookup.
2. **Run the Console sample** — It enumerates devices, prints gamepad state (buttons, triggers, thumbsticks), verifies `TryGetDeviceByDeviceId(DeviceId)`, and triggers a short rumble:

   ```bash
   dotnet run --project samples/GameInputSharp.Samples.Console/GameInputSharp.Samples.Console.csproj
   ```

   Example output when a gamepad is found:

   ```
   GameInputSharp.Samples.Console — device enumeration and gamepad test.
   GameInput init: OK
   Raw devices from GameInput API: 1

   Devices found: 1
     - <Your Gamepad Name> (Id: ...)
       [Gamepad] Buttons: 0x...  L/R Trigger: 0.00 / 0.00
       [Gamepad] LeftStick: (0.00, 0.00)  RightStick: (0.00, 0.00)
       [Gamepad] TryGetDeviceByDeviceId(DeviceId): True
       [Gamepad] Triggering short rumble.
   Done.
   ```

If you see "Devices found: 0", ensure the [GameInput runtime](https://learn.microsoft.com/en-us/gaming/gdk/_content/gc/reference/input/gameinput-overview) is installed and the gamepad is connected and recognized by Windows.
