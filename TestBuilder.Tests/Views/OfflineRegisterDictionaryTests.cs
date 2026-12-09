using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TestBuilder.Domain.Modbus;
using TestBuilder.Services;
using TestBuilder.Services.Modbus;
using TestBuilder.Tests.Support;
using TestBuilder.ViewModels;
using TestBuilder.ViewModels.Graphs;
using TestBuilder.ViewModels.StepVM;
using TestBuilder.Views.TestViews;

namespace TestBuilder.Tests.Views;

[Collection("Graph editor UI")]
public class OfflineRegisterDictionaryTests
{
    [Fact]
    public Task DictionaryWithoutHardware_OffersNamesAndFiltersReadOnlyRegisters() => InSession(() =>
    {
        using var write = new ModbusWriteNodeViewModel();
        using var check = new CheckRegisterRangeNodeViewModel();
        using var wait = new WaitUntilNodeViewModel();
        Assert.True(write.ShowRegisterSelector);
        Assert.True(check.ShowRegisterSelector);
        Assert.True(wait.ShowRegisterSelector);
        Assert.Contains(write.AvailableRegisters, r => r.Address == 1200 && r.Name.Contains("PS-2:"));
        Assert.Contains(write.AvailableRegisters, r => r.Address == 1200 && r.Name.Contains("PS-3:"));
        Assert.All(write.AvailableRegisters, r => Assert.False(r.IsReadOnly));
        Assert.Contains(check.AvailableRegisters, r => r.Address == 1000 && r.IsReadOnly);
        Assert.Contains(wait.AvailableRegisters, r => r.Address == 1000 && r.IsReadOnly);
        write.Address = 65535;
        Assert.True(write.ShowRegisterSelector); // A known address is not required to browse the dictionary.
        Assert.Contains("описание отсутствует", write.RegisterDescription);
    });

    [Fact]
    public Task ProfileMap_PropagatesToNestedAndNewNodes_AndSeparatesAreas() => InSession(() =>
    {
        var graph = new GraphWorkspaceViewModel { Hardware = Map("Контроллер A") };
        using var subtest = new SubtestNodeViewModel();
        graph.Nodes.Add(subtest);
        using var write = new ModbusWriteNodeViewModel { SlaveId = 7, Address = 10 };
        using var check = new CheckRegisterRangeNodeViewModel { SlaveId = 7, Address = 10 };
        using var wait = new WaitUntilNodeViewModel { SlaveId = 7, Address = 10 };
        subtest.BodyGraph.Nodes.Add(write); subtest.BodyGraph.Nodes.Add(check); subtest.BodyGraph.Nodes.Add(wait);
        Assert.All(new[] { write.RegisterDescription, check.RegisterDescription, wait.RegisterDescription }, text => Assert.Contains("Выход", text));
        Assert.Single(write.AvailableRegisters);
        check.RegisterArea = wait.RegisterArea = ModbusArea.Input;
        Assert.Contains("Измерение", check.RegisterDescription);
        Assert.DoesNotContain("Выход", check.RegisterDescription);
        Assert.All(check.AvailableRegisters, r => Assert.Equal(ModbusArea.Input, r.Area));
        Assert.Contains("Измерение", wait.RegisterDescription);
        write.RegisterArea = ModbusArea.Input;
        Assert.Empty(write.AvailableRegisters);
        graph.Hardware = Map("Контроллер B");
        Assert.Contains("Контроллер B", wait.RegisterDescription);
        wait.SlaveId = 99;
        Assert.Empty(wait.AvailableRegisters);
        Assert.Contains("описание отсутствует", wait.RegisterDescription);
        wait.UseCurrentSlaveId = true;
        Assert.Single(wait.AvailableRegisters);
        Assert.Contains("Контроллер B", wait.RegisterDescription);
    });

    [Fact]
    public Task SavedProfileAndHardwareUndo_RefreshOfflineChoices() => InSession(() =>
    {
        using var bus = new ModbusService();
        using var vm = new TestViewModel(bus, new SlaveManager(bus));
        vm.RootGraph.Hardware = Map("Профиль A");
        using var node = new ModbusWriteNodeViewModel { SlaveId = 7, Address = 10 };
        vm.Nodes.Add(node);
        var json = GraphSerializer.Serialize(vm, "offline");
        GraphSerializer.Deserialize(json, vm);
        var restored = vm.Nodes.OfType<ModbusWriteNodeViewModel>().Single();
        Assert.Contains("Профиль A", restored.RegisterDescription);
        vm.ApplyHardware(Map("Профиль B"));
        Assert.Contains("Профиль B", restored.AvailableRegisters.Single().Name);
        vm.UndoCommand.Execute(null);
        Assert.Contains("Профиль A", restored.AvailableRegisters.Single().Name);
        Assert.False(bus.IsConnected);
        Assert.Empty(SlaveRegistry.Instance.Slaves);
    });

    [Fact]
    public Task RtlProfiles_ExposeTheirActualMapsWithoutConnection() => InSession(() =>
    {
        foreach (var name in new[] { "RTL-SW", "RTL-POE" })
        {
            var definition = HardwarePresets.Load().Single(d => d.Name == name);
            var graph = new GraphWorkspaceViewModel { Hardware = new() { Devices = new() { definition } } };
            var writable = definition.Registers.First(r => r.Writable);
            using var node = new ModbusWriteNodeViewModel { SlaveId = definition.SlaveId, Address = (ushort)writable.Address, RegisterArea = writable.Area };
            graph.Nodes.Add(node);
            Assert.Contains(writable.Name, node.RegisterDescription);
            Assert.Contains(name, node.RegisterDescription);
            Assert.Equal(definition.Registers.Count(r => r.Writable && r.Area == writable.Area), node.AvailableRegisters.Count);
        }
    });

    [Fact]
    public Task SingleAddressFieldAcceptsManualInputAndListSelection_AndVerificationSettingsPersist() => InSession(() =>
    {
        using var bus = new ModbusService();
        using var vm = new TestViewModel(bus, new SlaveManager(bus));
        vm.RootGraph.Hardware = Map("Контроллер");
        var node = new ModbusWriteNodeViewModel { SlaveId = 7 };
        vm.Nodes.Add(node);
        using var view = new GraphEditorView { DataContext = vm };
        var window = new Window { Width = 1100, Height = 1020, Content = view };
        try
        {
            window.Show(); Layout();
            var address = view.GetVisualDescendants().OfType<TextBox>().Single(c => c.Name == "WriteRegisterAddressInput");
            Assert.True(address.IsEffectivelyVisible);
            Assert.True(address.Bounds.Width > 100);
            address.Text = "65535";
            Layout();
            Assert.Equal(ushort.MaxValue, node.Address);

            var listButton = Assert.IsType<ToggleButton>(address.InnerRightContent);
            Assert.True(listButton.IsEffectivelyVisible);
            var arrow = listButton.TranslatePoint(listButton.Bounds.Center - listButton.Bounds.Position, window)!.Value;
            WorkspacePageTesting.MouseDown(window, arrow, MouseButton.Left);
            WorkspacePageTesting.MouseUp(window, arrow, MouseButton.Left);
            Layout();
            var popup = Assert.IsType<Grid>(address.Parent).Children.OfType<Popup>().Single();
            Assert.True(popup.IsOpen);
            var list = Assert.IsType<ListBox>(Assert.IsType<Border>(popup.Child).Child);
            list.SelectedItem = node.AvailableRegisters.Single();
            Layout();
            Assert.Equal((ushort)10, node.Address);
            Assert.Equal("10", address.Text);
            Assert.False(popup.IsOpen);

            var delay = view.GetVisualDescendants().OfType<NumericUpDown>().Single(c => c.Name == "WriteVerifyDelayInput");
            var retries = view.GetVisualDescendants().OfType<NumericUpDown>().Single(c => c.Name == "WriteVerifyRetryCountInput");
            Assert.False(delay.IsEffectivelyVisible);
            Assert.False(retries.IsEffectivelyVisible);
            Assert.Equal(2, retries.Value);
            node.VerifyWrite = true;
            Layout();
            Assert.True(delay.IsEffectivelyVisible);
            Assert.True(retries.IsEffectivelyVisible);
            var defaultJson = GraphSerializer.Serialize(vm, "offline");
            Assert.DoesNotContain("verifyRetryCount", defaultJson);
            Assert.Contains("\"type\": \"Write Register\"", defaultJson);
            retries.Value = 4;
            delay.Value = 350;
            Layout();
            Assert.Equal(350, node.VerifyDelayMs);
            Assert.Equal(4, node.VerifyRetryCount);
            using var copy = Assert.IsType<ModbusWriteNodeViewModel>(node.Clone());
            Assert.Equal(350, copy.VerifyDelayMs);
            Assert.Equal(4, copy.VerifyRetryCount);
            var json = GraphSerializer.Serialize(vm, "offline");
            Assert.Contains("\"verifyDelayMs\": 350", json);
            GraphSerializer.Deserialize(json, vm);
            var restored = Assert.Single(vm.Nodes.OfType<ModbusWriteNodeViewModel>());
            Assert.Equal(350, restored.VerifyDelayMs);
            Assert.Equal(4, restored.VerifyRetryCount);

            var screenshot = Environment.GetEnvironmentVariable("TFORTIS_REGISTER_SCREENSHOT");
            if (!string.IsNullOrEmpty(screenshot))
            {
                Layout();
                view.FindControl<Nodify.NodifyEditor>("Editor")!.FitToScreen();
                Layout();
                using var frame = window.CaptureRenderedFrame();
                frame?.Save(screenshot);
            }

            GraphSerializer.Deserialize(defaultJson, vm);
            Assert.Equal(2, Assert.Single(vm.Nodes.OfType<ModbusWriteNodeViewModel>()).VerifyRetryCount);
        }
        finally { window.Close(); }
        void Layout() { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(2); Dispatcher.UIThread.RunJobs(); }
    });

    [Fact]
    public Task WriteNodeSelectsConfiguredDevicesOffline_AndKeepsReadOnlyAreaUntilEdited() => InSession(() =>
    {
        using var bus = new ModbusService();
        using var vm = new TestViewModel(bus, new SlaveManager(bus));
        var hardware = Map("Контроллер");
        hardware.Devices.Add(new DeviceDefinition { SlaveId = 11, Name = "Модуль выходов", Registers =
            { new RegisterDefinition { Address = 8, Area = ModbusArea.Coil, Name = "Выход 1", Writable = true } } });
        vm.RootGraph.Hardware = hardware;
        var node = new ModbusWriteNodeViewModel { SlaveId = 7, Address = 10, RegisterArea = ModbusArea.Input };
        vm.Nodes.Add(node);
        using var view = new GraphEditorView { DataContext = vm };
        var window = new Window { Width = 1100, Height = 850, Content = view };
        try
        {
            window.Show(); Layout();
            var input = view.GetVisualDescendants().OfType<TextBox>().Single(c => c.Name == "WriteDeviceAddressInput");
            var area = view.GetVisualDescendants().OfType<ComboBox>().Single(c => c.Name == "WriteRegisterAreaInput");
            var popup = Assert.IsType<Grid>(input.Parent).Children.OfType<Popup>().Single();
            var list = Assert.IsType<ListBox>(Assert.IsType<Border>(popup.Child).Child);
            Assert.True(input.IsEffectivelyVisible);
            Assert.Equal("7", input.Text);
            Assert.Equal("7 — Контроллер", list.SelectedItem?.ToString());
            Assert.Equal(new[] { ModbusArea.Holding, ModbusArea.Coil }, area.Items.OfType<ModbusArea>());
            Assert.Null(area.SelectedItem);
            Assert.Equal(ModbusArea.Input, node.RegisterArea);

            list.SelectedItem = list.ItemsSource!.OfType<ModbusDeviceChoice>().Single(c => c.SlaveId == 11);
            Layout();
            Assert.Equal((byte)11, node.SlaveId);
            Assert.Equal("11", input.Text);
            Assert.Equal((ushort)10, node.Address);
            Assert.Equal(ModbusArea.Input, node.RegisterArea);

            area.SelectedItem = ModbusArea.Coil;
            Layout();
            Assert.Equal(ModbusArea.Coil, node.RegisterArea);
            Assert.Equal(8, Assert.Single(node.AvailableRegisters).Address);
            input.Text = "7";
            Layout();
            Assert.Equal((byte)7, node.SlaveId);
            Assert.Equal("7", input.Text);
            Assert.Empty(node.AvailableRegisters);

            node.UseCurrentSlaveId = true;
            Layout();
            Assert.False(input.IsEffectivelyEnabled);
            Assert.Equal((byte)7, node.SlaveId);
            Assert.False(bus.IsConnected);
        }
        finally { window.Close(); }
        void Layout() { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(2); Dispatcher.UIThread.RunJobs(); }
    });

    private static HardwareConfiguration Map(string name) => new()
    {
        Devices = new() { new() { Name = name, SlaveId = 7, Registers = new()
        {
            new() { Address = 10, Name = "Выход", Writable = true },
            new() { Address = 10, Name = "Измерение", Area = ModbusArea.Input },
        } } }
    };

    private static async Task InSession(Action action)
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(GraphEditorViewTests));
        await session.Dispatch(() =>
        {
            var registry = SlaveRegistry.Instance;
            var old = registry.Slaves.ToArray(); var connected = registry.IsConnected;
            registry.Slaves.Clear(); registry.NotifyConnected(false);
            try { action(); }
            finally { registry.Slaves.Clear(); foreach (var slave in old) registry.Slaves.Add(slave); registry.NotifyConnected(connected); }
        }, CancellationToken.None);
    }
}
