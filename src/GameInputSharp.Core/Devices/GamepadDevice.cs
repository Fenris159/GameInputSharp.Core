using GameInputSharp.Abstractions;
using GameInputSharp.Core;
using GameInputSharp.Haptics;

namespace GameInputSharp.Devices;

/// <summary>
/// Wrapper for a gamepad or any other game controller (arcade stick, flight stick, racing wheel, generic controller):
/// simple rumble via <see cref="Haptics"/>, force feedback, haptic info.
/// </summary>
/// <remarks>
/// Use <see cref="Haptics"/> and <see cref="GameInputSharp.Haptics.BasicHaptics.SetVibration(System.Single,System.Single)"/> for left/right rumble.
/// Check <see cref="DeviceInfo.SupportedInput"/> to see which <see cref="GameInputKinds"/> the controller supports. A controller without
/// <see cref="GameInputKinds.Gamepad"/> has no gamepad state; read it with <see cref="GameInputManager.GetCurrentReading"/> and <see cref="GameInputKinds.Controller"/>.
/// Dispose when done to release the native device.
/// </remarks>
public sealed class GamepadDevice : InputDevice
{
    private const uint MaxMotorIndex = 7;

    internal GamepadDevice(IntPtr devicePtr, string deviceId, string displayName)
        : base(devicePtr, deviceId, displayName)
    {
    }

    /// <summary>Gets basic haptics for this device (simple rumble).</summary>
    public BasicHaptics Haptics => new BasicHaptics(this);

    /// <summary>Gets advanced haptics for this device (waveforms, multi-motor).</summary>
    public AdvancedHaptics AdvancedHaptics => new AdvancedHaptics(this);

    /// <summary>Sets simple rumble. All values in [0,1].</summary>
    internal void SetVibration(float left, float right, float leftTrigger, float rightTrigger) =>
        WithDevice(d =>
        {
            GameInputInterop.SetRumble(d, left, right, leftTrigger, rightTrigger);
            return true;
        });

    /// <summary>Gets haptic info (location count, location GUIDs, optional audio endpoint). Empty until the device status includes <see cref="GameInputDeviceStatus.HapticInfoReady"/>.</summary>
    public HapticInfo GetHapticInfo() => WithDevice(GameInputInterop.GetHapticInfo);

    /// <summary>Plays a constant force feedback effect on a motor (fire-and-forget). For controllable effects use <see cref="CreateForceFeedbackEffect(uint,ulong,float)"/>.</summary>
    /// <param name="motorIndex">Motor index 0–7.</param>
    /// <param name="durationMicroseconds">Sustain duration in microseconds.</param>
    /// <param name="intensity">Magnitude 0–1.</param>
    /// <returns>True if the effect was started.</returns>
    public bool PlayForceFeedbackConstant(int motorIndex, ulong durationMicroseconds, float intensity) =>
        WithDevice(d => GameInputInterop.PlayForceFeedbackConstant(d, motorIndex, durationMicroseconds, intensity));

    /// <summary>Sets the master gain for a force feedback motor (0–1).</summary>
    /// <param name="motorIndex">Motor index 0–7.</param>
    /// <param name="gain">Master gain 0–1.</param>
    public void SetForceFeedbackMotorGain(uint motorIndex, float gain) =>
        WithDevice(d =>
        {
            GameInputInterop.SetForceFeedbackMotorGain(d, motorIndex, gain);
            return true;
        });

    /// <summary>Returns whether the force feedback motor is powered on.</summary>
    public bool IsForceFeedbackMotorPoweredOn(uint motorIndex) =>
        WithDevice(d => GameInputInterop.IsForceFeedbackMotorPoweredOn(d, motorIndex));

    /// <summary>Creates a constant force feedback effect you can control (start, pause, resume, stop, set gain). Dispose the returned effect when done. For fire-and-forget use <see cref="PlayForceFeedbackConstant"/>.</summary>
    /// <param name="motorIndex">Motor index 0–7.</param>
    /// <param name="durationMicroseconds">Sustain duration in microseconds.</param>
    /// <param name="intensity">Magnitude 0–1.</param>
    /// <returns>A controllable effect, or null if creation failed. Call <see cref="ForceFeedbackEffect.Start"/> to play; use <see cref="ForceFeedbackEffect.Pause"/>/<see cref="ForceFeedbackEffect.Start"/> to pause/resume, <see cref="ForceFeedbackEffect.Stop"/> to stop, <see cref="ForceFeedbackEffect.SetGain"/> to change intensity.</returns>
    public ForceFeedbackEffect? CreateForceFeedbackEffect(uint motorIndex, ulong durationMicroseconds, float intensity) =>
        CreateEffect(motorIndex, d => GameInputInterop.CreateForceFeedbackEffectConstantRetain(d, (int)motorIndex, durationMicroseconds, intensity));

    /// <summary>Creates a force feedback effect from full constant params (envelope + magnitude). Returns a controllable effect; dispose when done.</summary>
    public ForceFeedbackEffect? CreateForceFeedbackEffect(uint motorIndex, in ForceFeedbackConstantParams parameters)
    {
        var p = parameters;
        return CreateEffect(motorIndex, d => GameInputInterop.CreateForceFeedbackEffectFromConstant(d, (int)motorIndex, p));
    }

    /// <summary>Creates a ramp force feedback effect (force goes from start to end magnitude). Returns a controllable effect; dispose when done.</summary>
    public ForceFeedbackEffect? CreateForceFeedbackEffect(uint motorIndex, in ForceFeedbackRampParams parameters)
    {
        var p = parameters;
        return CreateEffect(motorIndex, d => GameInputInterop.CreateForceFeedbackEffectFromRamp(d, (int)motorIndex, p));
    }

    /// <summary>Creates a periodic force feedback effect (sine, square, triangle, sawtooth). Use <paramref name="kind"/> = SineWave, SquareWave, TriangleWave, SawtoothUpWave, or SawtoothDownWave. Returns a controllable effect; dispose when done.</summary>
    public ForceFeedbackEffect? CreateForceFeedbackEffect(uint motorIndex, ForceFeedbackEffectKind kind, in ForceFeedbackPeriodicParams parameters)
    {
        var p = parameters;
        return CreateEffect(motorIndex, d => GameInputInterop.CreateForceFeedbackEffectFromPeriodic(d, (int)motorIndex, kind, p));
    }

    /// <summary>Creates a condition force feedback effect (spring, friction, damper, inertia). Use <paramref name="kind"/> = Spring, Friction, Damper, or Inertia. Common for racing wheels and flight sticks. Returns a controllable effect; dispose when done.</summary>
    public ForceFeedbackEffect? CreateForceFeedbackEffect(uint motorIndex, ForceFeedbackEffectKind kind, in ForceFeedbackConditionParams parameters)
    {
        var p = parameters;
        return CreateEffect(motorIndex, d => GameInputInterop.CreateForceFeedbackEffectFromCondition(d, (int)motorIndex, kind, p));
    }

    private ForceFeedbackEffect? CreateEffect(uint motorIndex, Func<IntPtr, IntPtr> create)
    {
        IntPtr effectPtr = motorIndex <= MaxMotorIndex ? WithDevice(create) : IntPtr.Zero;
        return effectPtr != IntPtr.Zero ? new ForceFeedbackEffect(effectPtr, GameInputInterop.ReleaseForceFeedbackEffect) : null;
    }
}
