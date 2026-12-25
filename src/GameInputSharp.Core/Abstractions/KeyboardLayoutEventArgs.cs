namespace GameInputSharp.Abstractions;

/// <summary>Arguments for <see cref="GameInputManager.KeyboardLayoutChanged"/>.</summary>
public sealed class KeyboardLayoutEventArgs : EventArgs
{
    /// <summary>ID of the keyboard. Matches <see cref="IInputDevice.DeviceId"/>.</summary>
    public string DeviceId { get; }

    /// <summary>Timestamp of the change (microseconds).</summary>
    public ulong Timestamp { get; }

    /// <summary>Layout that is active now, as reported by GameInput.</summary>
    public uint CurrentLayout { get; }

    /// <summary>Layout that was active before the change.</summary>
    public uint PreviousLayout { get; }

    internal KeyboardLayoutEventArgs(string deviceId, ulong timestamp, uint currentLayout, uint previousLayout)
    {
        DeviceId = deviceId;
        Timestamp = timestamp;
        CurrentLayout = currentLayout;
        PreviousLayout = previousLayout;
    }
}
