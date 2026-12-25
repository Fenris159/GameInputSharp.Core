# GameInputSharp.Samples.Wpf

Minimal WPF sample that lists GameInput devices and refreshes on demand. Shows how to use GameInputSharp.Core without blocking the UI thread.

## Requirements

- .NET 10, Windows
- GameInput runtime (GameInput.dll / GameInputRedist.dll) on the machine

## Run

From the repository root:

```bash
dotnet run --project samples/GameInputSharp.Samples.Wpf/GameInputSharp.Samples.Wpf.csproj
```

## What it does

- **On load and on Refresh:** Reads the device list on a background thread, because the first `GetDevices()` call takes about one second, and shows it in a list.
- **On close:** Disposes the manager, after a running refresh has finished.

```csharp
private async void RefreshDevices()
{
    if (_refreshing || _closed) return;  // the manager is not thread-safe: one refresh at a time
    _refreshing = true;
    try
    {
        DeviceList.ItemsSource = await Task.Run(DescribeDevices);
    }
    finally
    {
        _refreshing = false;
        if (_closed) _manager.Dispose();
    }
}

private List<string> DescribeDevices()
{
    var lines = new List<string>();
    foreach (var device in _manager.GetDevices())
    {
        using (device)
            lines.Add($"{device.GetType().Name}: {device.DisplayName} — {device.DeviceId}");
    }
    return lines;
}
```

See the [Full usage guide](../../docs/USAGE.md) and [Compatibility](../../docs/COMPATIBILITY.md).
