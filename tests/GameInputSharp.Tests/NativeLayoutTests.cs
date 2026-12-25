// Pins the C# struct layouts to the C++ ones. The expected numbers were printed by a C++ compiler from
// Microsoft's GameInput.h (NuGet Microsoft.GameInput 3.4.218, namespace GameInput::v3, 64-bit).
// A wrong offset here does not crash: it silently misclassifies devices (see issue #2).

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using GameInputSharp.Core.Native;
using Xunit;

namespace GameInputSharp.Tests;

[Trait("Category", "CI")]
public unsafe class NativeLayoutTests
{
    [Theory]
    [InlineData(typeof(GameInputNativeUsage), 4, "Page:0 Id:2")]
    [InlineData(typeof(GameInputNativeVersion), 8, "Major:0 Minor:2 Build:4 Revision:6")]
    [InlineData(typeof(GameInputDeviceInfo), 256, "VendorId:0 ProductId:2 RevisionNumber:4 Usage:6 HardwareVersion:10 FirmwareVersion:18 DeviceId:26 DeviceRootId:58 DeviceFamily:92 SupportedInput:96 SupportedRumbleMotors:100 SupportedSystemButtons:104 ContainerId:108 DisplayName:128 PnpPath:136 KeyboardInfo:144 MouseInfo:152 SensorsInfo:160 ControllerInfo:168 ArcadeStickInfo:176 FlightStickInfo:184 GamepadInfo:192 RacingWheelInfo:200 ForceFeedbackMotorCount:208 ForceFeedbackMotorInfo:216 InputReportCount:224 InputReportInfo:232 OutputReportCount:240 OutputReportInfo:248")]
    [InlineData(typeof(GameInputKeyState), 12, "ScanCode:0 CodePoint:4 VirtualKey:8 IsDeadKey:9")]
    [InlineData(typeof(GameInputMouseState), 56, "Buttons:0 Positions:4 PositionX:8 PositionY:16 AbsolutePositionX:24 AbsolutePositionY:32 WheelX:40 WheelY:48")]
    [InlineData(typeof(GameInputSensorsState), 48, "AccelerationInGX:0 AccelerationInGY:4 AccelerationInGZ:8 AngularVelocityInRadPerSecX:12 AngularVelocityInRadPerSecY:16 AngularVelocityInRadPerSecZ:20 HeadingInDegreesFromMagneticNorth:24 HeadingAccuracy:28 OrientationW:32 OrientationX:36 OrientationY:40 OrientationZ:44")]
    [InlineData(typeof(GameInputArcadeStickState), 4, "Buttons:0")]
    [InlineData(typeof(GameInputFlightStickState), 24, "Buttons:0 HatSwitch:4 Roll:8 Pitch:12 Yaw:16 Throttle:20")]
    [InlineData(typeof(GameInputGamepadState), 28, "Buttons:0 LeftTrigger:4 RightTrigger:8 LeftThumbstickX:12 LeftThumbstickY:16 RightThumbstickX:20 RightThumbstickY:24")]
    [InlineData(typeof(GameInputRacingWheelState), 28, "Buttons:0 PatternShifterGear:4 Wheel:8 Throttle:12 Brake:16 Clutch:20 Handbrake:24")]
    [InlineData(typeof(GameInputRawDeviceReportInfo), 12, "Kind:0 Id:4 Size:8")]
    [InlineData(typeof(GameInputRumbleParams), 16, "LowFrequency:0 HighFrequency:4 LeftTrigger:8 RightTrigger:12")]
    [InlineData(typeof(GameInputAxisMapping), 20, "ControllerElementKind:0 ControllerIndex:4 IsInverted:8 FromTwoButtons:9 ButtonMinIndexValue:12 ReferenceDirection:16")]
    [InlineData(typeof(GameInputButtonMapping), 16, "ControllerElementKind:0 ControllerIndex:4 IsInverted:8 SwitchPosition:12")]
    [InlineData(typeof(GameInputForceFeedbackEnvelope), 48, "AttackDuration:0 SustainDuration:8 ReleaseDuration:16 AttackGain:24 SustainGain:28 ReleaseGain:32 PlayCount:36 RepeatDelay:40")]
    [InlineData(typeof(GameInputForceFeedbackMagnitude), 28, "LinearX:0 LinearY:4 LinearZ:8 AngularX:12 AngularY:16 AngularZ:20 Normal:24")]
    [InlineData(typeof(GameInputForceFeedbackConditionParams), 52, "Magnitude:0 PositiveCoefficient:28 NegativeCoefficient:32 MaxPositiveMagnitude:36 MaxNegativeMagnitude:40 DeadZone:44 Bias:48")]
    [InlineData(typeof(GameInputForceFeedbackConstantParams), 80, "Envelope:0 Magnitude:48")]
    [InlineData(typeof(GameInputForceFeedbackPeriodicParams), 88, "Envelope:0 Magnitude:48 Frequency:76 Phase:80 Bias:84")]
    [InlineData(typeof(GameInputForceFeedbackRampParams), 104, "Envelope:0 StartMagnitude:48 EndMagnitude:76")]
    public void Struct_SizeAndFieldOffsets_MatchNativeHeader(Type type, int size, string fields)
    {
        if (IntPtr.Size != 8) return;
        Assert.Equal(size, Marshal.SizeOf(type));
        Assert.Equal(fields, string.Join(' ', type.GetFields().Select(f => $"{f.Name}:{Marshal.OffsetOf(type, f.Name)}")));
    }

    /// <summary>These contain fixed buffers or a union, so they are measured directly.</summary>
    [Fact]
    public void BuffersAndUnions_MatchNativeHeader()
    {
        Assert.Equal(32, sizeof(AppLocalDeviceId));

        GameInputHapticInfo haptic = default;
        Assert.Equal(644, sizeof(GameInputHapticInfo));
        Assert.Equal(512, (int)((byte*)&haptic.LocationCount - (byte*)&haptic));
        Assert.Equal(516, (int)((byte*)&haptic.Locations - (byte*)&haptic));

        GameInputForceFeedbackParamsUnion p = default;
        Assert.Equal(112, sizeof(GameInputForceFeedbackParamsUnion));
        Assert.Equal(8, (int)((byte*)&p.Constant - (byte*)&p));
        Assert.Equal(8, (int)((byte*)&p.Ramp - (byte*)&p));
        Assert.Equal(8, (int)((byte*)&p.Periodic - (byte*)&p));
        Assert.Equal(8, (int)((byte*)&p.Condition - (byte*)&p));
    }

    /// <summary>The structs are passed by pointer, so the managed layout must be the one that Marshal reports above.</summary>
    [Fact]
    public void Structs_AreBlittable()
    {
        Assert.False(RuntimeHelpers.IsReferenceOrContainsReferences<GameInputDeviceInfo>());
        Assert.Equal(sizeof(GameInputDeviceInfo), Marshal.SizeOf<GameInputDeviceInfo>());
        Assert.Equal(sizeof(GameInputKeyState), Marshal.SizeOf<GameInputKeyState>());
        Assert.Equal(sizeof(GameInputAxisMapping), Marshal.SizeOf<GameInputAxisMapping>());
        Assert.Equal(sizeof(GameInputButtonMapping), Marshal.SizeOf<GameInputButtonMapping>());
    }
}
