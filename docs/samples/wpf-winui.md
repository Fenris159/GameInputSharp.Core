# Samples — WPF / WinUI

Minimal WPF sample that lists GameInput devices and refreshes on demand. The runnable project is in **`samples/GameInputSharp.Samples.Wpf`**.

## Run

From the repository root:

```bash
dotnet run --project samples/GameInputSharp.Samples.Wpf/GameInputSharp.Samples.Wpf.csproj
```

## Requirements

- .NET 10, Windows
- GameInput runtime on the machine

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

See the [Full usage guide](../USAGE.md) and [Compatibility](../COMPATIBILITY.md).

---

**Sample location:** `samples/GameInputSharp.Samples.Wpf/`
