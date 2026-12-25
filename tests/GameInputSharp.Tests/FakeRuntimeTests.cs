// End-to-end tests of the wrapper against FakeGameInput. They need no DLL, no hardware and no Windows.

using GameInputSharp.Abstractions;
using GameInputSharp.Core;
using GameInputSharp.Devices;
using Microsoft.Extensions.Logging;
using Xunit;

namespace GameInputSharp.Tests;

[Trait("Category", "CI")]
public class FakeRuntimeTests
{
    private static GameInputManager CreateManager(FakeGameInput fake, ILogger? logger = null) =>
        new(logger, fake.Create, discoveryTime: TimeSpan.Zero);

    private static FakeDevice Keyboard(byte id = 1) => new(GameInputKinds.Keyboard, "Keyboard", id);
    private static FakeDevice Mouse(byte id = 2) => new(GameInputKinds.Mouse, "Mouse", id);
    private static FakeDevice Gamepad(byte id = 3) => new(GameInputKinds.Gamepad | GameInputKinds.Controller, "Gamepad", id);

    /// <summary>Only the reference held by the fake runtime is left: nothing leaked, nothing was released twice.</summary>
    private static void AssertNoLeaks(params FakeObject[] objects) => Assert.All(objects, o => Assert.Equal(1, o.RefCount));

    // Issue #2: with one gamepad, one keyboard and two mice, only one device was returned.
    [Fact]
    public void GetDevices_ReturnsEveryConnectedDevice()
    {
        var fake = new FakeGameInput(Keyboard(1), Mouse(2), Mouse(3), Gamepad(4));
        using var manager = CreateManager(fake);
        Assert.Equal([typeof(KeyboardDevice), typeof(MouseDevice), typeof(MouseDevice), typeof(GamepadDevice)], manager.GetDevices().Select(d => d.GetType()));
        Assert.Equal((true, 4), manager.GetDiagnostics());
    }

    [Theory]
    [InlineData(GameInputKinds.Keyboard, typeof(KeyboardDevice))]
    [InlineData(GameInputKinds.Mouse, typeof(MouseDevice))]
    [InlineData(GameInputKinds.Gamepad, typeof(GamepadDevice))]
    [InlineData(GameInputKinds.Controller, typeof(GamepadDevice))]
    [InlineData(GameInputKinds.Controller | GameInputKinds.Gamepad | GameInputKinds.UiNavigation, typeof(GamepadDevice))]
    [InlineData(GameInputKinds.ArcadeStick, typeof(GamepadDevice))]
    [InlineData(GameInputKinds.FlightStick, typeof(GamepadDevice))]
    [InlineData(GameInputKinds.RacingWheel, typeof(GamepadDevice))]
    [InlineData(GameInputKinds.Sensors, typeof(GamepadDevice))]
    [InlineData(GameInputKinds.Keyboard | GameInputKinds.ControllerButton, typeof(KeyboardDevice))]
    [InlineData(GameInputKinds.Mouse | GameInputKinds.Controller, typeof(MouseDevice))]
    public void GetDevices_ClassifiesByInputKind(uint supportedInput, Type expected)
    {
        using var manager = CreateManager(new FakeGameInput(new FakeDevice(supportedInput, "Device", 1)));
        Assert.IsType(expected, Assert.Single(manager.GetDevices()));
    }

    [Fact]
    public void GetDevices_ReadsDeviceInfo()
    {
        var device = new FakeDevice(GameInputKinds.Mouse, "Mäuschen 🐭", 0xAB);
        using var manager = CreateManager(new FakeGameInput(device));
        using var mouse = Assert.Single(manager.GetDevices());
        Assert.Equal("Mäuschen 🐭", mouse.DisplayName);
        Assert.Equal(string.Concat(Enumerable.Repeat("AB", 32)), mouse.DeviceId);
        var info = mouse.GetDeviceInfo()!;
        Assert.Equal(0x045E, info.VendorId);
        Assert.Equal(0xAB, info.ProductId);
        Assert.Equal(3u, info.DeviceFamily);
        Assert.Equal(GameInputKinds.Mouse, info.SupportedInput);
        Assert.Equal(device.Id, info.DeviceId);
        Assert.Equal(string.Empty, info.PnpPath);
    }

    [Fact]
    public void GetDevices_CalledRepeatedly_RegistersOnceAndDoesNotLeak()
    {
        var devices = new[] { Keyboard(), Mouse(), Gamepad() };
        var fake = new FakeGameInput(devices);
        var manager = CreateManager(fake);
        for (int i = 0; i < 10; i++)
        {
            var found = manager.GetDevices();
            Assert.Equal(3, found.Count);
            foreach (var d in found) d.Dispose();
        }
        Assert.Equal(1, fake.DeviceRegistrationCount);
        manager.Dispose();
        AssertNoLeaks([fake, .. devices]);
        Assert.Empty(fake.Registrations);
    }

    [Fact]
    public void GetDevices_FollowsConnectAndDisconnect()
    {
        var keyboard = Keyboard();
        var gamepad = Gamepad();
        var fake = new FakeGameInput(keyboard);
        var manager = CreateManager(fake);
        Assert.Single(manager.GetDevices()).Dispose();

        fake.Connect(gamepad);
        var devices = manager.GetDevices();
        Assert.Equal(2, devices.Count);
        Assert.True(devices[1].IsConnected);

        fake.Disconnect(gamepad);
        Assert.False(devices[1].IsConnected);
        Assert.IsType<KeyboardDevice>(Assert.Single(manager.GetDevices())).Dispose();

        // The same device comes back as a new object.
        var reconnected = Gamepad();
        fake.Connect(reconnected);
        fake.ChangeStatus(reconnected, GameInputDeviceStatus.Connected);
        foreach (var d in manager.GetDevices()) d.Dispose();
        Assert.Equal((true, 2), manager.GetDiagnostics());

        foreach (var d in devices) d.Dispose();
        manager.Dispose();
        AssertNoLeaks(fake, keyboard, gamepad, reconnected);
    }

    [Fact]
    public async Task GetDevices_FirstCall_WaitsForLateDevices()
    {
        var fake = new FakeGameInput();
        using var manager = new GameInputManager(null, fake.Create, discoveryTime: TimeSpan.FromSeconds(30));
        var connect = Task.Run(async () =>
        {
            foreach (var device in new[] { Mouse(), Keyboard(), Gamepad() })
            {
                await Task.Delay(30);
                fake.Connect(device);
            }
        });
        Assert.Equal(3, manager.GetDevices().Count);
        await connect;
    }

    [Fact]
    public void GetDevices_LateDisconnectOfOldObject_KeepsReplacement()
    {
        var (old, replacement) = (Gamepad(), Gamepad());
        var fake = new FakeGameInput(old);
        var manager = CreateManager(fake);
        Assert.Single(manager.GetDevices()).Dispose();
        fake.Connect(replacement);
        fake.Disconnect(old);
        using (var gamepad = Assert.Single(manager.GetDevices()))
            Assert.Equal(replacement.Ptr, gamepad.GetDevicePointer());
        manager.Dispose();
        AssertNoLeaks(fake, old, replacement);
    }

    /// <summary>GameInput sends no callback when an aggregate device is disabled.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GetDevices_DropsDeviceThatDisconnectedWithoutCallback(bool subscribeFirst)
    {
        var (aggregate, mouse) = (Gamepad(), Mouse());
        var fake = new FakeGameInput(aggregate, mouse);
        var manager = CreateManager(fake);
        foreach (var d in manager.GetDevices()) d.Dispose();
        Assert.Equal((true, 2), manager.GetDiagnostics());
        var connected = new List<bool>();
        manager.DeviceCallback += (_, e) => connected.Add((e.CurrentStatus & GameInputDeviceStatus.Connected) != 0);
        if (subscribeFirst) manager.DispatchCallbacks();
        aggregate.Status = GameInputDeviceStatus.NoStatus;
        if (!subscribeFirst) manager.DispatchCallbacks();
        Assert.IsType<MouseDevice>(Assert.Single(manager.GetDevices())).Dispose();
        Assert.Equal((true, 1), manager.GetDiagnostics());
        manager.DispatchCallbacks();
        Assert.Equal(subscribeFirst ? [true, true, false] : [true], connected);

        // Creating the same aggregate device again reuses the object, without a callback as well.
        connected.Clear();
        aggregate.Status = GameInputDeviceStatus.Connected;
        Assert.Equal((true, 2), manager.GetDiagnostics());
        manager.DispatchCallbacks();
        Assert.Equal([true], connected);

        // But a callback would be right, too.
        aggregate.Status = GameInputDeviceStatus.NoStatus;
        Assert.Equal((true, 1), manager.GetDiagnostics());
        fake.ChangeStatus(aggregate, GameInputDeviceStatus.Connected);
        manager.DispatchCallbacks();
        Assert.Equal([true, false, true], connected);
        Assert.Equal((true, 2), manager.GetDiagnostics());
        manager.Dispose();
        AssertNoLeaks(fake, aggregate, mouse);
    }

    [Fact]
    public void Devices_CanBeDisposedAfterManager()
    {
        var device = Mouse();
        var manager = CreateManager(new FakeGameInput(device));
        var mouse = Assert.Single(manager.GetDevices());
        manager.Dispose();
        Assert.Equal(2, device.RefCount);
        mouse.Dispose();
        mouse.Dispose();
        AssertNoLeaks(device);
        Assert.False(mouse.IsConnected);
        Assert.Null(mouse.GetDeviceInfo());
    }

    [Fact]
    public void FindDevice_ReturnsMatchAndDoesNotLeak()
    {
        var devices = new[] { Keyboard(), Mouse(), Gamepad() };
        var fake = new FakeGameInput(devices);
        var manager = CreateManager(fake);
        Assert.True(manager.TryGetDeviceByDeviceId(Convert.ToHexString(devices[1].Id), out var byString));
        Assert.IsType<MouseDevice>(byString).Dispose();
        Assert.IsType<GamepadDevice>(manager.FindDeviceFromId(devices[2].Id)).Dispose();
        manager.Dispose();
        AssertNoLeaks([fake, .. devices]);
    }

    [Fact]
    public void CreateFromNative_UnsupportedDevice_LeavesOwnershipWithCaller()
    {
        var device = new FakeDevice(GameInputKinds.RawDeviceReport, "Raw only", 1);
        Assert.Null(DeviceFactory.CreateFromNative(device.Ptr));
        AssertNoLeaks(device);
        var notADevice = new FakeReading(device, 0);
        Assert.Null(DeviceFactory.CreateFromNative(notADevice.Ptr));
        AssertNoLeaks(notADevice);
    }

    [Fact]
    public void DeviceCallback_ReportsConnectedDevicesAndChanges()
    {
        var keyboard = Keyboard();
        var fake = new FakeGameInput(keyboard);
        using var manager = CreateManager(fake);
        var events = new List<DeviceCallbackEventArgs>();
        manager.DeviceCallback += (_, e) => events.Add(e);

        manager.DispatchCallbacks();
        Assert.Equal(Convert.ToHexString(keyboard.Id), Assert.Single(events).DeviceId);
        fake.Disconnect(keyboard);
        manager.DispatchCallbacks();
        Assert.Equal(2, events.Count);
        Assert.Equal(GameInputDeviceStatus.NoStatus, events[1].CurrentStatus);
        Assert.Equal(GameInputDeviceStatus.Connected, events[1].PreviousStatus);
    }

    [Fact]
    public void DeviceCallback_ListAlreadyReflectsTheChange_AndNothingIsReportedTwice()
    {
        var fake = new FakeGameInput(Keyboard());
        using var manager = CreateManager(fake);
        var counts = new List<int>();
        manager.DeviceCallback += (_, _) => counts.Add(manager.GetDevices().Count);

        manager.DispatchCallbacks();
        fake.Connect(Mouse());
        manager.DispatchCallbacks();
        Assert.Equal([1, 2], counts);
        Assert.Single(fake.Registrations);
    }

    /// <summary>
    /// DispatchCallbacks starts listening without waiting. The first GetDevices has to wait for the complete list only if
    /// that was a moment ago; blocking enumeration takes a second, which would be noticeable in the middle of a game.
    /// </summary>
    [Theory]
    [InlineData(0, 1)]
    [InlineData(3600, 2)]
    public void GetDevices_AfterDispatchCallbacks_EnumeratesAgainOnlyIfDiscoveryMayBeRunning(int discoverySeconds, int expectedRegistrations)
    {
        var devices = new[] { Keyboard(), Mouse() };
        var fake = new FakeGameInput(devices);
        var manager = new GameInputManager(null, fake.Create, TimeSpan.FromSeconds(discoverySeconds));
        int events = 0;
        manager.DeviceCallback += (_, _) => events++;
        manager.DispatchCallbacks();
        for (int i = 0; i < 2; i++)
        {
            var found = manager.GetDevices();
            Assert.Equal(2, found.Count);
            foreach (var d in found) d.Dispose();
            manager.DispatchCallbacks();
        }
        Assert.Equal(expectedRegistrations, fake.DeviceRegistrationCount);
        Assert.Single(fake.Registrations);
        Assert.Equal(2, events);
        manager.Dispose();
        AssertNoLeaks([fake, .. devices]);
    }

    [Fact]
    public void DeviceCallback_SubscribedAfterGetDevices_ReportsConnectedDevices()
    {
        using var manager = CreateManager(new FakeGameInput(Keyboard(), Mouse()));
        string[] ids = manager.GetDevices().Select(d => d.DeviceId).ToArray();
        var events = new List<string>();
        manager.DeviceCallback += (_, e) => events.Add(e.DeviceId);
        manager.DispatchCallbacks();
        manager.DispatchCallbacks();
        Assert.Equal(ids, events);
    }

    [Fact]
    public void DeviceCallback_IgnoresOtherStatusChanges()
    {
        var gamepad = Gamepad();
        var fake = new FakeGameInput(gamepad);
        using var manager = CreateManager(fake);
        int events = 0;
        manager.DeviceCallback += (_, _) => events++;
        manager.DispatchCallbacks();
        fake.ChangeStatus(gamepad, GameInputDeviceStatus.Connected | GameInputDeviceStatus.HapticInfoReady);
        manager.DispatchCallbacks();
        Assert.Equal(1, events);
    }

    [Fact]
    public void DispatchCallbacks_InsideHandler_KeepsReentrancyGuard()
    {
        using var manager = CreateManager(new FakeGameInput(Keyboard(), Mouse()));
        var thrown = new List<Exception?>();
        manager.DeviceCallback += (_, _) =>
        {
            manager.DispatchCallbacks();  // raises the second event inside the handler of the first
            thrown.Add(Record.Exception(manager.Dispose));
        };
        manager.DispatchCallbacks();
        Assert.Equal(2, thrown.Count);
        Assert.All(thrown, ex => Assert.IsType<InvalidOperationException>(ex));
    }

    [Fact]
    public void Polling_ReadsStateAndReleasesReading()
    {
        var gamepad = Gamepad();
        var keyboard = Keyboard();
        var padReading = gamepad.Reading = new FakeReading(gamepad, gamepad.SupportedInput) { GamepadButtons = (uint)GameInputGamepadButtons.A, LeftTrigger = 0.5f };
        var keyReading = keyboard.Reading = new FakeReading(keyboard, GameInputKinds.Keyboard) { Keys = [(1, 'a', 65, false), (2, 'b', 66, true), (3, 'c', 67, false)] };
        using var manager = CreateManager(new FakeGameInput(gamepad, keyboard));
        var devices = manager.GetDevices();

        var state = manager.GetCurrentGamepadState((GamepadDevice)devices[0]);
        Assert.Equal((uint)GameInputGamepadButtons.A, state!.Value.Buttons);
        Assert.Equal(0.5f, state.Value.LeftTrigger);

        var keys = manager.GetCurrentKeyboardState((KeyboardDevice)devices[1]);
        Assert.Equal(new[] { (1u, 97u, (byte)65, false), (2u, 98u, (byte)66, true), (3u, 99u, (byte)67, false) }, keys.Select(k => (k.ScanCode, k.CodePoint, k.VirtualKey, k.IsDeadKey)));
        Assert.Equal(2, manager.GetCurrentKeyboardState((KeyboardDevice)devices[1], maxKeys: 2).Length);
        Assert.Null(manager.GetCurrentRacingWheelState((GamepadDevice)devices[0]));
        AssertNoLeaks(padReading, keyReading);
    }

    [Fact]
    public void MouseState_HasAllNativeFields()
    {
        var device = Mouse();
        device.Reading = new FakeReading(device, GameInputKinds.Mouse)
        {
            Mouse = ((uint)(GameInputMouseButtons.Left | GameInputMouseButtons.Button5), (uint)GameInputMousePositions.Relative, [1, -2, 3, 4, 5, -120])
        };
        using var manager = CreateManager(new FakeGameInput(device));
        var state = manager.GetCurrentMouseState((MouseDevice)Assert.Single(manager.GetDevices()))!.Value;
        Assert.Equal(0x11u, state.Buttons);
        Assert.Equal(2u, state.Positions);
        Assert.Equal([1, -2, 3, 4, 5, -120], new[] { state.PositionX, state.PositionY, state.AbsolutePositionX, state.AbsolutePositionY, state.WheelX, state.WheelY });
    }

    [Fact]
    public void GenericController_CanBePolled()
    {
        var device = new FakeDevice(GameInputKinds.Controller, "Generic", 1);
        var native = device.Reading = new FakeReading(device, GameInputKinds.Controller) { Buttons = [true, false, false, false, true, true], Axes = [0.25f, 0.75f] };
        using var manager = CreateManager(new FakeGameInput(device));
        var controller = Assert.Single(manager.GetDevices());

        using (var reading = manager.GetCurrentReading(controller, GameInputKinds.Controller)!)
        {
            Assert.Equal(GameInputKinds.Controller, manager.GetReadingInputKind(reading));
            var buttons = new uint[manager.GetControllerButtonCount(reading)];
            Assert.Equal(6u, manager.GetControllerButtonState(reading, buttons));
            Assert.Equal([1u, 0u, 0u, 0u, 1u, 1u], buttons);
            var axes = new float[manager.GetControllerAxisCount(reading)];
            Assert.Equal(2u, manager.GetControllerAxisState(reading, axes));
            Assert.Equal([0.25f, 0.75f], axes);
        }
        AssertNoLeaks(native);

        // A disposed device must not turn into "any device".
        controller.Dispose();
        Assert.Null(manager.GetCurrentReading(controller, GameInputKinds.Controller));
    }

    [Fact]
    public void GetNextReading_ReferenceTooOld_ContinuesWithNewestReading()
    {
        var device = Mouse();
        var old = device.Reading = new FakeReading(device, GameInputKinds.Mouse) { Timestamp = 1 };
        using var manager = CreateManager(new FakeGameInput(device));
        var mouse = Assert.Single(manager.GetDevices());
        using (var reference = manager.GetCurrentReading(mouse, GameInputKinds.Mouse)!)
        {
            Assert.Null(manager.GetNextReading(reference, mouse, GameInputKinds.Mouse));
            var newer = device.Reading = new FakeReading(device, GameInputKinds.Mouse) { Timestamp = 2 };
            using (var next = manager.GetNextReading(reference, mouse, GameInputKinds.Mouse))
                Assert.Equal(2ul, manager.GetReadingTimestamp(next));
            AssertNoLeaks(newer);
        }
        AssertNoLeaks(old);
    }

    [Fact]
    public void DispatcherWaitHandle_CallbacksWaitForDispatch()
    {
        var fake = new FakeGameInput(Keyboard());
        using var manager = CreateManager(fake);
        Assert.Single(manager.GetDevices());
        using (var waitHandle = manager.CreateDispatcherWaitHandle())
        {
            Assert.False(waitHandle!.SafeWaitHandle.IsInvalid);
            Assert.True(waitHandle.WaitHandle.WaitOne(0));  // the first DispatchCallbacks must not depend on a callback
            Assert.False(waitHandle.WaitHandle.WaitOne(0));
            fake.Connect(Mouse());
            Assert.True(waitHandle.WaitHandle.WaitOne(0));
            Assert.Single(manager.GetDevices());
            manager.DispatchCallbacks();
            Assert.Equal(2, manager.GetDevices().Count);
        }
        fake.Connect(Gamepad());
        Assert.Equal(3, manager.GetDevices().Count);
        manager.DispatchCallbacks();
    }

    [Fact]
    public void DispatchCallbacks_ReportsRemainingWork()
    {
        var device = Mouse();
        var fake = new FakeGameInput(device);
        using var manager = CreateManager(fake);
        manager.RegisterReadingCallback(Assert.Single(manager.GetDevices()), GameInputKinds.Mouse);
        int readings = 0;
        bool overrun = false;
        manager.ReadingCallback += (_, e) => { e.Reading.Dispose(); readings++; overrun |= e.HasOverrunOccurred; };
        using var waitHandle = manager.CreateDispatcherWaitHandle()!;

        var reading = new FakeReading(device, GameInputKinds.Mouse);
        for (int i = 0; i < 3; i++) fake.Send(reading);
        Assert.True(waitHandle.WaitHandle.WaitOne(0));
        Assert.True(manager.DispatchCallbacks(0));
        Assert.Equal(1, readings);
        for (int i = 0; i < 2; i++)
        {
            Assert.True(waitHandle.WaitHandle.WaitOne(0));
            manager.DispatchCallbacks(0);
        }
        Assert.Equal(3, readings);
        Assert.False(waitHandle.WaitHandle.WaitOne(0));

        // More than the reading queue holds: nothing may be lost while GameInput still has it.
        for (int i = 0; i < 3 * ReadingQueue.Capacity; i++) fake.Send(reading);
        Assert.False(manager.DispatchCallbacks(ulong.MaxValue));
        Assert.Equal(3 + 3 * ReadingQueue.Capacity, readings);
        Assert.False(overrun);
        AssertNoLeaks(reading);
    }

    /// <summary>A dispatcher stops the delivery of callbacks for every manager in the process, not only for its creator.</summary>
    [Fact]
    public void DispatcherWaitHandle_DoesNotSilenceOtherManagers()
    {
        var fake = new FakeGameInput(Keyboard());
        var first = CreateManager(fake);
        using var second = CreateManager(fake);
        Assert.Single(second.GetDevices());
        var waitHandle = first.CreateDispatcherWaitHandle()!;

        fake.Connect(Mouse());
        second.DispatchCallbacks();
        Assert.Equal(2, second.GetDevices().Count);

        first.Dispose();
        fake.Connect(Gamepad());
        Assert.Equal(3, second.GetDevices().Count);
        waitHandle.Dispose();
    }

    /// <summary>GameInput signals only one dispatcher per callback. If the wrong thread wakes up, it has to pass that on.</summary>
    [Fact]
    public void DispatcherWaitHandle_WakesTheManagerThatHasEvents()
    {
        var device = Mouse();
        var fake = new FakeGameInput(device);
        using var first = CreateManager(fake);
        using var second = CreateManager(fake);
        second.RegisterReadingCallback(Assert.Single(second.GetDevices()), GameInputKinds.Mouse);
        int readings = 0;
        second.ReadingCallback += (_, e) => { e.Reading.Dispose(); readings++; };
        var (firstHandle, secondHandle) = (first.CreateDispatcherWaitHandle()!.WaitHandle, second.CreateDispatcherWaitHandle()!.WaitHandle);
        firstHandle.WaitOne(0);
        secondHandle.WaitOne(0);

        fake.Send(new FakeReading(device, GameInputKinds.Mouse));
        Assert.True(firstHandle.WaitOne(0));
        Assert.False(secondHandle.WaitOne(0));
        first.DispatchCallbacks();
        Assert.True(secondHandle.WaitOne(0));
        second.DispatchCallbacks();
        Assert.Equal(1, readings);
        Assert.False(firstHandle.WaitOne(0));
        Assert.False(secondHandle.WaitOne(0));
    }

    [Fact]
    public void GetDevices_FirstCall_IncludesDevicesThatWaitForDispatch()
    {
        var fake = new FakeGameInput(Keyboard());
        using var manager = CreateManager(fake);
        manager.DeviceCallback += (_, _) => { };
        manager.DispatchCallbacks();
        using var waitHandle = manager.CreateDispatcherWaitHandle();
        fake.Connect(Mouse());
        Assert.Equal(2, manager.GetDevices().Count);
    }

    /// <summary>GetDevices sees that a device is gone before the callback that waits for dispatch says so.</summary>
    [Fact]
    public void DeviceCallback_ChangeNoticedByGetDevicesFirst_IsReportedOnce()
    {
        var (keyboard, mouse) = (Keyboard(), Mouse());
        var fake = new FakeGameInput(keyboard, mouse);
        var manager = CreateManager(fake);
        var connected = new List<bool>();
        manager.DeviceCallback += (_, e) => connected.Add((e.CurrentStatus & GameInputDeviceStatus.Connected) != 0);
        manager.DispatchCallbacks();
        Assert.Equal((true, 2), manager.GetDiagnostics());
        manager.CreateDispatcherWaitHandle();
        connected.Clear();

        fake.Disconnect(mouse);
        Assert.Equal((true, 1), manager.GetDiagnostics());
        while (manager.DispatchCallbacks()) { }
        Assert.Equal([false], connected);
        fake.Connect(mouse);
        while (manager.DispatchCallbacks()) { }
        Assert.Equal([false, true], connected);
        manager.Dispose();
        AssertNoLeaks(fake, keyboard, mouse);
    }

    [Fact]
    public void DispatcherWaitHandle_Dispose_DeliversPendingCallbacks()
    {
        var fake = new FakeGameInput(Keyboard());
        using var manager = CreateManager(fake);
        Assert.Single(manager.GetDevices());
        using (manager.CreateDispatcherWaitHandle())
            fake.Connect(Mouse());
        Assert.Equal(2, manager.GetDevices().Count);
    }

    [Fact]
    public void ReadingReferences_AreOwnedByCaller()
    {
        var device = Mouse();
        var native = device.Reading = new FakeReading(device, GameInputKinds.Mouse);
        using var manager = CreateManager(new FakeGameInput(device));
        using var reading = manager.GetCurrentReading(null, GameInputKinds.Mouse)!;

        DeviceFactory.CreateFromNative(manager.GetDeviceFromReading(reading))!.Dispose();
        AssertNoLeaks(device);
        Assert.True(manager.GetRawReportFromReading(reading, out IntPtr reportPtr));
        new RawDeviceReport(reportPtr).Dispose();
        Assert.Equal(0, native.RawReport!.RefCount);
    }

    [Fact]
    public void ReadingCallback_DeliversInOrderAndReleases()
    {
        var device = Mouse();
        var fake = new FakeGameInput(device);
        using var manager = CreateManager(fake);
        var mouse = Assert.Single(manager.GetDevices());
        var timestamps = new List<ulong>();
        manager.ReadingCallback += (_, e) =>
        {
            using (e.Reading) timestamps.Add(manager.GetReadingTimestamp(e.Reading));
            Assert.False(e.HasOverrunOccurred);
        };
        Assert.True(manager.RegisterReadingCallback(mouse, GameInputKinds.Mouse, out ulong token));

        var readings = Enumerable.Range(1, 3).Select(i => new FakeReading(device, GameInputKinds.Mouse) { Timestamp = (ulong)i }).ToArray();
        foreach (var r in readings) fake.Send(r);
        manager.DispatchCallbacks();
        Assert.Equal([1ul, 2ul, 3ul], timestamps);
        AssertNoLeaks(readings);

        // Readings that are still queued belong to a registration that no longer exists.
        fake.Send(readings[0]);
        Assert.True(manager.UnregisterCallback(token));
        Assert.DoesNotContain(fake.Registrations, r => r.Type == 'R');
        manager.DispatchCallbacks();
        Assert.Equal(3, timestamps.Count);
        AssertNoLeaks(readings);
    }

    /// <summary>With a fast mouse and a slow handler, readings arrive as quickly as they are handled.</summary>
    [Fact]
    public void ReadingCallback_NewReadingsWhileDispatching_WaitForTheNextDispatch()
    {
        var device = Mouse();
        var fake = new FakeGameInput(device);
        using var manager = CreateManager(fake);
        manager.RegisterReadingCallback(Assert.Single(manager.GetDevices()), GameInputKinds.Mouse);
        var reading = new FakeReading(device, GameInputKinds.Mouse);
        int readings = 0;
        manager.ReadingCallback += (_, e) =>
        {
            e.Reading.Dispose();
            if (++readings < 100) fake.Send(reading);
        };
        fake.Send(reading);
        manager.DispatchCallbacks();
        Assert.Equal(1, readings);
        manager.DispatchCallbacks();
        Assert.Equal(2, readings);
    }

    [Fact]
    public void KeyboardLayoutCallback_PassesLayouts()
    {
        var device = Keyboard();
        var fake = new FakeGameInput(device);
        using var manager = CreateManager(fake);
        KeyboardLayoutEventArgs? changed = null;
        manager.KeyboardLayoutChanged += (_, e) => changed = e;
        Assert.True(manager.RegisterKeyboardLayoutCallback(Assert.Single(manager.GetDevices())));
        fake.Registrations.Single(r => r.Type == 'K').InvokeDevice(device.Ptr, 0x0409, 0x0407);
        manager.DispatchCallbacks();
        Assert.Equal((0x0409u, 0x0407u, Convert.ToHexString(device.Id)), (changed!.CurrentLayout, changed.PreviousLayout, changed.DeviceId));
    }

    [Fact]
    public void ReadingCallback_WhenNotDispatched_DropsOldestAndReportsOverrun()
    {
        var device = Mouse();
        var fake = new FakeGameInput(device);
        var manager = CreateManager(fake);
        Assert.True(manager.RegisterReadingCallback(Assert.Single(manager.GetDevices()), GameInputKinds.Mouse));
        var registration = fake.Registrations.Single(r => r.Type == 'R');
        var reading = new FakeReading(device, GameInputKinds.Mouse);
        for (int i = 0; i < ReadingQueue.Capacity + 5; i++) registration.InvokeReading(reading.Ptr);
        Assert.Equal(1 + ReadingQueue.Capacity, reading.RefCount);

        var overruns = new List<bool>();
        manager.ReadingCallback += (_, e) => { e.Reading.Dispose(); overruns.Add(e.HasOverrunOccurred); };
        manager.DispatchCallbacks();
        Assert.Equal(ReadingQueue.Capacity, overruns.Count);
        Assert.True(overruns[0]);
        Assert.DoesNotContain(true, overruns.Skip(1));

        registration.InvokeReading(reading.Ptr);
        manager.Dispose();
        AssertNoLeaks(reading);
    }

    [Fact]
    public void ReadingCallback_HandlerException_IsLoggedAndReadingReleased()
    {
        var device = Mouse();
        var fake = new FakeGameInput(device);
        var logger = new RecordingLogger();
        using var manager = CreateManager(fake, logger);
        manager.ReadingCallback += (_, _) => throw new InvalidOperationException("handler bug");
        manager.RegisterReadingCallback(Assert.Single(manager.GetDevices()), GameInputKinds.Mouse);
        var reading = new FakeReading(device, GameInputKinds.Mouse);
        fake.Registrations.Single(r => r.Type == 'R').InvokeReading(reading.Ptr);
        manager.DispatchCallbacks();
        Assert.Equal("handler bug", Assert.Single(logger.Exceptions).Message);
        AssertNoLeaks(reading);
    }

    [Fact]
    public void SystemButton_RaisesOnlyOnPress()
    {
        var device = Gamepad();
        var fake = new FakeGameInput(device);
        using var manager = CreateManager(fake);
        var events = new List<SystemButtonEventArgs>();
        manager.SystemButtonPressed += (_, e) => events.Add(e);
        Assert.True(manager.RegisterSystemButtonCallback(Assert.Single(manager.GetDevices()), 0));
        var registration = fake.Registrations.Single(r => r.Type == 'S');
        Assert.Equal(GameInputSystemButtons.Guide | GameInputSystemButtons.Share, registration.Filter);

        registration.InvokeDevice(device.Ptr, GameInputSystemButtons.Guide, 0);
        registration.InvokeDevice(device.Ptr, 0, GameInputSystemButtons.Guide);
        manager.DispatchCallbacks();
        var pressed = Assert.Single(events);
        Assert.Equal(GameInputSystemButtons.Guide, pressed.CurrentButtons);
        Assert.Equal(Convert.ToHexString(device.Id), pressed.DeviceId);
        Assert.Equal(42ul, pressed.Timestamp);
    }

    /// <summary>GameInput does not guarantee that no callback is in flight when a registration is removed.</summary>
    [Fact]
    public void Callbacks_AfterDispose_AreIgnored()
    {
        var device = Mouse();
        var fake = new FakeGameInput(device);
        var manager = CreateManager(fake);
        manager.DeviceCallback += (_, _) => { };
        manager.RegisterReadingCallback(manager.GetDevices().Single(), GameInputKinds.Mouse);
        manager.DispatchCallbacks();
        var registrations = fake.Registrations.ToList();
        Assert.Equal(2, registrations.Count);
        manager.Dispose();

        int before = device.RefCount;
        var reading = new FakeReading(device, GameInputKinds.Mouse);
        foreach (var r in registrations)
        {
            if (r.Type == 'R') r.InvokeReading(reading.Ptr);
            else r.InvokeDevice(device.Ptr, GameInputDeviceStatus.Connected, 0);
        }
        Assert.Equal(before, device.RefCount);
        AssertNoLeaks(reading, fake);
    }

    [Fact]
    public void InputMapper_CallsTheRightNativeMethods()
    {
        var device = Gamepad();
        using var manager = CreateManager(new FakeGameInput(device));
        using (var mapper = ((GamepadDevice)Assert.Single(manager.GetDevices())).CreateInputMapper()!)
        {
            Assert.Equal(3u, mapper.GetArcadeStickButtonMappingInfo(1)!.Value.ControllerIndex);
            Assert.Equal(4u, mapper.GetFlightStickAxisMappingInfo(1)!.Value.ControllerIndex);
            Assert.Equal(5u, mapper.GetFlightStickButtonMappingInfo(1)!.Value.ControllerIndex);
            Assert.Equal(6u, mapper.GetGamepadAxisMappingInfo(1)!.Value.ControllerIndex);
            Assert.Equal(7u, mapper.GetGamepadButtonMappingInfo(1)!.Value.ControllerIndex);
            Assert.Equal(8u, mapper.GetRacingWheelAxisMappingInfo(1)!.Value.ControllerIndex);
            Assert.Equal(9u, mapper.GetRacingWheelButtonMappingInfo(1)!.Value.ControllerIndex);
            Assert.True(mapper.GetGamepadAxisMappingInfo(1)!.Value.IsInverted);
            Assert.False(mapper.GetGamepadAxisMappingInfo(1)!.Value.FromTwoButtons);
        }
        Assert.Equal(0, device.Mapper!.RefCount);
    }

    [Fact]
    public void GamepadDevice_HapticsAndExtras()
    {
        var native = Gamepad();
        using var manager = CreateManager(new FakeGameInput(native));
        using var gamepad = (GamepadDevice)Assert.Single(manager.GetDevices());

        gamepad.Haptics.SetVibration(0.1f, 0.2f);
        Assert.Equal([0.1f, 0.2f, 0f, 0f], native.Rumble!);
        gamepad.Haptics.SetVibration(0.1f, 0.2f, 0.3f, 4f);
        Assert.Equal([0.1f, 0.2f, 0.3f, 1f], native.Rumble!);

        var haptics = gamepad.GetHapticInfo();
        Assert.Equal("endpoint", haptics.AudioEndpointId);
        Assert.Equal([new Guid(1, 0, 0, new byte[8]), new Guid(2, 0, 0, new byte[8])], haptics.LocationIds!);

        Assert.Equal([10u, 11u, 12u, 13u, 14u], gamepad.GetExtraAxisIndexes(GameInputKinds.Gamepad));
        Assert.Equal([10u, 11u, 12u, 13u, 14u], gamepad.GetExtraButtonIndexes(GameInputKinds.Gamepad));
    }

    [Fact]
    public async Task PlayForceFeedbackConstant_PassesMicrosecondsAndReleasesAfterPlaying()
    {
        var native = Gamepad();
        using var manager = CreateManager(new FakeGameInput(native));
        using var gamepad = (GamepadDevice)Assert.Single(manager.GetDevices());
        Assert.True(gamepad.PlayForceFeedbackConstant(0, 50_000, 0.5f));
        // Offsets from the header: kind 0, envelope 8 (attack 8, sustain 16), magnitude 56 (normal is its 7th float).
        Assert.Equal(50_000ul, BitConverter.ToUInt64(native.EffectParams!, 16));
        Assert.Equal(0.5f, BitConverter.ToSingle(native.EffectParams!, 56 + 24));
        Assert.Equal(1, native.Effect!.State);
        Assert.Equal(1, native.Effect.RefCount);
        for (int i = 0; i < 1000 && native.Effect.RefCount != 0; i++) await Task.Delay(10);
        Assert.Equal(0, native.Effect.RefCount);
    }

    [Fact]
    public void FailedInitialization_IsNotRetriedOnEveryCall()
    {
        int attempts = 0;
        using var manager = new GameInputManager(null, () => { attempts++; return null; }, TimeSpan.Zero);
        for (int i = 0; i < 100; i++) Assert.Empty(manager.GetDevices());
        Assert.InRange(attempts, 1, 5);
    }

    [Fact]
    public void Loader_PrefersNewestRuntime_AndLaterCandidateOnTie()
    {
        var order = GameInputInterop.OrderByVersion([
            ("inbox", new Version(0, 2303, 0, 0)), ("redist", new Version(3, 4, 218, 0)), ("app", new Version(3, 4, 218, 0)), ("newer", new Version(4, 1, 327, 0))]);
        Assert.Equal(["newer", "app", "redist"], order.Where(p => p != "inbox"));
    }

    private sealed class RecordingLogger : ILogger
    {
        public List<Exception> Exceptions { get; } = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (exception != null) Exceptions.Add(exception);
        }
    }
}
