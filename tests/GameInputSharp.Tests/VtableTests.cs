// Pins the vtable slot of every native method that the wrapper can call. A wrong slot calls another method with the wrong
// arguments, which usually crashes the process. The fake interfaces here only record which slot was called.

using System.Reflection;
using System.Runtime.InteropServices;
using GameInputSharp.Core.Native;
using Xunit;

namespace GameInputSharp.Tests;

[Trait("Category", "CI")]
public unsafe class VtableTests
{
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate nint Slot(nint self);

    /// <param name="headerOrder">The methods in the order of Microsoft's GameInput.h (3.4.218, namespace GameInput::v3), without the three of IUnknown.</param>
    /// <param name="calls">One call for every method of the wrapper type.</param>
    private static void AssertSlots<TInterface>(string headerOrder, Dictionary<string, Action<IntPtr>> calls)
    {
        if (IntPtr.Size != 8) return;  // the slots ignore their arguments, which only works if the caller cleans up the stack
        Assert.Equal(
            typeof(TInterface).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).Select(m => m.Name).Except(["Dispose"]).Order(),
            calls.Keys.Order());

        string[] methods = headerOrder.Split(' ');
        string? called = null;
        var slots = Array.ConvertAll(methods, name => new Slot(_ => { called = name; return 0; }));
        var pointers = new void*[slots.Length];
        for (int i = 0; i < slots.Length; i++)
            pointers[i] = (void*)Marshal.GetFunctionPointerForDelegate(slots[i]);
        var fake = new FakeObject(Guid.Empty, pointers);
        foreach (var (name, call) in calls)
        {
            called = null;
            call(fake.Ptr);
            Assert.Equal(name, called);
        }
        GC.KeepAlive(slots);
    }

    [Fact]
    public void IGameInput_Slots()
    {
        static Action<IntPtr> On(Action<IGameInput> call) => p => { using var gameInput = new IGameInput(p); call(gameInput); };
        AssertSlots<IGameInput>(
            "GetCurrentTimestamp GetCurrentReading GetNextReading GetPreviousReading RegisterReadingCallback RegisterDeviceCallback RegisterSystemButtonCallback "
            + "RegisterKeyboardLayoutCallback StopCallback UnregisterCallback CreateDispatcher FindDeviceFromId FindDeviceFromPlatformString SetFocusPolicy "
            + "CreateAggregateDevice DisableAggregateDevice", new()
            {
                ["GetCurrentTimestamp"] = On(g => g.GetCurrentTimestamp()),
                ["GetCurrentReading"] = On(g => g.GetCurrentReading(0, 0, out _)),
                ["GetNextReading"] = On(g => g.GetNextReading(0, 0, 0, out _)),
                ["GetPreviousReading"] = On(g => g.GetPreviousReading(0, 0, 0, out _)),
                ["RegisterReadingCallback"] = On(g => g.RegisterReadingCallback(0, 0, 0, null, out _)),
                ["RegisterDeviceCallback"] = On(g => g.RegisterDeviceCallback(0, 0, 0, 0, 0, null, out _)),
                ["RegisterSystemButtonCallback"] = On(g => g.RegisterSystemButtonCallback(0, 0, 0, null, out _)),
                ["RegisterKeyboardLayoutCallback"] = On(g => g.RegisterKeyboardLayoutCallback(0, 0, null, out _)),
                ["StopCallback"] = On(g => g.StopCallback(0)),
                ["UnregisterCallback"] = On(g => g.UnregisterCallback(0)),
                ["CreateDispatcher"] = On(g => g.CreateDispatcher(out _)),
                ["FindDeviceFromId"] = On(g => g.FindDeviceFromId(default, out _)),
                ["FindDeviceFromPlatformString"] = On(g => g.FindDeviceFromPlatformString("", out _)),
                ["SetFocusPolicy"] = On(g => g.SetFocusPolicy(0)),
                ["CreateAggregateDevice"] = On(g => g.CreateAggregateDevice(0, out _)),
                ["DisableAggregateDevice"] = On(g => g.DisableAggregateDevice(default)),
            });
    }

    [Fact]
    public void IGameInputDevice_Slots() => AssertSlots<IGameInputDevice>(
        "GetDeviceInfo GetHapticInfo GetDeviceStatus CreateForceFeedbackEffect IsForceFeedbackMotorPoweredOn SetForceFeedbackMotorGain SetRumbleState "
        + "DirectInputEscape CreateInputMapper GetExtraAxisCount GetExtraButtonCount GetExtraAxisIndexes GetExtraButtonIndexes CreateRawDeviceReport SendRawDeviceOutput", new()
        {
            ["GetDeviceInfo"] = p => new IGameInputDevice(p).GetDeviceInfo(out _),
            ["GetHapticInfo"] = p => new IGameInputDevice(p).GetHapticInfo(out _),
            ["GetDeviceStatus"] = p => new IGameInputDevice(p).GetDeviceStatus(),
            ["CreateForceFeedbackEffect"] = p => new IGameInputDevice(p).CreateForceFeedbackEffect(0, default, out _),
            ["IsForceFeedbackMotorPoweredOn"] = p => new IGameInputDevice(p).IsForceFeedbackMotorPoweredOn(0),
            ["SetForceFeedbackMotorGain"] = p => new IGameInputDevice(p).SetForceFeedbackMotorGain(0, 0),
            ["SetRumbleState"] = p => new IGameInputDevice(p).SetRumbleState(default),
            ["DirectInputEscape"] = p => new IGameInputDevice(p).DirectInputEscape(0, 0, 0, 0, 0, out _),
            ["CreateInputMapper"] = p => new IGameInputDevice(p).CreateInputMapper(out _),
            ["GetExtraAxisCount"] = p => new IGameInputDevice(p).GetExtraAxisCount(0, out _),
            ["GetExtraButtonCount"] = p => new IGameInputDevice(p).GetExtraButtonCount(0, out _),
            ["GetExtraAxisIndexes"] = p => new IGameInputDevice(p).GetExtraAxisIndexes(0, 0, 0),
            ["GetExtraButtonIndexes"] = p => new IGameInputDevice(p).GetExtraButtonIndexes(0, 0, 0),
            ["CreateRawDeviceReport"] = p => new IGameInputDevice(p).CreateRawDeviceReport(0, 0, out _),
            ["SendRawDeviceOutput"] = p => new IGameInputDevice(p).SendRawDeviceOutput(0),
        });

    [Fact]
    public void IGameInputReading_Slots() => AssertSlots<IGameInputReading>(
        "GetInputKind GetTimestamp GetDevice GetControllerAxisCount GetControllerAxisState GetControllerButtonCount GetControllerButtonState GetControllerSwitchCount "
        + "GetControllerSwitchState GetKeyCount GetKeyState GetMouseState GetSensorsState GetArcadeStickState GetFlightStickState GetGamepadState GetRacingWheelState GetRawReport", new()
        {
            ["GetInputKind"] = p => new IGameInputReading(p).GetInputKind(),
            ["GetTimestamp"] = p => new IGameInputReading(p).GetTimestamp(),
            ["GetDevice"] = p => new IGameInputReading(p).GetDevice(out _),
            ["GetControllerAxisCount"] = p => new IGameInputReading(p).GetControllerAxisCount(),
            ["GetControllerAxisState"] = p => new IGameInputReading(p).GetControllerAxisState(0, 0),
            ["GetControllerButtonCount"] = p => new IGameInputReading(p).GetControllerButtonCount(),
            ["GetControllerButtonState"] = p => new IGameInputReading(p).GetControllerButtonState(0, 0),
            ["GetControllerSwitchCount"] = p => new IGameInputReading(p).GetControllerSwitchCount(),
            ["GetControllerSwitchState"] = p => new IGameInputReading(p).GetControllerSwitchState(0, 0),
            ["GetKeyCount"] = p => new IGameInputReading(p).GetKeyCount(),
            ["GetKeyState"] = p => new IGameInputReading(p).GetKeyState(0, 0),
            ["GetMouseState"] = p => new IGameInputReading(p).GetMouseState(out _),
            ["GetSensorsState"] = p => new IGameInputReading(p).GetSensorsState(out _),
            ["GetArcadeStickState"] = p => new IGameInputReading(p).GetArcadeStickState(out _),
            ["GetFlightStickState"] = p => new IGameInputReading(p).GetFlightStickState(out _),
            ["GetGamepadState"] = p => new IGameInputReading(p).GetGamepadState(out _),
            ["GetRacingWheelState"] = p => new IGameInputReading(p).GetRacingWheelState(out _),
            ["GetRawReport"] = p => new IGameInputReading(p).GetRawReport(out _),
        });

    [Fact]
    public void IGameInputDispatcher_Slots() => AssertSlots<IGameInputDispatcher>("Dispatch OpenWaitHandle", new()
    {
        ["Dispatch"] = p => new IGameInputDispatcher(p).Dispatch(0),
        ["OpenWaitHandle"] = p => new IGameInputDispatcher(p).OpenWaitHandle(out _),
    });

    [Fact]
    public void IGameInputForceFeedbackEffect_Slots() => AssertSlots<IGameInputForceFeedbackEffect>(
        "GetDevice GetMotorIndex GetGain SetGain GetParams SetParams GetState SetState", new()
        {
            ["GetMotorIndex"] = p => new IGameInputForceFeedbackEffect(p).GetMotorIndex(),
            ["GetGain"] = p => new IGameInputForceFeedbackEffect(p).GetGain(),
            ["SetGain"] = p => new IGameInputForceFeedbackEffect(p).SetGain(0),
            ["SetParams"] = p => new IGameInputForceFeedbackEffect(p).SetParams(default),
            ["GetState"] = p => new IGameInputForceFeedbackEffect(p).GetState(),
            ["SetState"] = p => new IGameInputForceFeedbackEffect(p).SetState(0),
        });

    [Fact]
    public void IGameInputMapper_Slots() => AssertSlots<IGameInputMapper>(
        "GetArcadeStickButtonMappingInfo GetFlightStickAxisMappingInfo GetFlightStickButtonMappingInfo GetGamepadAxisMappingInfo GetGamepadButtonMappingInfo "
        + "GetRacingWheelAxisMappingInfo GetRacingWheelButtonMappingInfo", new()
        {
            ["GetArcadeStickButtonMappingInfo"] = p => new IGameInputMapper(p).GetArcadeStickButtonMappingInfo(0, out _),
            ["GetFlightStickAxisMappingInfo"] = p => new IGameInputMapper(p).GetFlightStickAxisMappingInfo(0, out _),
            ["GetFlightStickButtonMappingInfo"] = p => new IGameInputMapper(p).GetFlightStickButtonMappingInfo(0, out _),
            ["GetGamepadAxisMappingInfo"] = p => new IGameInputMapper(p).GetGamepadAxisMappingInfo(0, out _),
            ["GetGamepadButtonMappingInfo"] = p => new IGameInputMapper(p).GetGamepadButtonMappingInfo(0, out _),
            ["GetRacingWheelAxisMappingInfo"] = p => new IGameInputMapper(p).GetRacingWheelAxisMappingInfo(0, out _),
            ["GetRacingWheelButtonMappingInfo"] = p => new IGameInputMapper(p).GetRacingWheelButtonMappingInfo(0, out _),
        });

    [Fact]
    public void IGameInputRawDeviceReport_Slots() => AssertSlots<IGameInputRawDeviceReport>("GetDevice GetReportInfo GetRawDataSize GetRawData SetRawData", new()
    {
        ["GetReportInfo"] = p => new IGameInputRawDeviceReport(p).GetReportInfo(out _),
        ["GetRawDataSize"] = p => new IGameInputRawDeviceReport(p).GetRawDataSize(),
        ["GetRawData"] = p => new IGameInputRawDeviceReport(p).GetRawData(0, 0),
        ["SetRawData"] = p => new IGameInputRawDeviceReport(p).SetRawData(0, 0),
    });
}
