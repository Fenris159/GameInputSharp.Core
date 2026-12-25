# Security and safety — GameInputSharp.Core

This document describes **what is implemented** for security and safety in the GameInputSharp wrapper. It does **not** cover the Microsoft GameInput runtime itself; only how the wrapper uses it and how developer- or attacker-controlled input can affect the process.

**Scope:** The wrapper performs no network I/O, no script/eval, and no execution of user-supplied code. Implemented mitigations address: (1) native DLL loading, (2) marshalling and buffer handling with native code, (3) callback lifetime, and (4) APIs that accept developer- or device-derived data (strings, byte arrays, counts). For a history of security-related changes, see [CHANGELOG.md](CHANGELOG.md).

---

## 1. Risk areas and implemented mitigations

### 1.1 DLL loading (code injection / hijacking)

| Risk | Location | Mitigation implemented |
|------|----------|-------------------------|
| **DLL search order** | `GameInputInterop.GetCandidateDllPaths` | The newest version wins among: `Environment.SystemDirectory`, the redistributable folder registered under `HKLM\SOFTWARE\Microsoft\GameInput` (writable only by administrators), and `AppContext.BaseDirectory`. The default search path is tried last. See [DISTRIBUTION.md](DISTRIBUTION.md#where-the-wrapper-looks-for-the-runtime). For strictest control, **load-only-from-System32** is available: `GameInputManager(logger, loadOnlyFromSystem32: true)` loads only from System32 and fails if the DLL is not there; this includes the load diagnostics. The application directory matters most here: do not install to a folder that other users can write to. |
| **Path disclosure** | `GetLoadPaths`, `GetLastLoadError`, `GetMainPathLoadFailure` | These diagnostic APIs intentionally expose paths and error messages for support. In high-security or sandboxed environments, avoid exposing them to untrusted callers. |

---

### 1.2 Native interop and pointer handling

| Risk | Location | Mitigation implemented |
|------|----------|-------------------------|
| **Invalid pointers** | `GameInputDeviceInfo.displayName` / `pnpPath` | Read as null-terminated UTF-8 through a struct whose layout is pinned by tests; null pointers become empty strings. |
| **COM vtable / method order** | `GameInputComInterfaces.cs` | Slot numbers follow the v3 header; `VtableTests` checks the slot of every method. See [API_ALIGNMENT.md](API_ALIGNMENT.md). |
| **Struct layout mismatch** | Structs passed to/from native | `NativeLayoutTests` compares sizes and offsets with values computed by a C++ compiler from Microsoft’s header. |

---

### 1.3 Buffer and size handling (DoS / memory exhaustion)

| Risk | Location | Mitigation implemented |
|------|----------|-------------------------|
| **Unbounded allocation from native count** | `GetExtraAxisIndexes`, `GetExtraButtonIndexes` | Native-derived `count` is **capped at 1024** before allocation. |
| **Large caller-supplied buffers** | `DirectInputEscape(bufferIn, bufferOut)` | **64 KB maximum** per buffer; over limit returns failure. |
| **Large caller-supplied buffers** | `RawDeviceReport.SetRawData(buffer)`, `GetRawData(buffer)` | **8192 bytes** maximum; over limit returns `false` or 0. |
| **Keyboard key count** | `GetKeyboardStateFromReading(reading, maxKeys)`, `GetCurrentKeyboardState` | **maxKeys capped at 1024**; default remains 256. |

---

### 1.4 String and platform input (native API abuse)

| Risk | Location | Mitigation implemented |
|------|----------|-------------------------|
| **Platform string passed to native** | `FindDeviceFromPlatformString(platformString)` | **2048 character** maximum; longer strings cause the API to return `IntPtr.Zero`. |

---

### 1.5 Callback lifetime

| Risk | Location | Mitigation implemented |
|------|----------|-------------------------|
| **Use after free** | Native callbacks that arrive during or after `Dispose` | Native code gets a numeric ID, not a pointer to managed state. After `Dispose` the ID is unknown and the callback is ignored. |
| **Unbounded queue** | Readings that arrive while the application does not dispatch | At most 1024 readings are queued; the oldest are dropped and `HasOverrunOccurred` is set. |
| **Unbounded queue** | Device, system button and keyboard layout events while the application does not dispatch | **No cap.** These events are small and rare (a person plugs in a device or presses a button), and only recorded after the application subscribed or registered. |
| **Retained effects** | `PlayForceFeedbackConstant(motor, durationMicroseconds, …)` | **No cap.** Each call keeps one native effect and one timer until the effect has finished, so do not pass a duration or call rate from an untrusted source. `CreateForceFeedbackEffect` gives you control over the lifetime. |
| **Re-entrancy** | Callback handlers calling back into the wrapper | **Re-entrancy guard:** `UnregisterCallback` and `Dispose` throw `InvalidOperationException` if invoked from inside a handler of any of the four events of `GameInputManager`. USAGE.md and XML docs state that callbacks must not call `Dispose` or `UnregisterCallback` from within a callback. |

---

## 2. What the wrapper does not do (no finding)

- **No code injection from data:** The wrapper does not interpret user or device data as code (no eval, no dynamic compilation, no loading of paths from device strings).
- **No network:** No sockets or HTTP; no data sent off-host by the library.
- **No file I/O of device data:** The wrapper does not write device identifiers or input state to disk.

---

## 3. Device ID validation

- **FindDeviceFromId** and **DisableAggregateDevice** require `deviceIdBytes` length ≥ 32 (`AppLocalDeviceId.Size`). **All-zero** device IDs are **rejected** (no native call); see XML and USAGE.md.

---

## 4. Summary

- **No classic code injection** (no eval, no execution of user data). Addressed risks: **DLL hijacking** (load order and optional System32-only mode), **memory exhaustion / DoS** (caps on buffers and native-derived counts), and **callback/lifetime** (unregister-before-dispose, re-entrancy guard, all-zero device ID rejection).
- **Ongoing:** When adding new interop APIs (especially byte[], string, or counts from native), reassess buffer limits and document any new risks or caps in this document. Security relies on documented caps and behavior, not obscurity.
