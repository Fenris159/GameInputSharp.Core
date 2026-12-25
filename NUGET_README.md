# GameInputSharp.Core

Universal, idiomatic C# wrapper for **Microsoft.GameInput**. Targets .NET 8, 9 and 10, for use in plain .NET, WPF/WinUI, MonoGame, Godot C# and Stride applications on Windows. This package covers game and desktop input, haptics, and device callbacks.

Package: [GameInputSharp.Core on NuGet.org](https://www.nuget.org/packages/GameInputSharp.Core/)

Repository: [github.com/Fenris159/GameInputSharp.Core](https://github.com/Fenris159/GameInputSharp.Core)

## Compliance and redistribution

**This is a third-party C# wrapper library.** It requires the official **Microsoft.GameInput** NuGet package. Not affiliated with, endorsed by, or supported by Microsoft Corporation. Intended for Windows PC development.

- **Dependency:** Use only the [Microsoft.GameInput NuGet package](https://www.nuget.org/packages/Microsoft.GameInput). Do not depend on the full GDK or Xbox-specific libraries.
- **Redistribution:** Your application must bring the GameInput runtime along, according to Microsoft's rules: include **GameInputRedist.msi** from the Microsoft.GameInput package in your installer. See the documentation of that package for current requirements.
- **Runtime:** The wrapper needs the GameInput runtime 3.0 or later on the target machine. Install the redistributable with your application (`GameInputRedist.msi` from the Microsoft.GameInput package, or `winget install Microsoft.GameInput`). The GameInput.dll that ships with Windows can be too old.

## Setup

Add the package:

```powershell
dotnet add package GameInputSharp.Core
```

Or add a package reference:

```xml
<PackageReference Include="GameInputSharp.Core" Version="2.0.0" />
```

Target **.NET 8 or later**. **Version 2.0 is the last one that supports .NET 8 and .NET 9.** Microsoft ended support for both in November 2026; later versions of this library need .NET 10 or newer. Full device support requires Windows and the GameInput runtime.

Upgrading from 1.x? See the breaking changes for 2.0.0 in `CHANGELOG.md`.

## Quick start

```csharp
using GameInputSharp.Abstractions;
using GameInputSharp.Devices;

using var manager = new GameInputManager();
var devices = manager.GetDevices();
foreach (var device in devices)
{
    Console.WriteLine($"{device.DisplayName} - {device.DeviceId}");
    if (device is GamepadDevice gamepad)
        gamepad.Haptics.SetVibration(0.5f, 0.5f);
    device.Dispose(); // you own the devices
}
```

The first `GetDevices()` call takes about one second, because GameInput needs that long to discover the devices. Call it once while loading, not every frame.

## Included docs

The package includes offline documentation under `docs-site/` when built with MkDocs before packing, plus markdown guides under `docs/`.

- Usage guide: `docs/USAGE.md`
- Compatibility guide: `docs/COMPATIBILITY.md`
- Changelog: `CHANGELOG.md`
- Full documentation and samples: [GitHub repository](https://github.com/Fenris159/GameInputSharp.Core)

## License

MIT. By using this library you agree to comply with Microsoft's redistribution and licensing terms for GameInput.
