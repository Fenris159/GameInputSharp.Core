# Samples — Unity

**Current Unity releases cannot load GameInputSharp.Core.** Their players run C# on Mono or IL2CPP and support assemblies up to .NET Standard 2.1, while this library needs .NET 8 or later. Unity has announced a CoreCLR-based player with .NET 10 for Unity 6.8. The script below is a starting point for that version and has not been tested.

## Requirements

- A Unity version whose player runs on .NET 8 or later
- Windows with the GameInput runtime

## Setup

1. Copy `GameInputSharp.Core.dll` and `Microsoft.Extensions.Logging.Abstractions.dll` (with its dependencies) into `Assets/Plugins`.
2. Install the GameInput runtime where the game runs (`winget install Microsoft.GameInput`).
3. Add the script to a GameObject.

## Example script

```csharp
using UnityEngine;
using GameInputSharp.Abstractions;
using GameInputSharp.Devices;

public class GameInputProvider : MonoBehaviour
{
    private GameInputManager _manager;
    private GamepadDevice _gamepad;
    private bool _devicesChanged = true;

    void Start()
    {
        _manager = new GameInputManager();
        _manager.DeviceCallback += (_, _) => _devicesChanged = true;
    }

    void Update()
    {
        _manager.DispatchCallbacks();
        if (_devicesChanged)
        {
            _devicesChanged = false;
            FindGamepad();  // the first call takes about a second
        }

        if (_gamepad != null && _manager.GetCurrentGamepadState(_gamepad) is { } state)
        {
            bool a = (state.Buttons & (uint)GameInputGamepadButtons.A) != 0;
            float rumble = a ? 0.5f : 0f;
            _gamepad.Haptics.SetVibration(rumble, rumble);
        }
    }

    private void FindGamepad()
    {
        _gamepad?.Dispose();
        _gamepad = null;
        foreach (var device in _manager.GetDevices())
        {
            if (_gamepad == null && device is GamepadDevice gamepad)
                _gamepad = gamepad;
            else
                device.Dispose();
        }
    }

    void OnDestroy()
    {
        _gamepad?.Dispose();
        _manager?.Dispose();
    }
}
```

The script looks for devices again only when `DeviceCallback` reports a change, polls the gamepad every frame, and rumbles while A is held.

For mouse, keyboard and other controllers see the [Full usage guide](../USAGE.md).

## Platform

GameInput is Windows-only. On other platforms, `GetDevices()` returns an empty list.

---

**Sample location:** `samples/GameInputSharp.Samples.Unity/README.md`
