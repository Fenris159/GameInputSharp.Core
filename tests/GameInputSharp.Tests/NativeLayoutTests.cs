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
    [InlineData(nameof(GameInputDeviceInfo.VendorId), 0)]
    [InlineData(nameof(GameInputDeviceInfo.ProductId), 2)]
    [InlineData(nameof(GameInputDeviceInfo.RevisionNumber), 4)]
    [InlineData(nameof(GameInputDeviceInfo.Usage), 6)]
    [InlineData(nameof(GameInputDeviceInfo.HardwareVersion), 10)]
    [InlineData(nameof(GameInputDeviceInfo.FirmwareVersion), 18)]
    [InlineData(nameof(GameInputDeviceInfo.DeviceId), 26)]
    [InlineData(nameof(GameInputDeviceInfo.DeviceRootId), 58)]
    [InlineData(nameof(GameInputDeviceInfo.DeviceFamily), 92)]
    [InlineData(nameof(GameInputDeviceInfo.SupportedInput), 96)]
    [InlineData(nameof(GameInputDeviceInfo.SupportedRumbleMotors), 100)]
    [InlineData(nameof(GameInputDeviceInfo.SupportedSystemButtons), 104)]
    [InlineData(nameof(GameInputDeviceInfo.ContainerId), 108)]
    [InlineData(nameof(GameInputDeviceInfo.DisplayName), 128)]
    [InlineData(nameof(GameInputDeviceInfo.PnpPath), 136)]
    [InlineData(nameof(GameInputDeviceInfo.KeyboardInfo), 144)]
    [InlineData(nameof(GameInputDeviceInfo.MouseInfo), 152)]
    [InlineData(nameof(GameInputDeviceInfo.RacingWheelInfo), 200)]
    [InlineData(nameof(GameInputDeviceInfo.ForceFeedbackMotorCount), 208)]
    [InlineData(nameof(GameInputDeviceInfo.ForceFeedbackMotorInfo), 216)]
    [InlineData(nameof(GameInputDeviceInfo.InputReportCount), 224)]
    [InlineData(nameof(GameInputDeviceInfo.InputReportInfo), 232)]
    [InlineData(nameof(GameInputDeviceInfo.OutputReportCount), 240)]
    [InlineData(nameof(GameInputDeviceInfo.OutputReportInfo), 248)]
    public void DeviceInfo_FieldOffsets_MatchNativeHeader(string field, int expected)
    {
        if (IntPtr.Size != 8) return;
        Assert.Equal(expected, (int)Marshal.OffsetOf<GameInputDeviceInfo>(field));
    }

    [Fact]
    public void StructSizes_MatchNativeHeader()
    {
        if (IntPtr.Size == 8)
            Assert.Equal(256, sizeof(GameInputDeviceInfo));
        Assert.Equal(12, sizeof(GameInputKeyState));
        Assert.Equal(56, sizeof(GameInputMouseState));
        Assert.Equal(112, sizeof(GameInputForceFeedbackParamsUnion));
        Assert.Equal(32, sizeof(AppLocalDeviceId));
        Assert.Equal(256 * 2 + 4 + 8 * 16, sizeof(GameInputHapticInfo));
    }

    [Fact]
    public void ForceFeedbackParams_UnionStartsAtOffset8()
    {
        GameInputForceFeedbackParamsUnion p = default;
        Assert.Equal(8, (int)((byte*)&p.Constant - (byte*)&p));
        Assert.Equal(8, (int)((byte*)&p.Condition - (byte*)&p));
    }

    /// <summary>The structs are passed by pointer, so the managed and the marshalled layout must be identical.</summary>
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
