# GameInput API alignment with Microsoft documentation

This document describes how **GameInputSharp.Core** aligns with [Microsoft's official GameInput API](https://learn.microsoft.com/en-us/gaming/gdk/docs/reference/input/gameinput/gameinput_members). Historical changes (e.g. initialization and enumeration fixes) are recorded in **[CHANGELOG.md](CHANGELOG.md)**.

**Reference:** [GameInput API members](https://learn.microsoft.com/en-us/gaming/gdk/docs/reference/input/gameinput/gameinput_members) | [GameInputCreate](https://learn.microsoft.com/en-us/gaming/gdk/docs/reference/input/gameinput/functions/gameinputcreate) | [GameInputDeviceInfo](https://learn.microsoft.com/en-us/gaming/gdk/docs/reference/input/gameinput/structs/gameinputdeviceinfo) | [IGameInput](https://learn.microsoft.com/en-us/gaming/gdk/docs/reference/input/gameinput/interfaces/igameinput/igameinput) | [IGameInputDevice](https://learn.microsoft.com/en-us/gaming/gdk/docs/reference/input/gameinput/interfaces/igameinputdevice/igameinputdevice)

---

## Current alignment

### Entry point and initialization

- The wrapper calls the DLL export **GameInputInitialize** with the interface ID of the v3 `IGameInput`. `GameInputCreate` in the v3 header is an inline function that does the same through Microsoft’s loader library; the DLL’s own `GameInputCreate` export is the old v0 entry point and is not used.
- The runtime is located as in Microsoft’s loader source (`native/src/GameInput.cpp` in the package). See [DISTRIBUTION.md](DISTRIBUTION.md).

### COM calls

- Interfaces are called directly through their vtables (`GameInputComInterfaces.cs`), not through .NET runtime callable wrappers. Each call uses the slot number from the v3 header.
- References returned by the runtime are owned by the caller and released exactly once.
- Callbacks are static unmanaged functions that receive a numeric context ID.

### Device enumeration

- One device callback stays registered for the lifetime of the manager, with **blocking enumeration** and a filter for all v3 input kinds. A filter of 0 (GameInputKindUnknown) matches no device. The list of connected devices is kept up to date by later callbacks.

### GameInputDeviceInfo and strings

- [GameInputDeviceInfo](https://learn.microsoft.com/en-us/gaming/gdk/docs/reference/input/gameinput/structs/gameinputdeviceinfo) is read through a struct with the layout of the v3 header. `displayName` and `pnpPath` are UTF-8; a null pointer becomes an empty string, so a device can still have an empty name.

### Struct layouts

- All structs that cross the boundary are blittable. `bool` in the native API is one byte. `NativeLayoutTests` compares their sizes and offsets with values that a C++ compiler computed from Microsoft’s 3.4 header.

---

## Differences from the native API

| Area | Wrapper |
|------|---------|
| **Device classes** | `GamepadDevice` also stands for arcade sticks, flight sticks, racing wheels, other controllers and motion sensors. |
| **Callbacks** | Queued, and raised as .NET events by `DispatchCallbacks`. |
| **GetNextReading** | Continues with the newest reading if the reference is no longer in the history; the native method returns `GAMEINPUT_E_REFERENCE_READING_TOO_OLD`. |
| **Controller buttons** | Returned as `uint` (0 or 1) instead of one-byte `bool`. |

What is not covered at all is listed in [AUDIT.md](AUDIT.md).

---

## Checklist for future changes

- [ ] Any new GameInput entry point or COM method: confirm name and signature against Microsoft docs (learn.microsoft.com/gaming/gdk/docs/reference/input/gameinput/...).
- [ ] Structs passed to or from native: verify layout (field order, sizes, padding) against GameInput.h and add it to `NativeLayoutTests`.
- [ ] New COM methods: take the slot number from the header and add the method to `FakeGameInput`, so that a test calls it.
- [ ] String encoding: GameInputDeviceInfo and other doc-specified strings are UTF-8 unless stated otherwise.
- [ ] Enums and constants: use values from official docs or GameInput.h to avoid mismatches with the runtime.
