namespace GameInputSharp.Abstractions;

/// <summary>Arguments for <see cref="GameInputManager.SystemButtonPressed"/>.</summary>
public sealed class SystemButtonEventArgs : EventArgs
{
    /// <summary>ID of the device the button belongs to. Matches <see cref="IInputDevice.DeviceId"/>.</summary>
    public string DeviceId { get; }

    /// <summary>Timestamp of the change (microseconds).</summary>
    public ulong Timestamp { get; }

    /// <summary>Buttons that are down now (<see cref="GameInputSystemButtons"/> flags).</summary>
    public uint CurrentButtons { get; }

    /// <summary>Buttons that were down before the change (<see cref="GameInputSystemButtons"/> flags).</summary>
    public uint PreviousButtons { get; }

    internal SystemButtonEventArgs(string deviceId, ulong timestamp, uint currentButtons, uint previousButtons)
    {
        DeviceId = deviceId;
        Timestamp = timestamp;
        CurrentButtons = currentButtons;
        PreviousButtons = previousButtons;
    }
}
