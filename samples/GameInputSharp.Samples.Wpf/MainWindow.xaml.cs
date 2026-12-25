using System.Windows;
using System.Windows.Media;
using GameInputSharp.Abstractions;
using GameInputSharp.Devices;

namespace GameInputSharp.Samples.Wpf;

public partial class MainWindow : Window
{
    private readonly GameInputManager _manager = new();
    private bool _refreshing;
    private bool _closed;

    public MainWindow()
    {
        InitializeComponent();
        Loaded += (_, _) => RefreshDevices();
        Closed += (_, _) =>
        {
            _closed = true;
            if (!_refreshing) _manager.Dispose();
        };
    }

    private void RefreshButton_Click(object sender, RoutedEventArgs e) => RefreshDevices();

    private async void RefreshDevices()
    {
        // The manager is not thread-safe, so only one refresh runs at a time.
        if (_refreshing || _closed) return;
        _refreshing = true;
        RefreshButton.IsEnabled = false;
        StatusText.Text = "Looking for devices...";
        try
        {
            // The first call waits until GameInput has found the devices (about a second): keep it off the UI thread.
            var devices = await Task.Run(DescribeDevices);
            DeviceList.ItemsSource = devices;
            StatusText.Text = devices.Count == 0
                ? "No devices. Ensure GameInput runtime is installed and a controller/keyboard/mouse is connected."
                : $"{devices.Count} device(s) found.";
            StatusText.Foreground = Brushes.Gray;
        }
        catch (System.Exception ex)
        {
            StatusText.Text = $"Error: {ex.Message}";
            StatusText.Foreground = Brushes.DarkRed;
        }
        finally
        {
            _refreshing = false;
            RefreshButton.IsEnabled = true;
            if (_closed) _manager.Dispose();
        }
    }

    private List<string> DescribeDevices()
    {
        var lines = new List<string>();
        foreach (var device in _manager.GetDevices())
        {
            using (device)
            {
                string type = device switch
                {
                    GamepadDevice => "Gamepad",
                    KeyboardDevice => "Keyboard",
                    MouseDevice => "Mouse",
                    _ => "Device"
                };
                lines.Add($"{type}: {device.DisplayName} — {device.DeviceId}");
            }
        }
        return lines;
    }
}
