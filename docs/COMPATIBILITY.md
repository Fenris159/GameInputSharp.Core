# GameInputSharp.Core — engine and app compatibility

GameInputSharp.Core is a plain .NET library with no engine-specific code.

---

## Repository and build output

Open and build from **this repository root** (the folder that contains `GameInputSharp.Core.sln`). All build artifacts (`bin`, `obj`) and `dotnet pack` output are written under that folder. If you moved the project from another path, remove or rename the old folder so tooling and builds use only this copy. This repo has its own `.git` so Source Link and Git use this directory as the root. You can use it from any C# environment that can load a .NET 8 assembly and runs on Windows.

---

## Unity

**Current Unity releases cannot load this library.** Their players run C# on Mono or IL2CPP and support assemblies up to .NET Standard 2.1; GameInputSharp.Core needs .NET 8 or later. Unity has announced a CoreCLR-based player with .NET 10 for Unity 6.8. This library has not been tested with it. See `samples/GameInputSharp.Samples.Unity/README.md` for a script to start from.

---

## MonoGame

- **Target:** `net8.0-windows` or later, with the WindowsDX project type.
- **How:** Create a `GameInputManager` in `Game.Initialize()`, get the devices once, and poll them in `Update()`.
- **Sample:** `samples/GameInputSharp.Samples.MonoGame`.

---

## Godot C\#

- **Target:** `net8.0` (the default of many Godot 4 versions) or later. Use a Windows export.
- **How:** Reference **GameInputSharp.Core** from your Godot C# project. Create the manager in `_Ready` and poll in `_Process`.

---

## Stride

- **Target:** A Stride version that runs on .NET 8 or later. Stride 4.3 runs on .NET 10.
- **How:** Reference **GameInputSharp.Core**, create the `GameInputManager` in a script’s `Start` and poll in `Update`.

---

## WPF / WinUI desktop

- **Target:** `net8.0-windows` or later.
- **How:** Reference **GameInputSharp.Core**. The first `GetDevices()` call takes about one second, so run it on a background thread. The manager is not thread-safe: never use it from two threads at the same time.
- **Sample:** `samples/GameInputSharp.Samples.Wpf`.

---

## Summary

| Environment | Reference GameInputSharp.Core | Sample | Documentation |
|-------------|------------------------------|--------|----------------|
| Unity       | Not possible in current releases | `samples/GameInputSharp.Samples.Unity` | [Samples — Unity](samples/unity.md) |
| MonoGame    | Project reference             | `samples/GameInputSharp.Samples.MonoGame` | [Samples — MonoGame](samples/monogame.md) |
| Godot C#    | Project reference             | `samples/GameInputSharp.Samples.Godot` | [Samples — Godot](samples/godot.md) |
| Stride      | Project reference             | `samples/GameInputSharp.Samples.Stride` | [Samples — Stride](samples/stride.md) |
| WPF / WinUI | Project reference             | `samples/GameInputSharp.Samples.Wpf` | [Samples — WPF / WinUI](samples/wpf-winui.md) |

All require **Windows** and the **GameInput runtime** (gameinput.dll / GameInputRedist.dll) for devices to be enumerated. For a single index of all samples, see [Samples by environment](samples/index.md).

---

## Controllers and connection

- **Xbox Elite / wireless adapter:** Some Xbox controllers connected via the **Xbox Wireless Adapter** are exposed to Windows as XInput or through the Xbox Accessories stack; the **GameInput** API may not enumerate them on all Windows/driver configurations. If the Console sample shows **Init: OK, Raw devices: 0**, the runtime is fine but no devices are being reported by GameInput. Update to the newest GameInput redistributable first. Then try connecting the same controller over **USB** to see if it appears; if it does, the wireless adapter path may not be wired into GameInput on your system. The Xbox Accessories app can still see the device via a different API.
