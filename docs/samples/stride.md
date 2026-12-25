# Samples — Stride

Example of using GameInputSharp.Core from a **Stride** game on Windows. The script has not been run in Stride.

## Requirements

- Stride on .NET 8 or later (Stride 4.3 runs on .NET 10)
- Windows with the GameInput runtime

## Setup

1. Add the **GameInputSharp.Core** package to your game project.
2. Install the GameInput runtime where the game runs (`winget install Microsoft.GameInput`).
3. Attach the script to an entity.

## Example script

```csharp
using Stride.Engine;
using GameInputSharp.Abstractions;
using GameInputSharp.Devices;

public class GameInputStrideScript : SyncScript
{
    private GameInputManager _manager;
    private GamepadDevice _gamepad;
    private bool _devicesChanged = true;

    public override void Start()
    {
        _manager = new GameInputManager();
        _manager.DeviceCallback += (_, _) => _devicesChanged = true;
    }

    public override void Update()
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

    public override void Cancel()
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

**Sample location:** `samples/GameInputSharp.Samples.Stride/README.md`
