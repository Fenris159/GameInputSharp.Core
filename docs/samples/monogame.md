# Samples — MonoGame

Minimal MonoGame (Windows) sample that integrates GameInputSharp in the game loop. The runnable project is in **`samples/GameInputSharp.Samples.MonoGame`**.

## Run

From the repository root:

```bash
dotnet run --project samples/GameInputSharp.Samples.MonoGame/GameInputSharp.Samples.MonoGame.csproj
```

## Requirements

- .NET 10, Windows
- [MonoGame.Framework.WindowsDX](https://www.nuget.org/packages/MonoGame.Framework.WindowsDX)
- GameInput runtime on the machine

## Pattern

- **Initialize:** Creates a `GameInputManager` and gets the gamepads once.
- **Update:** Calls `DispatchCallbacks`, looks for gamepads again only when `DeviceCallback` reported a change, and polls each gamepad. While A is held, the gamepad rumbles and the background turns green.
- **UnloadContent:** Disposes the gamepads and the manager.

```csharp
protected override void Initialize()
{
    _gameInputManager = new GameInputManager();
    _gameInputManager.DeviceCallback += (_, _) => _devicesChanged = true;
    RefreshGamepads();  // the first call waits until GameInput has found the devices (about a second)
    base.Initialize();
}

protected override void Update(GameTime gameTime)
{
    _gameInputManager.DispatchCallbacks();
    if (_devicesChanged)
    {
        _devicesChanged = false;
        RefreshGamepads();
    }

    foreach (var gamepad in _gamepads)
    {
        if (_gameInputManager.GetCurrentGamepadState(gamepad) is not { } state) continue;
        bool pressed = (state.Buttons & (uint)GameInputGamepadButtons.A) != 0;
        float rumble = pressed ? 0.5f : 0f;
        gamepad.Haptics.SetVibration(rumble, rumble);
    }
    base.Update(gameTime);
}
```

See the [Full usage guide](../USAGE.md) and [Compatibility](../COMPATIBILITY.md).

---

**Sample location:** `samples/GameInputSharp.Samples.MonoGame/`
