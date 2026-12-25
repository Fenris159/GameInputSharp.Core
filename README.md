# GameInputSharp.Core

[![CI](https://github.com/Fenris159/GameInputSharp.Core/actions/workflows/ci.yml/badge.svg)](https://github.com/Fenris159/GameInputSharp.Core/actions/workflows/ci.yml)
[![NuGet](https://img.shields.io/nuget/v/GameInputSharp.Core.svg)](https://www.nuget.org/packages/GameInputSharp.Core/)
[![NuGet Downloads](https://img.shields.io/nuget/dt/GameInputSharp.Core.svg)](https://www.nuget.org/packages/GameInputSharp.Core/)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)
[![.NET](https://img.shields.io/badge/.NET-8%20%7C%209%20%7C%2010-512BD4.svg)](src/GameInputSharp.Core/GameInputSharp.Core.csproj)
[![Windows](https://img.shields.io/badge/platform-Windows-0078D4.svg)](docs/COMPATIBILITY.md)

Universal, idiomatic C# wrapper for **Microsoft.GameInput**. Targets .NET 8, 9 and 10, for use in plain .NET, WPF/WinUI, MonoGame, Godot C# and Stride applications on Windows. This package covers game and desktop input, haptics, and device callbacks.

**Repository layout:** This repo contains the **GameInputSharp.Core** project only. Open **GameInputSharp.Core.sln** to build the library, samples, and tests. The package is published on NuGet.org as [GameInputSharp.Core](https://www.nuget.org/packages/GameInputSharp.Core/).

---

## Compliance and redistribution

**This is a third-party C# wrapper library.** It requires the official **Microsoft.GameInput** NuGet package. Not affiliated with, endorsed by, or supported by Microsoft Corporation. Intended for Windows PC development.

- **Dependency:** Use only the [Microsoft.GameInput NuGet package](https://www.nuget.org/packages/Microsoft.GameInput). Do not depend on the full GDK or Xbox-specific libraries.
- **Redistribution:** You must redistribute **gameinput.dll** (and any other runtime files) according to [Microsoft's rules](https://learn.microsoft.com/en-us/gaming/gdk/). See the Microsoft.GameInput package and documentation for current redistribution requirements.
- **How the wrapper and Microsoft.GameInput relate:** The developer adds the official Microsoft NuGet (or gets it automatically when adding GameInputSharp.Core). This repo and the GameInputSharp.Core package do **not** bundle or repackage Microsoft’s files; they only declare a dependency so NuGet pulls Microsoft.GameInput from nuget.org. See [docs/DISTRIBUTION.md](docs/DISTRIBUTION.md).

---

## Documentation

| Audience | Document | Contents |
|----------|----------|----------|
| **Offline docs (one-stop)** | **docs-site/** in NuGet package | Full MkDocs site: quick start, usage, API/mapping, guides, troubleshooting, glossary. Build with `pip install -r requirements-docs.txt && mkdocs build`; then `dotnet pack` includes it. See [docs/BUILD_DOCS_SITE.md](docs/BUILD_DOCS_SITE.md). |
| **Game and desktop** (PC games, WPF/WinUI, kiosks) | [docs/USAGE.md](docs/USAGE.md) | Installation, manager, devices, polling (gamepad/mouse/keyboard), basic and advanced haptics, device callbacks, disposal. |
| **API constants and flags** | [docs/API_REFERENCE.md](docs/API_REFERENCE.md) | Input kinds, focus policy, device status; pointers to force feedback and mapping refs. |
| **Axis/button mapping reference** | [docs/MAPPING_REFERENCE.md](docs/MAPPING_REFERENCE.md) | Library of all device control layouts: gamepad, flight stick, racing wheel, arcade stick (axes, buttons, switches) for use with `InputMapper`. |
| **Engines and desktop setup** | [docs/COMPATIBILITY.md](docs/COMPATIBILITY.md) | Unity, MonoGame, Godot, Stride, WPF/WinUI. |
| **Packaging and Microsoft.GameInput** | [docs/DISTRIBUTION.md](docs/DISTRIBUTION.md) | How the wrapper depends on the official NuGet without bundling Microsoft's files. |
| **Changelog (Core only)** | [CHANGELOG.md](CHANGELOG.md) | Version history and notable product changes for GameInputSharp.Core. |
| **Security and safety** | [docs/SECURITY.md](docs/SECURITY.md) | Implemented mitigations (DLL load, buffers, callbacks). |

---

## Quick start

```csharp
using GameInputSharp.Abstractions;
using GameInputSharp.Devices;

using var manager = new GameInputManager();
var devices = manager.GetDevices();
foreach (var device in devices)
{
    Console.WriteLine($"{device.DisplayName} — {device.DeviceId}");
    if (device is GamepadDevice gamepad)
        gamepad.Haptics.SetVibration(0.5f, 0.5f); // simple rumble
    device.Dispose(); // you own the devices
}
```

---

## Setup

1. Add the [**GameInputSharp.Core** NuGet package](https://www.nuget.org/packages/GameInputSharp.Core/) to your project. The official **Microsoft.GameInput** package is required by the wrapper and is restored by NuGet.
2. **Runtime:** The wrapper needs the GameInput runtime 3.0 or later on the target machine. Install the redistributable with your application (`GameInputRedist.msi` from the Microsoft.GameInput package, or `winget install Microsoft.GameInput`). The GameInput.dll that ships with Windows can be too old. The wrapper uses the newest runtime it finds; see [docs/DISTRIBUTION.md](docs/DISTRIBUTION.md). If the DLL is present but load fails, install [Visual C++ Redistributable (x64)](https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist). If no compatible runtime loads, `GetDevices()` returns an empty list without throwing.
3. Target **.NET 8 or later**. **Version 2.0 is the last one that supports .NET 8 and .NET 9.** Microsoft ended support for both in November 2026; later versions of this library need .NET 10 or newer. The library is intended for **Windows**; on other systems it loads but returns no devices.
4. The first `GetDevices()` call takes about one second, because GameInput needs that long to discover the devices. Call it once while loading, not every frame.

---

## Namespaces

- **GameInputSharp.Core** — Low-level interop (COM/P-Invoke, device enumeration, rumble).
- **GameInputSharp.Abstractions** — `GameInputManager`, `IInputDevice`, `IHapticEffect`.
- **GameInputSharp.Devices** — Gamepads and other controllers, keyboards, mice.
- **GameInputSharp.Haptics** — Basic rumble and advanced waveforms (up to 8 locations per device).

---

## Polling vs callbacks

- **Polling:** Call `GetCurrentGamepadState(gamepad)`, `GetCurrentMouseState(mouse)`, or `GetCurrentKeyboardState(keyboard, maxKeys)` each frame. Use when you need continuous state (buttons, axes, keys).
- **Callbacks:** Subscribe to `GameInputManager.DeviceCallback` and call `DispatchCallbacks(quotaMicroseconds)` from your game loop to learn when a device connects or disconnects, then call `GetDevices()` again.

---

## Samples

- **GameInputSharp.Samples.Console** — Device enumeration and basic gamepad rumble; run on Windows with GameInput runtime for full behavior.
- **GameInputSharp.Samples.MonoGame** — MonoGame game loop integration (Update/Draw with GameInputManager).
- **GameInputSharp.Samples.Wpf** — Lists devices in a WPF window without blocking the UI.
- **samples/** also has notes for Godot, Stride and Unity.

---

## Compatibility (engines and desktop)

See **[docs/COMPATIBILITY.md](docs/COMPATIBILITY.md)** for MonoGame, Godot C#, Stride and WPF/WinUI, and for what Unity needs.

---

## License

See [LICENSE](LICENSE) (MIT). By using this library you agree to comply with Microsoft's redistribution and licensing terms for GameInput.
