// GameInputSharp.Core — low-level COM interop, safe wrappers, HRESULT handling.
// This is a third-party C# wrapper library. It requires the official Microsoft.GameInput NuGet package.
// Not affiliated with, endorsed by, or supported by Microsoft Corporation. Intended for Windows PC development.

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using GameInputSharp.Abstractions;
using GameInputSharp.Core.Native;
using GameInputSharp.Haptics;
using Microsoft.Win32;

namespace GameInputSharp.Core;

[SupportedOSPlatform("windows")]
internal static unsafe partial class GameInputInterop
{
    [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadLibraryExW(string lpLibFileName, IntPtr hFile, uint dwFlags);

    [DllImport("kernel32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FreeLibrary(IntPtr hModule);

    private static string GetWin32ErrorMessage(int code)
    {
        return code switch
        {
            2 => "File not found.",
            5 => "Access denied.",
            126 => "A dependency of the DLL could not be found (install Visual C++ Redistributable for Visual Studio, x64).",
            127 => "A procedure specified in the DLL could not be found.",
            193 => "Wrong architecture (32-bit vs 64-bit mismatch).",
            _ => $"Win32 error {code}. See https://learn.microsoft.com/en-us/windows/win32/debug/system-error-codes"
        };
    }

    /// <summary>When DLL exists but load failed: tries LoadLibraryEx and returns the Win32 error code and message.</summary>
    public static (int Win32Error, string Message) GetLastLoadError()
    {
        if (!OperatingSystem.IsWindows())
            return (0, string.Empty);
        string? pathToTry = GetCandidateDllPaths(loadOnlyFromSystem32: false).FirstOrDefault();
        if (string.IsNullOrEmpty(pathToTry))
            return (0, "No DLL found to try.");
        IntPtr h = LoadLibraryExW(pathToTry!, IntPtr.Zero, 0);
        if (h != IntPtr.Zero)
        {
            FreeLibrary(h);
            return (0, "Load succeeded (unexpected).");
        }
        int err = Marshal.GetLastWin32Error();
        return (err, GetWin32ErrorMessage(err));
    }

    private const int S_OK = 0;

    // Security hardening: limits to reduce DoS from unbounded allocations or native abuse (see docs/SECURITY.md).
    private const int MaxExtraAxisOrButtonCount = 1024;
    private const int MaxDirectInputEscapeBufferSize = 65536;  // 64 KB per buffer
    private const int MaxPlatformStringLength = 2048;

    /// <summary>Diagnostic: paths checked for GameInput DLL and process bitness. Use when DLL fails to load to verify 32/64-bit and path.</summary>
    public static (string GameInputDllPath, string GameInputRedistPath, bool GameInputDllExists, bool GameInputRedistExists, bool Is64BitProcess) GetLoadPaths()
    {
        if (!OperatingSystem.IsWindows())
            return (string.Empty, string.Empty, false, false, Environment.Is64BitProcess);
        string systemDir = Environment.SystemDirectory ?? string.Empty;
        string path1 = string.IsNullOrEmpty(systemDir) ? "GameInput.dll" : Path.Combine(systemDir, "GameInput.dll");
        string path2 = string.IsNullOrEmpty(systemDir) ? "GameInputRedist.dll" : Path.Combine(systemDir, "GameInputRedist.dll");
        if (!File.Exists(path2) && GetRedistDirectory() is { Length: > 0 } redistDir)
            path2 = Path.Combine(redistDir, "GameInputRedist.dll");
        return (path1, path2, File.Exists(path1), File.Exists(path2), Environment.Is64BitProcess);
    }

    /// <summary>Diagnostic: reports whether a GameInput DLL loaded and the HRESULT from GameInputInitialize. Does not retain the COM object.</summary>
    /// <returns>DllLoaded true if a native DLL was loaded; InitHResult is 0 on success, or the HRESULT from GameInputInitialize, or -1 if the DLL has no GameInputInitialize export (older than GameInput 3.0).</returns>
    public static (bool DllLoaded, int InitHResult) GetLoadDiagnostics()
    {
        using IGameInput? gameInput = TryCreateGameInput(loadOnlyFromSystem32: false, out bool dllLoaded, out int hr);
        return (dllLoaded, hr);
    }

    /// <summary>Attempts to create the GameInput singleton. Returns null if no runtime was found or none supports the v3 API.</summary>
    /// <param name="loadOnlyFromSystem32">If true, load the DLL only from System32 (no Program Files, app directory or default path). Use for maximum security; see docs/SECURITY.md.</param>
    public static IGameInput? TryCreateGameInput(bool loadOnlyFromSystem32 = false) =>
        TryCreateGameInput(loadOnlyFromSystem32, out _, out _);

    private static IGameInput? TryCreateGameInput(bool loadOnlyFromSystem32, out bool dllLoaded, out int hresult)
    {
        dllLoaded = false;
        hresult = 0;
        if (!OperatingSystem.IsWindows())
            return null;

        // Try every candidate, newest first: an inbox GameInput.dll that is too old for v3 must not hide a newer redistributable.
        foreach (string path in GetCandidateDllPaths(loadOnlyFromSystem32))
        {
            if (TryLoadByPath(path, out IntPtr dll))
            {
                IGameInput? gameInput = TryInitialize(dll, out int hr);
                if (gameInput != null || !dllLoaded)
                    hresult = hr;
                dllLoaded = true;
                if (gameInput != null)
                    return gameInput;
            }
        }

        if (!loadOnlyFromSystem32 && NativeLibrary.TryLoad("GameInput.dll", out IntPtr defaultDll))
        {
            IGameInput? gameInput = TryInitialize(defaultDll, out int hr);
            if (gameInput != null || !dllLoaded)
                hresult = hr;
            dllLoaded = true;
            return gameInput;
        }
        return null;
    }

    /// <summary>Calls GameInputInitialize(IID_IGameInput v3). This is what GameInputCreate in the v3 header does; the DLL's own GameInputCreate export is the old v0 entry point.</summary>
    private static IGameInput? TryInitialize(IntPtr dll, out int hresult)
    {
        if (!NativeLibrary.TryGetExport(dll, "GameInputInitialize", out IntPtr initialize))
        {
            hresult = -1;
            return null;
        }
        Guid iid = GameInputNative.IID_IGameInput;
        IntPtr ppv = IntPtr.Zero;
        hresult = ((delegate* unmanaged[Stdcall]<Guid*, IntPtr*, int>)initialize)(&iid, &ppv);
        return hresult == S_OK && ppv != IntPtr.Zero ? new IGameInput(ppv) : null;
    }

    /// <summary>
    /// Finds the GameInput runtimes on this machine in the order they should be tried. Follows LoadGameInputDll in Microsoft's
    /// GameInput.cpp: inbox (System32), redistributable (System32 or the folder registered by its installer) and a copy next to
    /// the application compete on file version, and a tie goes to the later one.
    /// </summary>
    private static List<string> GetCandidateDllPaths(bool loadOnlyFromSystem32)
    {
        var paths = new List<string>();
        string systemDir = Environment.SystemDirectory;
        if (!string.IsNullOrEmpty(systemDir))
        {
            paths.Add(Path.Combine(systemDir, "GameInput.dll"));
            paths.Add(Path.Combine(systemDir, "GameInputRedist.dll"));
        }
        if (!loadOnlyFromSystem32)
        {
            string? redistDir = GetRedistDirectory();
            if (!string.IsNullOrEmpty(redistDir))
                paths.Add(Path.Combine(redistDir, "GameInputRedist.dll"));
            string appDir = AppContext.BaseDirectory;
            if (!string.IsNullOrEmpty(appDir))
            {
                paths.Add(Path.Combine(appDir, "GameInput.dll"));
                paths.Add(Path.Combine(appDir, "GameInputRedist.dll"));
            }
        }
        return OrderByVersion(paths.Where(File.Exists).Select(path => (path, GetFileVersion(path))));
    }

    /// <summary>Newest version first; for equal versions the later candidate wins.</summary>
    internal static List<string> OrderByVersion(IEnumerable<(string Path, Version Version)> candidates) =>
        candidates.Reverse().OrderByDescending(c => c.Version).Select(c => c.Path).ToList();

    private static string? GetRedistDirectory()
    {
        try
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
            using var key = hklm.OpenSubKey(@"SOFTWARE\Microsoft\GameInput");
            return key?.GetValue(RuntimeInformation.ProcessArchitecture == Architecture.X86 ? "RedistDirX86" : "RedistDir") as string;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    private static Version GetFileVersion(string path)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            return new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart, info.FilePrivatePart);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new Version(0, 0, 0, 0);
        }
    }

    // Callback contexts. Native code gets an ID instead of a GCHandle, so a callback that is still in flight after its
    // registration was removed finds nothing here instead of dereferencing a freed handle.
    private static readonly ConcurrentDictionary<IntPtr, object> s_callbackContexts = new();
    private static long s_lastContextId;

    /// <summary>Makes a sink reachable from native callbacks. Pass the returned ID to Register*Callback and call <see cref="RemoveCallbackContext"/> after unregistering.</summary>
    public static IntPtr AddCallbackContext(object sink)
    {
        var id = (IntPtr)Interlocked.Increment(ref s_lastContextId);
        s_callbackContexts[id] = sink;
        return id;
    }

    public static void RemoveCallbackContext(IntPtr contextId) => s_callbackContexts.TryRemove(contextId, out _);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void OnDeviceCallback(ulong callbackToken, IntPtr context, IntPtr device, ulong timestamp, uint currentStatus, uint previousStatus)
    {
        try
        {
            if (s_callbackContexts.TryGetValue(context, out object? sink))
                ((IDeviceCallbackSink)sink).OnDevice(device, timestamp, currentStatus, previousStatus);
        }
        catch { /* an exception must not unwind into native code */ }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void OnReadingCallback(ulong callbackToken, IntPtr context, IntPtr reading)
    {
        try
        {
            if (s_callbackContexts.TryGetValue(context, out object? sink))
                ((ReadingQueue)sink).Enqueue(reading);
        }
        catch { /* an exception must not unwind into native code */ }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void OnSystemButtonCallback(ulong callbackToken, IntPtr context, IntPtr device, ulong timestamp, uint currentButtons, uint previousButtons)
    {
        try
        {
            if (s_callbackContexts.TryGetValue(context, out object? sink))
                ((ConcurrentQueue<SystemButtonEventArgs>)sink).Enqueue(new SystemButtonEventArgs(GetDeviceIdFromPtr(device), timestamp, currentButtons, previousButtons));
        }
        catch { /* an exception must not unwind into native code */ }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void OnKeyboardLayoutCallback(ulong callbackToken, IntPtr context, IntPtr device, ulong timestamp, uint currentLayout, uint previousLayout)
    {
        try
        {
            if (s_callbackContexts.TryGetValue(context, out object? sink))
                ((ConcurrentQueue<KeyboardLayoutEventArgs>)sink).Enqueue(new KeyboardLayoutEventArgs(GetDeviceIdFromPtr(device), timestamp, currentLayout, previousLayout));
        }
        catch { /* an exception must not unwind into native code */ }
    }

    /// <summary>Registers for device arrival and removal, starting with the devices that are already connected.</summary>
    /// <param name="gameInput">IGameInput instance.</param>
    /// <param name="statusFilter">GameInputDeviceStatus flags to report changes of.</param>
    /// <param name="enumerationKind">Blocking (initial callbacks run before this returns) or async.</param>
    /// <param name="contextId">ID of an <see cref="IDeviceCallbackSink"/> from <see cref="AddCallbackContext"/>.</param>
    /// <param name="token">Receives the callback token for <see cref="UnregisterCallback"/>.</param>
    public static bool RegisterDeviceCallback(IGameInput gameInput, uint statusFilter, int enumerationKind, IntPtr contextId, out ulong token) =>
        // The kind filter means "supports at least one of these", so GameInputKindUnknown (0) would never match anything.
        gameInput.RegisterDeviceCallback(IntPtr.Zero, GameInputNative.GameInputKindAllDevices, statusFilter, enumerationKind, contextId, &OnDeviceCallback, out token) == S_OK;

    /// <summary>Registers for reading callbacks (new input readings).</summary>
    /// <param name="gameInput">IGameInput instance.</param>
    /// <param name="devicePtr">Device to receive readings from.</param>
    /// <param name="inputKind">Input kinds to report.</param>
    /// <param name="contextId">ID of a <see cref="ReadingQueue"/> from <see cref="AddCallbackContext"/>.</param>
    /// <param name="token">Receives the callback token.</param>
    public static bool RegisterReadingCallback(IGameInput gameInput, IntPtr devicePtr, uint inputKind, IntPtr contextId, out ulong token) =>
        gameInput.RegisterReadingCallback(devicePtr, inputKind, contextId, &OnReadingCallback, out token) == S_OK;

    /// <summary>Registers for system button (e.g. Xbox) callbacks.</summary>
    /// <param name="gameInput">IGameInput instance.</param>
    /// <param name="devicePtr">Device to receive button events from.</param>
    /// <param name="buttonFilter">GameInputSystemButtons flags; 0 matches no button.</param>
    /// <param name="contextId">ID of a queue of <see cref="SystemButtonEventArgs"/> from <see cref="AddCallbackContext"/>.</param>
    /// <param name="token">Receives the callback token.</param>
    public static bool RegisterSystemButtonCallback(IGameInput gameInput, IntPtr devicePtr, uint buttonFilter, IntPtr contextId, out ulong token) =>
        gameInput.RegisterSystemButtonCallback(devicePtr, buttonFilter, contextId, &OnSystemButtonCallback, out token) == S_OK;

    /// <summary>Registers for keyboard layout change callbacks.</summary>
    /// <param name="gameInput">IGameInput instance.</param>
    /// <param name="devicePtr">Keyboard to receive layout changes from.</param>
    /// <param name="contextId">ID of a queue of <see cref="KeyboardLayoutEventArgs"/> from <see cref="AddCallbackContext"/>.</param>
    /// <param name="token">Receives the callback token.</param>
    public static bool RegisterKeyboardLayoutCallback(IGameInput gameInput, IntPtr devicePtr, IntPtr contextId, out ulong token) =>
        gameInput.RegisterKeyboardLayoutCallback(devicePtr, contextId, &OnKeyboardLayoutCallback, out token) == S_OK;

    /// <summary>Unregisters any callback by token.</summary>
    public static bool UnregisterCallback(IGameInput gameInput, ulong token)
    {
        if (gameInput == null) return false;
        return gameInput.UnregisterCallback(token);
    }

    /// <summary>Creates a dispatcher and its wait handle. Caller must release dispatcher and close wait handle when done.</summary>
    /// <param name="gameInput">IGameInput instance.</param>
    /// <param name="dispatcherPtr">Receives the dispatcher pointer (call Marshal.Release when done).</param>
    /// <param name="waitHandlePtr">Receives the OS wait handle (close with SafeWaitHandle or CloseHandle when done).</param>
    /// <returns>True if both were created.</returns>
    public static bool CreateDispatcherWaitHandle(IGameInput gameInput, out IntPtr dispatcherPtr, out IntPtr waitHandlePtr)
    {
        dispatcherPtr = IntPtr.Zero;
        waitHandlePtr = IntPtr.Zero;
        if (gameInput == null) return false;
        int hr = gameInput.CreateDispatcher(out dispatcherPtr);
        if (hr != S_OK || dispatcherPtr == IntPtr.Zero) return false;
        try
        {
            var dispatcher = new IGameInputDispatcher(dispatcherPtr);
            hr = dispatcher.OpenWaitHandle(out waitHandlePtr);
            if (hr != S_OK || waitHandlePtr == IntPtr.Zero)
            {
                Marshal.Release(dispatcherPtr);
                dispatcherPtr = IntPtr.Zero;
                return false;
            }
            return true;
        }
        catch
        {
            Marshal.Release(dispatcherPtr);
            dispatcherPtr = IntPtr.Zero;
            return false;
        }
    }

    /// <summary>Stops a callback without waiting for in-flight callbacks. Use <see cref="UnregisterCallback"/> to wait for completion.</summary>
    public static void StopCallback(IGameInput gameInput, ulong callbackToken)
    {
        if (gameInput == null) return;
        try { gameInput.StopCallback(callbackToken); }
        catch { /* ignore */ }
    }

    private static int _lastTryLoadWin32Error;
    private static string? _lastTryLoadException;

    /// <summary>After init fails with DLL loaded false: returns the Win32 error and/or exception from the main load path (TryLoadByPath). Use to see why the main path failed while GetLastLoadError may succeed when called later.</summary>
    public static (int Win32Error, string? ExceptionMessage) GetMainPathLoadFailure()
    {
        int err = _lastTryLoadWin32Error;
        string? ex = _lastTryLoadException;
        _lastTryLoadWin32Error = 0;
        _lastTryLoadException = null;
        return (err, ex);
    }

    private static bool TryLoadByPath(string fullPath, out IntPtr handle)
    {
        handle = IntPtr.Zero;
        _lastTryLoadWin32Error = 0;
        _lastTryLoadException = null;
        if (string.IsNullOrEmpty(fullPath))
            return false;
        try
        {
            if (!File.Exists(fullPath))
            {
                _lastTryLoadException = $"File.Exists false: {fullPath}";
                return false;
            }
            if (OperatingSystem.IsWindows())
            {
                handle = LoadLibraryExW(fullPath, IntPtr.Zero, 0);
                if (handle != IntPtr.Zero)
                    return true;
                _lastTryLoadWin32Error = Marshal.GetLastWin32Error();
                return false;
            }
            return NativeLibrary.TryLoad(fullPath, out handle);
        }
        catch (Exception ex)
        {
            _lastTryLoadException = ex.Message;
            return false;
        }
    }

    /// <summary>Gets the native device info struct. Valid while the caller holds a reference to the device.</summary>
    private static bool TryGetNativeDeviceInfo(IntPtr devicePtr, out GameInputDeviceInfo* info)
    {
        info = null;
        return devicePtr != IntPtr.Zero && new IGameInputDevice(devicePtr).GetDeviceInfo(out info) == S_OK && info != null;
    }

    /// <summary>Gets device info from a raw device pointer. Returns (supportedInputKind, displayName).</summary>
    public static (uint SupportedInput, string DisplayName) GetDeviceInfoFromPtr(IntPtr devicePtr) =>
        TryGetNativeDeviceInfo(devicePtr, out var info) ? (info->SupportedInput, PtrToUtf8(info->DisplayName)) : (0, string.Empty);

    /// <summary>Gets a stable device ID string from the device (for IInputDevice.DeviceId).</summary>
    public static string GetDeviceIdFromPtr(IntPtr devicePtr) =>
        TryGetNativeDeviceInfo(devicePtr, out var info) ? Convert.ToHexString(info->DeviceId.ToArray()) : string.Empty;

    /// <summary>Gets the full device info struct from a device pointer. Returns null if the device or GetDeviceInfo fails.</summary>
    public static DeviceInfo? GetFullDeviceInfo(IntPtr devicePtr)
    {
        if (!TryGetNativeDeviceInfo(devicePtr, out var info))
            return null;

        return new DeviceInfo
        {
            VendorId = info->VendorId,
            ProductId = info->ProductId,
            RevisionNumber = info->RevisionNumber,
            Usage = new GameInputUsage { Page = info->Usage.Page, Id = info->Usage.Id },
            HardwareVersion = ToVersion(info->HardwareVersion),
            FirmwareVersion = ToVersion(info->FirmwareVersion),
            DeviceId = info->DeviceId.ToArray(),
            DeviceRootId = info->DeviceRootId.ToArray(),
            DeviceFamily = (uint)info->DeviceFamily,
            SupportedInput = info->SupportedInput,
            SupportedRumbleMotors = info->SupportedRumbleMotors,
            SupportedSystemButtons = info->SupportedSystemButtons,
            ContainerId = info->ContainerId,
            DisplayName = PtrToUtf8(info->DisplayName),
            PnpPath = PtrToUtf8(info->PnpPath),
            HasKeyboardInfo = info->KeyboardInfo != IntPtr.Zero,
            HasMouseInfo = info->MouseInfo != IntPtr.Zero,
            HasSensorsInfo = info->SensorsInfo != IntPtr.Zero,
            HasControllerInfo = info->ControllerInfo != IntPtr.Zero,
            HasArcadeStickInfo = info->ArcadeStickInfo != IntPtr.Zero,
            HasFlightStickInfo = info->FlightStickInfo != IntPtr.Zero,
            HasGamepadInfo = info->GamepadInfo != IntPtr.Zero,
            HasRacingWheelInfo = info->RacingWheelInfo != IntPtr.Zero,
            ForceFeedbackMotorCount = info->ForceFeedbackMotorCount,
            HasForceFeedbackMotorInfo = info->ForceFeedbackMotorInfo != IntPtr.Zero,
            InputReportCount = info->InputReportCount,
            HasInputReportInfo = info->InputReportInfo != IntPtr.Zero,
            OutputReportCount = info->OutputReportCount,
            HasOutputReportInfo = info->OutputReportInfo != IntPtr.Zero
        };
    }

    private static GameInputVersion ToVersion(GameInputNativeVersion v) =>
        new() { Major = v.Major, Minor = v.Minor, Build = v.Build, Revision = v.Revision };

    /// <summary>Reads a null-terminated UTF-8 string from native memory (GameInputDeviceInfo strings are UTF-8 per Microsoft docs).</summary>
    private static string PtrToUtf8(IntPtr ptr) => Marshal.PtrToStringUTF8(ptr) ?? string.Empty;

    /// <summary>Plays a constant force feedback effect on a motor. Fire-and-forget; for granular control use CreateForceFeedbackEffectConstantRetain and wrap in ForceFeedbackEffect.</summary>
    /// <param name="devicePtr">Native device pointer.</param>
    /// <param name="motorIndex">Motor index 0–7.</param>
    /// <param name="durationMicroseconds">Sustain duration in microseconds.</param>
    /// <param name="intensity">Magnitude 0–1 (normal axis).</param>
    /// <returns>True if effect was started.</returns>
    public static bool PlayForceFeedbackConstant(IntPtr devicePtr, int motorIndex, ulong durationMicroseconds, float intensity)
    {
        IntPtr effectPtr = CreateForceFeedbackEffectConstantRetain(devicePtr, motorIndex, durationMicroseconds, intensity);
        if (effectPtr == IntPtr.Zero) return false;
        new IGameInputForceFeedbackEffect(effectPtr).SetState((int)Native.GameInputFeedbackEffectState.Running);

        // Microsoft does not document whether releasing an effect stops it, so keep it alive until it has finished playing.
        TimeSpan lifetime = TimeSpan.FromMilliseconds(Math.Min(durationMicroseconds / 1000 + 100, int.MaxValue));
        _ = Task.Delay(lifetime).ContinueWith(static (_, state) => Marshal.Release((IntPtr)state!), effectPtr, TaskScheduler.Default);
        return true;
    }

    /// <summary>Creates a constant force feedback effect and returns the effect pointer (caller must release or wrap in ForceFeedbackEffect). Effect is not started; call SetState(Running) or use the wrapper.</summary>
    public static IntPtr CreateForceFeedbackEffectConstantRetain(IntPtr devicePtr, int motorIndex, ulong durationMicroseconds, float intensity)
    {
        var envelope = new Native.GameInputForceFeedbackEnvelope
        {
            AttackDuration = 0,
            SustainDuration = durationMicroseconds,
            ReleaseDuration = 0,
            AttackGain = 1f,
            SustainGain = 1f,
            ReleaseGain = 0f,
            PlayCount = 1,
            RepeatDelay = 0
        };
        var magnitude = new Native.GameInputForceFeedbackMagnitude
        {
            LinearX = 0, LinearY = 0, LinearZ = 0,
            AngularX = 0, AngularY = 0, AngularZ = 0,
            Normal = Math.Clamp(intensity, 0f, 1f)
        };
        var p = new Native.GameInputForceFeedbackParamsUnion
        {
            Kind = (int)Native.GameInputForceFeedbackEffectKind.Constant,
            Constant = new Native.GameInputForceFeedbackConstantParams { Envelope = envelope, Magnitude = magnitude }
        };
        return CreateForceFeedbackEffectFromParams(devicePtr, motorIndex, ref p);
    }

    /// <summary>Creates a force feedback effect from full params (any kind). Caller must release or wrap in ForceFeedbackEffect.</summary>
    public static IntPtr CreateForceFeedbackEffectFromParams(IntPtr devicePtr, int motorIndex, ref Native.GameInputForceFeedbackParamsUnion paramsUnion)
    {
        if (devicePtr == IntPtr.Zero || motorIndex < 0 || motorIndex > 7)
            return IntPtr.Zero;
        try
        {
            var device = new IGameInputDevice(devicePtr);
            int hr = device.CreateForceFeedbackEffect((uint)motorIndex, in paramsUnion, out IntPtr effectPtr);
            if (hr != S_OK || effectPtr == IntPtr.Zero) return IntPtr.Zero;
            var effect = new IGameInputForceFeedbackEffect(effectPtr);
            effect.SetParams(in paramsUnion);
            return effectPtr;
        }
        catch
        {
            return IntPtr.Zero;
        }
    }

    /// <summary>Creates a force feedback effect from public constant params. Caller must release or wrap in ForceFeedbackEffect.</summary>
    public static IntPtr CreateForceFeedbackEffectFromConstant(IntPtr devicePtr, int motorIndex, in ForceFeedbackConstantParams p)
    {
        var union = ToNativeConstant(p);
        return CreateForceFeedbackEffectFromParams(devicePtr, motorIndex, ref union);
    }

    /// <summary>Creates a force feedback effect from public ramp params.</summary>
    public static IntPtr CreateForceFeedbackEffectFromRamp(IntPtr devicePtr, int motorIndex, in ForceFeedbackRampParams p)
    {
        var union = ToNativeRamp(p);
        return CreateForceFeedbackEffectFromParams(devicePtr, motorIndex, ref union);
    }

    /// <summary>Creates a force feedback effect from public periodic params (sine, square, triangle, sawtooth).</summary>
    public static IntPtr CreateForceFeedbackEffectFromPeriodic(IntPtr devicePtr, int motorIndex, ForceFeedbackEffectKind kind, in ForceFeedbackPeriodicParams p)
    {
        if (kind is < ForceFeedbackEffectKind.SineWave or > ForceFeedbackEffectKind.SawtoothDownWave)
            return IntPtr.Zero;
        var union = ToNativePeriodic(kind, p);
        return CreateForceFeedbackEffectFromParams(devicePtr, motorIndex, ref union);
    }

    /// <summary>Creates a force feedback effect from public condition params (spring, friction, damper, inertia).</summary>
    public static IntPtr CreateForceFeedbackEffectFromCondition(IntPtr devicePtr, int motorIndex, ForceFeedbackEffectKind kind, in ForceFeedbackConditionParams p)
    {
        if (kind is < ForceFeedbackEffectKind.Spring or > ForceFeedbackEffectKind.Inertia)
            return IntPtr.Zero;
        var union = ToNativeCondition(kind, p);
        return CreateForceFeedbackEffectFromParams(devicePtr, motorIndex, ref union);
    }

    private static Native.GameInputForceFeedbackParamsUnion ToNativeConstant(in ForceFeedbackConstantParams p)
    {
        return new Native.GameInputForceFeedbackParamsUnion
        {
            Kind = (int)Native.GameInputForceFeedbackEffectKind.Constant,
            Constant = new Native.GameInputForceFeedbackConstantParams
            {
                Envelope = ToNativeEnvelope(p.Envelope),
                Magnitude = ToNativeMagnitude(p.Magnitude)
            }
        };
    }

    private static Native.GameInputForceFeedbackParamsUnion ToNativeRamp(in ForceFeedbackRampParams p)
    {
        return new Native.GameInputForceFeedbackParamsUnion
        {
            Kind = (int)Native.GameInputForceFeedbackEffectKind.Ramp,
            Ramp = new Native.GameInputForceFeedbackRampParams
            {
                Envelope = ToNativeEnvelope(p.Envelope),
                StartMagnitude = ToNativeMagnitude(p.StartMagnitude),
                EndMagnitude = ToNativeMagnitude(p.EndMagnitude)
            }
        };
    }

    private static Native.GameInputForceFeedbackParamsUnion ToNativePeriodic(ForceFeedbackEffectKind kind, in ForceFeedbackPeriodicParams p)
    {
        return new Native.GameInputForceFeedbackParamsUnion
        {
            Kind = (int)kind,
            Periodic = new Native.GameInputForceFeedbackPeriodicParams
            {
                Envelope = ToNativeEnvelope(p.Envelope),
                Magnitude = ToNativeMagnitude(p.Magnitude),
                Frequency = p.Frequency,
                Phase = p.Phase,
                Bias = p.Bias
            }
        };
    }

    private static Native.GameInputForceFeedbackParamsUnion ToNativeCondition(ForceFeedbackEffectKind kind, in ForceFeedbackConditionParams p)
    {
        return new Native.GameInputForceFeedbackParamsUnion
        {
            Kind = (int)kind,
            Condition = new Native.GameInputForceFeedbackConditionParams
            {
                Magnitude = ToNativeMagnitude(p.Magnitude),
                PositiveCoefficient = p.PositiveCoefficient,
                NegativeCoefficient = p.NegativeCoefficient,
                MaxPositiveMagnitude = p.MaxPositiveMagnitude,
                MaxNegativeMagnitude = p.MaxNegativeMagnitude,
                DeadZone = p.DeadZone,
                Bias = p.Bias
            }
        };
    }

    private static Native.GameInputForceFeedbackEnvelope ToNativeEnvelope(ForceFeedbackEnvelope e)
    {
        return new Native.GameInputForceFeedbackEnvelope
        {
            AttackDuration = e.AttackDuration,
            SustainDuration = e.SustainDuration,
            ReleaseDuration = e.ReleaseDuration,
            AttackGain = e.AttackGain,
            SustainGain = e.SustainGain,
            ReleaseGain = e.ReleaseGain,
            PlayCount = e.PlayCount,
            RepeatDelay = e.RepeatDelay
        };
    }

    private static Native.GameInputForceFeedbackMagnitude ToNativeMagnitude(ForceFeedbackMagnitude m)
    {
        return new Native.GameInputForceFeedbackMagnitude
        {
            LinearX = m.LinearX, LinearY = m.LinearY, LinearZ = m.LinearZ,
            AngularX = m.AngularX, AngularY = m.AngularY, AngularZ = m.AngularZ,
            Normal = m.Normal
        };
    }

    /// <summary>Gets the current state of a force feedback effect (Stopped=0, Running=1, Paused=2).</summary>
    public static int GetForceFeedbackEffectState(IntPtr effectPtr)
    {
        if (effectPtr == IntPtr.Zero) return (int)Native.GameInputFeedbackEffectState.Stopped;
        try
        {
            var effect = new IGameInputForceFeedbackEffect(effectPtr);
            return effect.GetState();
        }
        catch { return (int)Native.GameInputFeedbackEffectState.Stopped; }
    }

    /// <summary>Sets the state of a force feedback effect (Stopped, Running, Paused).</summary>
    public static void SetForceFeedbackEffectState(IntPtr effectPtr, int state)
    {
        if (effectPtr == IntPtr.Zero) return;
        try
        {
            var effect = new IGameInputForceFeedbackEffect(effectPtr);
            effect.SetState(state);
        }
        catch { /* ignore */ }
    }

    /// <summary>Gets the gain of a force feedback effect (0–1).</summary>
    public static float GetForceFeedbackEffectGain(IntPtr effectPtr)
    {
        if (effectPtr == IntPtr.Zero) return 0f;
        try
        {
            var effect = new IGameInputForceFeedbackEffect(effectPtr);
            return effect.GetGain();
        }
        catch { return 0f; }
    }

    /// <summary>Sets the gain of a force feedback effect (0–1).</summary>
    public static void SetForceFeedbackEffectGain(IntPtr effectPtr, float gain)
    {
        if (effectPtr == IntPtr.Zero) return;
        try
        {
            var effect = new IGameInputForceFeedbackEffect(effectPtr);
            effect.SetGain(Math.Clamp(gain, 0f, 1f));
        }
        catch { /* ignore */ }
    }

    /// <summary>Gets the motor index (0–7) for a force feedback effect.</summary>
    public static uint GetForceFeedbackEffectMotorIndex(IntPtr effectPtr)
    {
        if (effectPtr == IntPtr.Zero) return 0;
        try
        {
            var effect = new IGameInputForceFeedbackEffect(effectPtr);
            return effect.GetMotorIndex();
        }
        catch { return 0; }
    }

    /// <summary>Releases a force feedback effect pointer from CreateForceFeedbackEffectConstantRetain.</summary>
    public static void ReleaseForceFeedbackEffect(IntPtr effectPtr)
    {
        if (effectPtr != IntPtr.Zero)
            Marshal.Release(effectPtr);
    }

    /// <summary>Sets simple rumble on a device. Left/right in [0,1].</summary>
    public static void SetRumble(IntPtr devicePtr, float lowFrequency, float highFrequency, float leftTrigger = 0f, float rightTrigger = 0f)
    {
        if (devicePtr == IntPtr.Zero)
            return;
        try
        {
            var device = new IGameInputDevice(devicePtr);
            var rumble = new GameInputRumbleParams
            {
                LowFrequency = Math.Clamp(lowFrequency, 0f, 1f),
                HighFrequency = Math.Clamp(highFrequency, 0f, 1f),
                LeftTrigger = Math.Clamp(leftTrigger, 0f, 1f),
                RightTrigger = Math.Clamp(rightTrigger, 0f, 1f)
            };
            device.SetRumbleState(rumble);
        }
        catch { /* ignore */ }
    }

    /// <summary>Releases a device pointer obtained from EnumerateDevices.</summary>
    public static void ReleaseDevice(IntPtr devicePtr)
    {
        if (devicePtr != IntPtr.Zero)
            Marshal.Release(devicePtr);
    }

    /// <summary>Gets the current timestamp in microseconds (from IGameInput).</summary>
    public static ulong GetCurrentTimestamp(IGameInput gameInput)
    {
        if (gameInput == null) return 0;
        try { return gameInput.GetCurrentTimestamp(); }
        catch { return 0; }
    }

    private static bool IsDeviceIdAllZero(byte[] deviceIdBytes)
    {
        for (int i = 0; i < Native.AppLocalDeviceId.Size && i < deviceIdBytes.Length; i++)
            if (deviceIdBytes[i] != 0) return false;
        return true;
    }

    /// <summary>Finds a device by its app-local ID. Caller must release the returned pointer or wrap in a device. Rejects all-zero device IDs. See docs/SECURITY.md.</summary>
    public static IntPtr FindDeviceFromId(IGameInput gameInput, byte[] deviceIdBytes)
    {
        if (gameInput == null || deviceIdBytes == null || deviceIdBytes.Length < Native.AppLocalDeviceId.Size)
            return IntPtr.Zero;
        if (IsDeviceIdAllZero(deviceIdBytes))
            return IntPtr.Zero;
        try
        {
            var id = Native.AppLocalDeviceId.FromBytes(deviceIdBytes);
            int hr = gameInput.FindDeviceFromId(in id, out IntPtr device);
            if (hr != S_OK || device == IntPtr.Zero) return IntPtr.Zero;
            return device;
        }
        catch { return IntPtr.Zero; }
    }

    /// <summary>Finds a device by platform string. Caller must release the returned pointer or wrap in a device.</summary>
    /// <remarks>Platform string length is capped at 2048 characters to reduce native API abuse; longer strings return IntPtr.Zero. See docs/SECURITY.md.</remarks>
    public static IntPtr FindDeviceFromPlatformString(IGameInput gameInput, string platformString)
    {
        if (gameInput == null || string.IsNullOrEmpty(platformString))
            return IntPtr.Zero;
        if (platformString.Length > MaxPlatformStringLength)
            return IntPtr.Zero;
        try
        {
            int hr = gameInput.FindDeviceFromPlatformString(platformString, out IntPtr device);
            if (hr != S_OK || device == IntPtr.Zero) return IntPtr.Zero;
            return device;
        }
        catch { return IntPtr.Zero; }
    }

    /// <summary>Sets the input focus policy (Default, Background, Exclusive).</summary>
    public static void SetFocusPolicy(IGameInput gameInput, uint policy)
    {
        if (gameInput == null) return;
        try { gameInput.SetFocusPolicy(policy); }
        catch { /* ignore */ }
    }

    /// <summary>Gets device status flags (e.g. GameInputDeviceConnected).</summary>
    public static uint GetDeviceStatus(IntPtr devicePtr)
    {
        if (devicePtr == IntPtr.Zero) return 0;
        try
        {
            var device = new IGameInputDevice(devicePtr);
            return device.GetDeviceStatus();
        }
        catch { return 0; }
    }

    /// <summary>Gets haptic info. Returns an empty struct if the device has none (or not yet).</summary>
    public static HapticInfo GetHapticInfo(IntPtr devicePtr)
    {
        if (devicePtr == IntPtr.Zero || new IGameInputDevice(devicePtr).GetHapticInfo(out var native) != S_OK)
            return default;
        ReadOnlySpan<Guid> locations = native.Locations;
        string audioEndpointId = new string(new ReadOnlySpan<char>(native.AudioEndpointId, GameInputHapticInfo.MaxAudioEndpointIdSize)).Split('\0')[0];
        return new HapticInfo
        {
            LocationCount = native.LocationCount,
            LocationIds = locations[..(int)Math.Min(native.LocationCount, GameInputHapticInfo.MaxLocations)].ToArray(),
            AudioEndpointId = audioEndpointId.Length != 0 ? audioEndpointId : null
        };
    }

    /// <summary>Sets the master gain for a force feedback motor (0–1).</summary>
    public static void SetForceFeedbackMotorGain(IntPtr devicePtr, uint motorIndex, float gain)
    {
        if (devicePtr == IntPtr.Zero || motorIndex > 7) return;
        try
        {
            var device = new IGameInputDevice(devicePtr);
            device.SetForceFeedbackMotorGain(motorIndex, Math.Clamp(gain, 0f, 1f));
        }
        catch { /* ignore */ }
    }

    /// <summary>Returns whether the force feedback motor is powered on.</summary>
    public static bool IsForceFeedbackMotorPoweredOn(IntPtr devicePtr, uint motorIndex)
    {
        if (devicePtr == IntPtr.Zero || motorIndex > 7) return false;
        try
        {
            var device = new IGameInputDevice(devicePtr);
            return device.IsForceFeedbackMotorPoweredOn(motorIndex);
        }
        catch { return false; }
    }

    /// <summary>Gets the number of extra axes for an input kind. Returns 0 on failure.</summary>
    public static uint GetExtraAxisCount(IntPtr devicePtr, uint inputKind)
    {
        if (devicePtr == IntPtr.Zero) return 0;
        try
        {
            var device = new IGameInputDevice(devicePtr);
            return device.GetExtraAxisCount(inputKind, out uint count) == S_OK ? count : 0;
        }
        catch { return 0; }
    }

    /// <summary>Gets the number of extra buttons for an input kind. Returns 0 on failure.</summary>
    public static uint GetExtraButtonCount(IntPtr devicePtr, uint inputKind)
    {
        if (devicePtr == IntPtr.Zero) return 0;
        try
        {
            var device = new IGameInputDevice(devicePtr);
            return device.GetExtraButtonCount(inputKind, out uint count) == S_OK ? count : 0;
        }
        catch { return 0; }
    }

    /// <summary>Gets the extra axis indexes for an input kind. Returns array (may be empty).</summary>
    /// <remarks>Count from native is capped at 1024 to prevent DoS from buggy or malicious drivers. See docs/SECURITY.md.</remarks>
    public static uint[] GetExtraAxisIndexes(IntPtr devicePtr, uint inputKind)
    {
        if (devicePtr == IntPtr.Zero) return Array.Empty<uint>();
        try
        {
            var device = new IGameInputDevice(devicePtr);
            if (device.GetExtraAxisCount(inputKind, out uint count) != S_OK || count == 0)
                return Array.Empty<uint>();
            count = (uint)Math.Min(count, MaxExtraAxisOrButtonCount);
            var native = new byte[count];  // uint8_t per index
            fixed (byte* ptr = native)
            {
                if (device.GetExtraAxisIndexes(inputKind, count, (IntPtr)ptr) != S_OK)
                    return Array.Empty<uint>();
            }
            return Array.ConvertAll(native, static index => (uint)index);
        }
        catch { return Array.Empty<uint>(); }
    }

    /// <summary>Gets the extra button indexes for an input kind. Returns array (may be empty).</summary>
    /// <remarks>Count from native is capped at 1024 to prevent DoS from buggy or malicious drivers. See docs/SECURITY.md.</remarks>
    public static uint[] GetExtraButtonIndexes(IntPtr devicePtr, uint inputKind)
    {
        if (devicePtr == IntPtr.Zero) return Array.Empty<uint>();
        try
        {
            var device = new IGameInputDevice(devicePtr);
            if (device.GetExtraButtonCount(inputKind, out uint count) != S_OK || count == 0)
                return Array.Empty<uint>();
            count = (uint)Math.Min(count, MaxExtraAxisOrButtonCount);
            var native = new byte[count];  // uint8_t per index
            fixed (byte* ptr = native)
            {
                if (device.GetExtraButtonIndexes(inputKind, count, (IntPtr)ptr) != S_OK)
                    return Array.Empty<uint>();
            }
            return Array.ConvertAll(native, static index => (uint)index);
        }
        catch { return Array.Empty<uint>(); }
    }

    /// <summary>DirectInput escape: send a command to the device. Returns (success, bytesWritten).</summary>
    /// <remarks>Buffer sizes are capped at 64 KB per buffer; larger buffers return (false, 0). See docs/SECURITY.md.</remarks>
    public static (bool Success, uint BytesWritten) DirectInputEscape(IntPtr devicePtr, uint command, byte[]? bufferIn, byte[]? bufferOut)
    {
        if (devicePtr == IntPtr.Zero) return (false, 0);
        if (bufferIn != null && bufferIn.Length > MaxDirectInputEscapeBufferSize) return (false, 0);
        if (bufferOut != null && bufferOut.Length > MaxDirectInputEscapeBufferSize) return (false, 0);
        try
        {
            var device = new IGameInputDevice(devicePtr);
            uint inSize = (uint)(bufferIn?.Length ?? 0);
            uint outSize = (uint)(bufferOut?.Length ?? 0);
            IntPtr pIn = IntPtr.Zero, pOut = IntPtr.Zero;
            if (bufferIn != null && bufferIn.Length > 0)
            {
                pIn = Marshal.AllocHGlobal(bufferIn.Length);
                Marshal.Copy(bufferIn, 0, pIn, bufferIn.Length);
            }
            if (bufferOut != null && bufferOut.Length > 0)
                pOut = Marshal.AllocHGlobal(bufferOut.Length);
            try
            {
                int hr = device.DirectInputEscape(command, pIn, inSize, pOut, outSize, out uint written);
                if (pOut != IntPtr.Zero && bufferOut != null && written > 0)
                    Marshal.Copy(pOut, bufferOut, 0, (int)Math.Min(written, bufferOut.Length));
                return (hr == S_OK, written);
            }
            finally
            {
                if (pIn != IntPtr.Zero) Marshal.FreeHGlobal(pIn);
                if (pOut != IntPtr.Zero) Marshal.FreeHGlobal(pOut);
            }
        }
        catch { return (false, 0); }
    }

    /// <summary>Creates an input mapper for the device. Prefer wrapping in <see cref="Abstractions.InputMapper"/> and disposing when done.</summary>
    public static IntPtr CreateInputMapper(IntPtr devicePtr)
    {
        if (devicePtr == IntPtr.Zero) return IntPtr.Zero;
        try
        {
            var device = new IGameInputDevice(devicePtr);
            if (device.CreateInputMapper(out IntPtr mapper) != S_OK || mapper == IntPtr.Zero) return IntPtr.Zero;
            return mapper;
        }
        catch { return IntPtr.Zero; }
    }

    /// <summary>Gets gamepad axis mapping. Used by <see cref="Abstractions.InputMapper"/>.</summary>
    public static bool TryGetGamepadAxisMappingInfo(IntPtr mapperPtr, int element, out Native.GameInputAxisMapping mapping)
    {
        mapping = default;
        return mapperPtr != IntPtr.Zero && new IGameInputMapper(mapperPtr).GetGamepadAxisMappingInfo(element, out mapping);
    }

    /// <summary>Gets gamepad button mapping. Used by <see cref="Abstractions.InputMapper"/>.</summary>
    public static bool TryGetGamepadButtonMappingInfo(IntPtr mapperPtr, int element, out Native.GameInputButtonMapping mapping)
    {
        mapping = default;
        return mapperPtr != IntPtr.Zero && new IGameInputMapper(mapperPtr).GetGamepadButtonMappingInfo(element, out mapping);
    }

    /// <summary>Gets flight stick axis mapping. Used by <see cref="Abstractions.InputMapper"/>.</summary>
    public static bool TryGetFlightStickAxisMappingInfo(IntPtr mapperPtr, int element, out Native.GameInputAxisMapping mapping)
    {
        mapping = default;
        return mapperPtr != IntPtr.Zero && new IGameInputMapper(mapperPtr).GetFlightStickAxisMappingInfo(element, out mapping);
    }

    /// <summary>Gets flight stick button mapping. Used by <see cref="Abstractions.InputMapper"/>.</summary>
    public static bool TryGetFlightStickButtonMappingInfo(IntPtr mapperPtr, int element, out Native.GameInputButtonMapping mapping)
    {
        mapping = default;
        return mapperPtr != IntPtr.Zero && new IGameInputMapper(mapperPtr).GetFlightStickButtonMappingInfo(element, out mapping);
    }

    /// <summary>Gets racing wheel axis mapping. Used by <see cref="Abstractions.InputMapper"/>.</summary>
    public static bool TryGetRacingWheelAxisMappingInfo(IntPtr mapperPtr, int element, out Native.GameInputAxisMapping mapping)
    {
        mapping = default;
        return mapperPtr != IntPtr.Zero && new IGameInputMapper(mapperPtr).GetRacingWheelAxisMappingInfo(element, out mapping);
    }

    /// <summary>Gets racing wheel button mapping. Used by <see cref="Abstractions.InputMapper"/>.</summary>
    public static bool TryGetRacingWheelButtonMappingInfo(IntPtr mapperPtr, int element, out Native.GameInputButtonMapping mapping)
    {
        mapping = default;
        return mapperPtr != IntPtr.Zero && new IGameInputMapper(mapperPtr).GetRacingWheelButtonMappingInfo(element, out mapping);
    }

    /// <summary>Gets arcade stick button mapping. Used by <see cref="Abstractions.InputMapper"/>.</summary>
    public static bool TryGetArcadeStickButtonMappingInfo(IntPtr mapperPtr, int element, out Native.GameInputButtonMapping mapping)
    {
        mapping = default;
        return mapperPtr != IntPtr.Zero && new IGameInputMapper(mapperPtr).GetArcadeStickButtonMappingInfo(element, out mapping);
    }

    /// <summary>Creates a raw device report. Caller must Marshal.Release the returned pointer when done.</summary>
    public static IntPtr CreateRawDeviceReport(IntPtr devicePtr, uint reportId, int reportKind)
    {
        if (devicePtr == IntPtr.Zero) return IntPtr.Zero;
        try
        {
            var device = new IGameInputDevice(devicePtr);
            if (device.CreateRawDeviceReport(reportId, reportKind, out IntPtr report) != S_OK || report == IntPtr.Zero) return IntPtr.Zero;
            return report;
        }
        catch { return IntPtr.Zero; }
    }

    /// <summary>Sends a raw device output report.</summary>
    public static bool SendRawDeviceOutput(IntPtr devicePtr, IntPtr reportPtr)
    {
        if (devicePtr == IntPtr.Zero || reportPtr == IntPtr.Zero) return false;
        try
        {
            var device = new IGameInputDevice(devicePtr);
            return device.SendRawDeviceOutput(reportPtr) == S_OK;
        }
        catch { return false; }
    }

    /// <summary>Creates an aggregate device. Returns the new device ID; caller can FindDeviceFromId to get the device.</summary>
    public static bool CreateAggregateDevice(IGameInput gameInput, uint inputKind, out byte[] deviceIdOut)
    {
        deviceIdOut = Array.Empty<byte>();
        if (gameInput == null) return false;
        try
        {
            int hr = gameInput.CreateAggregateDevice(inputKind, out Native.AppLocalDeviceId id);
            if (hr != S_OK) return false;
            deviceIdOut = id.ToArray();
            return true;
        }
        catch { return false; }
    }

    /// <summary>Disables an aggregate device by ID. Rejects all-zero device IDs. See docs/SECURITY.md.</summary>
    public static bool DisableAggregateDevice(IGameInput gameInput, byte[] deviceIdBytes)
    {
        if (gameInput == null || deviceIdBytes == null || deviceIdBytes.Length < Native.AppLocalDeviceId.Size)
            return false;
        if (IsDeviceIdAllZero(deviceIdBytes))
            return false;
        try
        {
            var id = Native.AppLocalDeviceId.FromBytes(deviceIdBytes);
            return gameInput.DisableAggregateDevice(in id) == S_OK;
        }
        catch { return false; }
    }

    /// <summary>Gets the next reading after a reference reading. Caller must release the returned reading.</summary>
    /// <param name="gameInput">IGameInput instance.</param>
    /// <param name="referenceReading">Reading to start from.</param>
    /// <param name="inputKind">Input kinds the reading must contain.</param>
    /// <param name="devicePtr">Device to read, or zero for any device.</param>
    /// <param name="referenceTooOld">True if the reference is no longer in GameInput's history, so this reference will never have a next reading.</param>
    public static IntPtr GetNextReading(IGameInput gameInput, IntPtr referenceReading, uint inputKind, IntPtr devicePtr, out bool referenceTooOld)
    {
        int hr = gameInput.GetNextReading(referenceReading, inputKind, devicePtr, out IntPtr reading);
        referenceTooOld = hr == GameInputNative.GAMEINPUT_E_REFERENCE_READING_TOO_OLD;
        return hr == S_OK ? reading : IntPtr.Zero;
    }

    /// <summary>Gets the previous reading before a reference reading. Caller must release the returned reading.</summary>
    public static IntPtr GetPreviousReading(IGameInput gameInput, IntPtr referenceReading, uint inputKind, IntPtr devicePtr)
    {
        if (gameInput == null) return IntPtr.Zero;
        try
        {
            int hr = gameInput.GetPreviousReading(referenceReading, inputKind, devicePtr, out IntPtr reading);
            if (hr != S_OK || reading == IntPtr.Zero) return IntPtr.Zero;
            return reading;
        }
        catch { return IntPtr.Zero; }
    }

    /// <summary>Gets the timestamp of a reading (microseconds).</summary>
    public static ulong GetReadingTimestamp(IntPtr readingPtr)
    {
        if (readingPtr == IntPtr.Zero) return 0;
        try
        {
            var reading = new IGameInputReading(readingPtr);
            return reading.GetTimestamp();
        }
        catch { return 0; }
    }

    /// <summary>Gets the input kind of a reading.</summary>
    public static uint GetReadingInputKind(IntPtr readingPtr)
    {
        if (readingPtr == IntPtr.Zero) return 0;
        try
        {
            var reading = new IGameInputReading(readingPtr);
            return reading.GetInputKind();
        }
        catch { return 0; }
    }

    /// <summary>Gets the device pointer from a reading. Caller must Marshal.Release the returned pointer when done.</summary>
    public static IntPtr GetDeviceFromReading(IntPtr readingPtr)
    {
        if (readingPtr == IntPtr.Zero) return IntPtr.Zero;
        try
        {
            var reading = new IGameInputReading(readingPtr);
            reading.GetDevice(out IntPtr device);
            return device;
        }
        catch { return IntPtr.Zero; }
    }

    /// <summary>Gets the number of controller axes in the reading.</summary>
    public static uint GetControllerAxisCount(IntPtr readingPtr)
    {
        if (readingPtr == IntPtr.Zero) return 0;
        try
        {
            var reading = new IGameInputReading(readingPtr);
            return reading.GetControllerAxisCount();
        }
        catch { return 0; }
    }

    /// <summary>Gets controller axis state (floats). Returns number of values written.</summary>
    public static uint GetControllerAxisState(IntPtr readingPtr, float[] buffer)
    {
        if (readingPtr == IntPtr.Zero || buffer == null || buffer.Length == 0) return 0;
        try
        {
            var reading = new IGameInputReading(readingPtr);
            uint count = reading.GetControllerAxisCount();
            if (count == 0) return 0;
            int toCopy = (int)Math.Min(count, (uint)buffer.Length);
            fixed (float* ptr = buffer)
                return Math.Min(reading.GetControllerAxisState((uint)toCopy, (IntPtr)ptr), (uint)toCopy);
        }
        catch { return 0; }
    }

    /// <summary>Gets the number of controller buttons in the reading.</summary>
    public static uint GetControllerButtonCount(IntPtr readingPtr)
    {
        if (readingPtr == IntPtr.Zero) return 0;
        try
        {
            var reading = new IGameInputReading(readingPtr);
            return reading.GetControllerButtonCount();
        }
        catch { return 0; }
    }

    /// <summary>Gets controller button state (1 = pressed, 0 = released). Returns number of values written.</summary>
    public static uint GetControllerButtonState(IntPtr readingPtr, uint[] buffer)
    {
        if (readingPtr == IntPtr.Zero || buffer == null || buffer.Length == 0) return 0;
        try
        {
            var reading = new IGameInputReading(readingPtr);
            uint count = reading.GetControllerButtonCount();
            if (count == 0) return 0;
            int toCopy = (int)Math.Min(count, (uint)buffer.Length);
            var native = new byte[toCopy];  // C++ bool per button
            fixed (byte* ptr = native)
            {
                uint written = Math.Min(reading.GetControllerButtonState((uint)toCopy, (IntPtr)ptr), (uint)toCopy);
                for (int i = 0; i < written; i++)
                    buffer[i] = native[i] != 0 ? 1u : 0u;
                return written;
            }
        }
        catch { return 0; }
    }

    /// <summary>Gets the number of controller switches in the reading.</summary>
    public static uint GetControllerSwitchCount(IntPtr readingPtr)
    {
        if (readingPtr == IntPtr.Zero) return 0;
        try
        {
            var reading = new IGameInputReading(readingPtr);
            return reading.GetControllerSwitchCount();
        }
        catch { return 0; }
    }

    /// <summary>Gets controller switch state (positions as int). Returns number of values written.</summary>
    public static uint GetControllerSwitchState(IntPtr readingPtr, int[] buffer)
    {
        if (readingPtr == IntPtr.Zero || buffer == null || buffer.Length == 0) return 0;
        try
        {
            var reading = new IGameInputReading(readingPtr);
            uint count = reading.GetControllerSwitchCount();
            if (count == 0) return 0;
            int toCopy = (int)Math.Min(count, (uint)buffer.Length);
            fixed (int* ptr = buffer)
                return Math.Min(reading.GetControllerSwitchState((uint)toCopy, (IntPtr)ptr), (uint)toCopy);
        }
        catch { return 0; }
    }

    /// <summary>Gets the raw report for the reading. The caller owns the returned pointer and must release it (or wrap it in <see cref="RawDeviceReport"/>).</summary>
    public static bool GetRawReportFromReading(IntPtr readingPtr, out IntPtr reportPtr)
    {
        reportPtr = IntPtr.Zero;
        if (readingPtr == IntPtr.Zero) return false;
        try
        {
            var reading = new IGameInputReading(readingPtr);
            return reading.GetRawReport(out reportPtr) && reportPtr != IntPtr.Zero;
        }
        catch { return false; }
    }

    /// <summary>Gets the most recent reading of an input kind. Caller must call ReleaseReading when done.</summary>
    /// <param name="gameInput">IGameInput instance.</param>
    /// <param name="devicePtr">Device to read, or zero for any device.</param>
    /// <param name="inputKind">Input kinds the reading must contain.</param>
    public static IntPtr GetCurrentReading(IGameInput gameInput, IntPtr devicePtr, uint inputKind) =>
        gameInput.GetCurrentReading(inputKind, devicePtr, out IntPtr reading) == S_OK ? reading : IntPtr.Zero;

    /// <summary>Releases a reading pointer from GetCurrentReading.</summary>
    public static void ReleaseReading(IntPtr readingPtr)
    {
        if (readingPtr != IntPtr.Zero)
            Marshal.Release(readingPtr);
    }

    /// <summary>Gets gamepad state from a reading. Returns false if reading is null or not gamepad.</summary>
    public static bool GetGamepadStateFromReading(IntPtr readingPtr, out Native.GameInputGamepadState state)
    {
        state = default;
        if (readingPtr == IntPtr.Zero)
            return false;
        try
        {
            var reading = new IGameInputReading(readingPtr);
            return reading.GetGamepadState(out state);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Gets mouse state from a reading. Returns false if reading is null or not mouse.</summary>
    public static bool GetMouseStateFromReading(IntPtr readingPtr, out Native.GameInputMouseState state)
    {
        state = default;
        if (readingPtr == IntPtr.Zero)
            return false;
        try
        {
            var reading = new IGameInputReading(readingPtr);
            return reading.GetMouseState(out state);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Gets key count from a reading. Returns 0 if not keyboard.</summary>
    public static uint GetKeyCountFromReading(IntPtr readingPtr)
    {
        if (readingPtr == IntPtr.Zero)
            return 0;
        try
        {
            var reading = new IGameInputReading(readingPtr);
            return reading.GetKeyCount();
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>Gets key state from a reading. buffer must be at least keyCount * sizeof(GameInputKeyState).</summary>
    public static uint GetKeyStateFromReading(IntPtr readingPtr, Native.GameInputKeyState[] buffer)
    {
        if (readingPtr == IntPtr.Zero || buffer == null || buffer.Length == 0)
            return 0;
        try
        {
            var reading = new IGameInputReading(readingPtr);
            uint count = reading.GetKeyCount();
            if (count == 0)
                return 0;
            fixed (Native.GameInputKeyState* ptr = buffer)
                return Math.Min(reading.GetKeyState((uint)buffer.Length, (IntPtr)ptr), (uint)buffer.Length);
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>Gets sensors (motion) state from a reading. Returns false if reading is null or not sensors.</summary>
    public static bool GetSensorsStateFromReading(IntPtr readingPtr, out Native.GameInputSensorsState state)
    {
        state = default;
        if (readingPtr == IntPtr.Zero) return false;
        try
        {
            var reading = new IGameInputReading(readingPtr);
            return reading.GetSensorsState(out state);
        }
        catch { return false; }
    }

    /// <summary>Gets arcade stick state from a reading.</summary>
    public static bool GetArcadeStickStateFromReading(IntPtr readingPtr, out Native.GameInputArcadeStickState state)
    {
        state = default;
        if (readingPtr == IntPtr.Zero) return false;
        try
        {
            var reading = new IGameInputReading(readingPtr);
            return reading.GetArcadeStickState(out state);
        }
        catch { return false; }
    }

    /// <summary>Gets flight stick state from a reading.</summary>
    public static bool GetFlightStickStateFromReading(IntPtr readingPtr, out Native.GameInputFlightStickState state)
    {
        state = default;
        if (readingPtr == IntPtr.Zero) return false;
        try
        {
            var reading = new IGameInputReading(readingPtr);
            return reading.GetFlightStickState(out state);
        }
        catch { return false; }
    }

    /// <summary>Gets racing wheel state from a reading.</summary>
    public static bool GetRacingWheelStateFromReading(IntPtr readingPtr, out Native.GameInputRacingWheelState state)
    {
        state = default;
        if (readingPtr == IntPtr.Zero) return false;
        try
        {
            var reading = new IGameInputReading(readingPtr);
            return reading.GetRacingWheelState(out state);
        }
        catch { return false; }
    }
}
