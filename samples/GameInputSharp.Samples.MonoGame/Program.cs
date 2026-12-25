// Phase 3: MonoGame game loop example — integrate GameInputSharp in Update/Draw.
// Run with: dotnet run (Windows; requires MonoGame and GameInput runtime).

using System;
using GameInputSharp.Abstractions;
using GameInputSharp.Devices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace GameInputSharp.Samples.MonoGame;

public class GameInputMonoGameSample : Game
{
    private readonly List<GamepadDevice> _gamepads = new();
    private GameInputManager? _gameInputManager;
    private GraphicsDeviceManager? _graphics;
    private bool _devicesChanged;
    private bool _aPressed;

    public GameInputMonoGameSample()
    {
        _graphics = new GraphicsDeviceManager(this);
        Content.RootDirectory = "Content";
        IsMouseVisible = true;
    }

    protected override void Initialize()
    {
        _gameInputManager = new GameInputManager();
        _gameInputManager.DeviceCallback += (_, _) => _devicesChanged = true;
        RefreshGamepads();  // the first call waits until GameInput has found the devices (about a second)
        base.Initialize();
    }

    private void RefreshGamepads()
    {
        ReleaseGamepads();
        foreach (var device in _gameInputManager!.GetDevices())
        {
            if (device is GamepadDevice gamepad)
                _gamepads.Add(gamepad);
            else
                device.Dispose();
        }
    }

    private void ReleaseGamepads()
    {
        foreach (var gamepad in _gamepads) gamepad.Dispose();
        _gamepads.Clear();
    }

    protected override void Update(GameTime gameTime)
    {
        if (_gameInputManager != null)
        {
            // Raises DeviceCallback. Look for devices again only when something was connected or disconnected.
            _gameInputManager.DispatchCallbacks();
            if (_devicesChanged)
            {
                _devicesChanged = false;
                RefreshGamepads();
            }

            // Poll once per frame (alternative to MonoGame's GamePad class): rumble while A is held.
            _aPressed = false;
            foreach (var gamepad in _gamepads)
            {
                if (_gameInputManager.GetCurrentGamepadState(gamepad) is not { } state) continue;
                bool pressed = (state.Buttons & (uint)GameInputGamepadButtons.A) != 0;
                float rumble = pressed ? 0.5f : 0f;
                gamepad.Haptics.SetVibration(rumble, rumble);
                _aPressed |= pressed;
            }
        }

        if (Keyboard.GetState().IsKeyDown(Microsoft.Xna.Framework.Input.Keys.Escape))
            Exit();

        base.Update(gameTime);
    }

    protected override void Draw(GameTime gameTime)
    {
        GraphicsDevice?.Clear(_aPressed ? Microsoft.Xna.Framework.Color.SeaGreen : Microsoft.Xna.Framework.Color.CornflowerBlue);
        base.Draw(gameTime);
    }

    protected override void UnloadContent()
    {
        ReleaseGamepads();
        _gameInputManager?.Dispose();
        _gameInputManager = null;
        base.UnloadContent();
    }
}

public static class Program
{
    [STAThread]
    static void Main()
    {
        using var game = new GameInputMonoGameSample();
        game.Run();
    }
}
