using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using TestBuilder.Domain.Modbus.Models;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TestBuilder.Domain.Modbus;
using TestBuilder.Services;
using TestBuilder.Services.Modbus;
using TestBuilder.ViewModels;
using TestBuilder.ViewModels.NodifyVM;
using TestBuilder.ViewModels.StepVM;
using TestBuilder.Views;
using TestBuilder.Views.TestViews;

namespace TestBuilder.Tests.Views;

[Collection("Graph editor UI")]
public class LoopFieldTests
{
    [Fact]
    public void FieldsFollowNestedNodesThroughSaveClipboardTemplateAndRemoval()
    {
        using var bus = new ModbusService();
        using var vm = new TestViewModel(bus, new SlaveManager(bus));
        var loop = new ForEachSlaveNodeViewModel();
        var sub = new SubtestNodeViewModel();
        var inner = new ForEachSlaveNodeViewModel();
        var check = new CheckRegisterRangeNodeViewModel { Min = 30, Max = 80 };
        inner.BodyGraph.Nodes.Add(check);
        sub.BodyGraph.Nodes.Add(inner);
        loop.BodyGraph.Nodes.Add(sub);
        vm.Nodes.Add(loop);
        var before = Save(vm);
        Assert.DoesNotContain("loopFields", before);
        Assert.True(check.IsInsideLoop);
        Assert.False(loop.IsInsideLoop);
        check.SetLoopField("Min", true);
        check.SetLoopField("Max", true);
        Assert.Same(check, Assert.Single(loop.LoopGroups).Node);
        Assert.Same(check, Assert.Single(inner.LoopGroups).Node);
        var saved = Save(vm);
        Assert.Equal(FirstRunProfileKey.Create(null, before), FirstRunProfileKey.Create(null, saved));
        var template = GraphSerializer.SerializeSubtest("Пороги", loop);
        using var imported = Assert.IsType<ForEachSlaveNodeViewModel>(Assert.Single(GraphSerializer.ReadTemplate(template).Nodes));
        vm.Nodes.Add(imported);
        Assert.Equal(new[] { "Min", "Max" }, Assert.Single(imported.LoopGroups).Fields);
        vm.SelectedNodes.Add(loop);
        Assert.True(vm.CopyNodes());
        vm.PasteNodes();
        var pasted = Assert.IsType<ForEachSlaveNodeViewModel>(Assert.Single(vm.SelectedNodes));
        var copy = Assert.IsType<CheckRegisterRangeNodeViewModel>(Assert.Single(pasted.LoopGroups).Node);
        copy.Min = 12;
        copy.SetLoopField("Min", false);
        Assert.Equal(30, check.Min);
        Assert.Equal(new[] { "Min", "Max" }, check.LoopFields);
        inner.BodyGraph.Nodes.Remove(check);
        Assert.Empty(loop.LoopGroups);
        Assert.Empty(inner.LoopGroups);
        inner.BodyGraph.Nodes.Add(check);
        GraphSerializer.Deserialize(saved, vm);
        var restored = Assert.IsType<ForEachSlaveNodeViewModel>(Assert.Single(vm.Nodes));
        Assert.Equal(new[] { "Min", "Max" }, Assert.Single(restored.LoopGroups).Fields);
        Assert.Equal(saved, Save(vm));
    }

    [Fact]
    public Task LegacySubtestNamePinsExposeOneEditableName() => InEditor((vm, view, window) =>
    {
        var loop = new ForEachSlaveNodeViewModel();
        var sub = new SubtestNodeViewModel { Name = "Питание", LoopFields = ["Name", "CustomName"] };
        loop.BodyGraph.Nodes.Add(sub);
        vm.Nodes.Add(loop);
        var before = Save(vm);
        Layout(window);
        var field = Assert.Single(view.GetVisualDescendants().OfType<TextBox>().Where(t => t.DataContext == sub && t.IsEffectivelyVisible));
        Assert.Equal("Питание", field.Text);
        Assert.Equal(before, Save(vm));
        field.Text = "Нагрузка";
        Layout(window);
        Assert.Equal("Нагрузка", sub.BodyGraph.Title);
        sub.SetLoopField("CustomName", false);
        Assert.Empty(sub.DisplayedLoopFields);
    });

    [Fact]
    public Task TwoLoopsKeepIndependentModesAndTargets() => InEditor((vm, view, window) =>
    {
        DeviceDefinition Device(byte id, string name) => new()
            { SlaveId = id, Name = name, Registers = [new RegisterDefinition { Address = 100 }] };
        vm.ApplyHardware(new HardwareConfiguration { Devices =
            [Device(1, "Контроллер стенда"), Device(3, "Нагрузка EL-60 № 1"), Device(7, "Нагрузка EL-60 № 2"), Device(12, "Блок питания PS-3")] });
        var single = new ForEachSlaveNodeViewModel { Location = new Point(50, 80),
            DeviceTarget = new LoopTarget([7], false, true), RepeatCount = 3, PauseSeconds = 2 };
        var multiple = new ForEachSlaveNodeViewModel { Location = new Point(550, 80),
            DeviceTarget = new LoopTarget([3, 7], false, false), RepeatCount = 3, PauseSeconds = 2 };
        vm.Nodes.Add(single);
        vm.Nodes.Add(multiple);
        window.Height = 970;
        Layout(window);
        var editor = view.GetVisualDescendants().OfType<Nodify.NodifyEditor>().Single();
        editor.FitToScreen();
        Layout(window);
        var pickers = view.GetVisualDescendants().OfType<LoopDevicePicker>().ToArray();
        var left = pickers.Single(p => p.DataContext == single);
        var right = pickers.Single(p => p.DataContext == multiple);
        Assert.True(left.GetVisualDescendants().OfType<ComboBox>().Single().IsEffectivelyVisible);
        Assert.False(right.GetVisualDescendants().OfType<ComboBox>().Single().IsEffectivelyVisible);
        if (Environment.GetEnvironmentVariable("TFORTIS_LOOP_SCREENSHOTS") is { } folder)
        {
            var cards = new[] { left, right }.Select(p => p.GetVisualAncestors().OfType<Nodify.Node>().First()).ToArray();
            var size = new Size(cards.Sum(c => c.Bounds.Width) + 48, cards.Max(c => c.Bounds.Height) + 24);
            using var image = new Avalonia.Media.Imaging.RenderTargetBitmap(PixelSize.FromSize(size, 1));
            using (var drawing = image.CreateDrawingContext())
            {
                double x = 12;
                foreach (var card in cards)
                {
                    drawing.DrawRectangle(new Avalonia.Media.VisualBrush(card) { Stretch = Avalonia.Media.Stretch.Fill },
                        null, new Rect(new Point(x, 12), card.Bounds.Size));
                    x += card.Bounds.Width + 24;
                }
            }
            image.Save(Path.Combine(folder, "loop-modes.png"));
        }
        Click(window, left.GetVisualDescendants().OfType<Button>().Single(b => b.Command == single.ChooseMultipleDevicesCommand));
        Assert.False(single.IsSingleDevice);
        Assert.Equal(new byte[] { 7 }, single.DeviceIds);
        Assert.False(multiple.IsSingleDevice);
        Assert.Equal(new byte[] { 3, 7 }, multiple.DeviceIds);
    });

    [Theory]
    [InlineData("Цикл For")]
    [InlineData("Запись по устройствам")]
    [InlineData("Проверка по устройствам")]
    public Task DeviceGridKeepsTwoColumnsAndBoundsCardHeightAsHardwareChanges(string nodeType) => InEditor((vm, view, window) =>
    {
        vm.AddNodeAtLocation(nodeType, new Point(40, 40));
        var loop = Assert.Single(vm.Nodes.OfType<ForEachSlaveNodeViewModel>());
        loop.ChooseMultipleDevicesCommand.Execute(null);

        Size SizeWithDevices(int count)
        {
            var devices = Enumerable.Range(1, count).Select(id => new DeviceDefinition
            {
                SlaveId = (byte)id,
                Name = $"Модуль {id}",
                Registers = [new RegisterDefinition { Address = 100 }]
            }).ToList();
            vm.ApplyHardware(new HardwareConfiguration { Devices = devices });
            Layout(window);
            var picker = Assert.Single(view.GetVisualDescendants().OfType<LoopDevicePicker>());
            var card = picker.GetVisualAncestors().OfType<Nodify.Node>().First();
            var rows = picker.GetVisualDescendants().OfType<ToggleButton>()
                .Where(button => button.DataContext is LoopDeviceRow && button.IsEffectivelyVisible).ToArray();
            Assert.Equal(Math.Min(12, count), rows.Length);
            Assert.Equal(loop.DeviceRows.Take(rows.Length).Select(r => r.Id), rows.Select(b => ((LoopDeviceRow)b.DataContext!).Id));
            var first = rows[0].TranslatePoint(default, card)!.Value;
            var second = rows[1].TranslatePoint(default, card)!.Value;
            Assert.Equal(first.Y, second.Y);
            Assert.True(second.X >= first.X + rows[0].Bounds.Width);
            var last = rows[^1];
            var bottom = last.TranslatePoint(new Point(0, last.Bounds.Height), card)!.Value.Y;
            var selectAll = picker.GetVisualDescendants().OfType<Button>().Single(button => button.Command == loop.SelectAllDevicesCommand);
            Assert.InRange(bottom, 1, selectAll.TranslatePoint(default, card)!.Value.Y);
            Assert.InRange(bottom - first.Y, 1, 6 * 37);
            return card.Bounds.Size;
        }

        var eight = SizeWithDevices(8);
        var fourteen = SizeWithDevices(14);
        Assert.Equal(eight.Width, fourteen.Width);
        Assert.Equal(fourteen, SizeWithDevices(247));
        loop.NextDevicePageCommand.Execute(null);
        Assert.Equal((byte)13, loop.VisibleDeviceRows[0].Id);
        Assert.Equal(eight, SizeWithDevices(8));
        Assert.False(loop.HasDevicePages);
        Assert.False(loop.PreviousDevicePageCommand.CanExecute(null));
    });

    [Fact]
    public Task DeviceSwitchesFollowTheStandAndProfileWithoutChangingSelection() => InEditor((vm, view, window) =>
    {
        using var bus = new ModbusService();
        var registry = SlaveRegistry.Instance;
        var previous = new System.Collections.ObjectModel.ObservableCollection<SlaveModelBase>(registry.Slaves);
        var connected = registry.IsConnected;
        try
        {
            registry.NotifyConnected(false);
            var loop = (ForEachSlaveNodeViewModel)vm.AvailableNodes.Single(n => n.GetType() == typeof(ForEachSlaveNodeViewModel)).Clone();
            loop.Location = new Point(180, 90);
            loop.BodyGraph.Nodes.Add(new CheckRegisterRangeNodeViewModel
                { CustomName = "Питание", UseCurrentSlaveId = true, LoopFields = ["Min", "Max"], Min = 10, Max = 20 });
            vm.Nodes.Add(loop);
            Layout(window);
            Assert.Empty(loop.DeviceRows);
            DeviceDefinition Device(byte id, string name) => new()
                { SlaveId = id, Name = name, Registers = [new RegisterDefinition { Address = 100 }] };
            var devices = new[] { Device(7, "Нагрузка EL-60 № 2"), Device(1, "Контроллер стенда"),
                Device(3, "Нагрузка EL-60 № 1"), Device(12, "Блок питания PS-3") };
            vm.ApplyHardware(new HardwareConfiguration { Devices = devices.ToList() });
            Layout(window);
            var picker = view.GetVisualDescendants().OfType<LoopDevicePicker>().Single();
            ToggleButton Switch(int id) => picker.GetVisualDescendants().OfType<ToggleButton>()
                .Single(c => c.DataContext is LoopDeviceRow r && r.Id == id);
            Assert.Equal(new byte[] { 1, 3, 7, 12 }, loop.DeviceRows.Select(r => r.Id));
            Assert.Empty(loop.DeviceIds);
            var one = picker.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "Одно устройство"));
            var many = picker.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "Несколько устройств"));
            var single = picker.GetVisualDescendants().OfType<ComboBox>().Single();
            Assert.True(single.IsEffectivelyVisible);
            Assert.Null(single.SelectedItem);
            Assert.DoesNotContain(picker.GetVisualDescendants().OfType<ToggleButton>(), c => c.DataContext is LoopDeviceRow && c.IsEffectivelyVisible);
            Click(window, many);
            Assert.True(Switch(3).IsEffectivelyVisible);
            Assert.False(single.IsEffectivelyVisible);
            Click(window, Switch(3));
            Click(window, Switch(7));
            Assert.Equal(new byte[] { 3, 7 }, loop.SelectedSlaveIds);
            vm.UndoCommand.Execute(null);
            Layout(window);
            Assert.True(Switch(3).IsChecked);
            Assert.False(Switch(7).IsChecked);
            vm.RedoCommand.Execute(null);
            Layout(window);
            Assert.True(Switch(7).IsChecked);
            var before = Save(vm);
            registry.SyncSlaves(new(devices.Select(d => new ConfiguredSlaveModel(d, bus))));
            registry.NotifyConnected(true);
            Layout(window);
            Assert.Equal("На стенде", loop.DeviceSource);
            Assert.Equal(before, Save(vm));
            view.GetVisualDescendants().OfType<Nodify.NodifyEditor>().Single().FitToScreen();
            Layout(window);
            Capture(window, "devices");
            var count = view.GetVisualDescendants().OfType<NumericUpDown>().Single(c => c.Name == "LoopRepeatCount");
            var plus = view.GetVisualDescendants().OfType<Button>().Single(b => b.Command == loop.IncreaseCountCommand);
            var pause = view.GetVisualDescendants().OfType<NumericUpDown>().Single(c => c.Name == "LoopPauseSeconds");
            Assert.False(pause.IsEffectivelyVisible);
            Click(window, plus);
            Click(window, plus);
            Assert.Equal(3m, count.Value);
            Assert.True(pause.IsEffectivelyVisible);
            pause.Value = 2m;
            Layout(window);
            Assert.Equal(2000, loop.RepeatDelayMs);
            Assert.Contains("Всего 6 раз", loop.RunSummary);
            view.GetVisualDescendants().OfType<Nodify.NodifyEditor>().Single().FitToScreen();
            Layout(window);
            Capture(window, "repeats");
            Click(window, one);
            Assert.True(single.IsEffectivelyVisible);
            Assert.Null(single.SelectedItem);
            Assert.Throws<InvalidOperationException>(loop.ValidateDeviceSelection);
            Click(window, single);
            Assert.True(single.IsDropDownOpen);
            var menu = single.GetVisualDescendants().OfType<Popup>().Single();
            var option = menu.Child!.GetVisualDescendants().OfType<ComboBoxItem>()
                .Single(c => c.DataContext is LoopDeviceChoice { Id: 7 });
            Click(window, option);
            Assert.False(single.IsDropDownOpen);
            Assert.Equal(new byte[] { 7 }, loop.DeviceIds);
            Assert.Equal("ID 7 — 3 раза.", loop.RunSummary);
            Assert.True(one.Classes.Contains("active"));
            Assert.False(many.Classes.Contains("active"));
            view.GetVisualDescendants().OfType<Nodify.NodifyEditor>().Single().FitToScreen();
            Layout(window);
            Capture(window, "single-device");
            Click(window, many);
            Assert.Equal(new byte[] { 3, 7 }, loop.DeviceIds);
            vm.UndoCommand.Execute(null);
            Layout(window);
            Assert.Equal((byte)7, Assert.IsType<LoopDeviceChoice>(single.SelectedItem).Id);
            vm.RedoCommand.Execute(null);
            Layout(window);
            Assert.Equal(new byte[] { 3, 7 }, loop.DeviceIds);
            view.GetVisualDescendants().OfType<Nodify.NodifyEditor>().Single().FitToScreen();
            Layout(window);
            Capture(window, "multiple-devices");
            var timeout = view.GetVisualDescendants().OfType<NumericUpDown>().Single(c => c.Name == "LoopRetryTimeout");
            Assert.False(timeout.IsEffectivelyVisible);
            var retry = view.GetVisualDescendants().OfType<CheckBox>().Single(c => Equals(c.Content, "Повторять до первого успеха"));
            Click(window, retry);
            Assert.True(timeout.IsEffectivelyVisible);
            Assert.Equal(60m, timeout.Value);
            foreach (var field in new[] { count, pause, timeout })
            {
                var input = Assert.Single(field.GetVisualDescendants().OfType<TextBox>());
                Assert.Equal(Avalonia.Media.TextAlignment.Center, input.TextAlignment);
                Assert.Equal(Avalonia.Layout.VerticalAlignment.Center, input.VerticalContentAlignment);
                Assert.Equal(input.Padding.Top, input.Padding.Bottom);
                Assert.Equal(input.Padding.Left, input.Padding.Right);
            }
            timeout.Value = 20m;
            Layout(window);
            Assert.Equal(20, loop.RetryTimeoutSeconds);
            Assert.Contains("20 с", loop.RunSummary);
            Assert.Contains("выход «Нет»", loop.RunSummary);
            loop.StopOnError = false;
            Assert.Contains("следующему ID", loop.RunSummary);
            loop.StopOnError = true;
            view.GetVisualDescendants().OfType<Nodify.NodifyEditor>().Single().FitToScreen();
            Layout(window);
            Capture(window, "timeout");
            Assert.DoesNotContain("Всего", loop.RunSummary);
            before = Save(vm);
            window.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
            Layout(window);
            Capture(window, "repeats-dark");
            registry.SyncSlaves(new() { new ConfiguredSlaveModel(Device(3, "Новая нагрузка"), bus),
                new ConfiguredSlaveModel(Device(20, "Датчик"), bus) });
            Layout(window);
            Assert.Equal("Новая нагрузка", loop.DeviceRows.Single(r => r.Id == 3).Name);
            Assert.True(Switch(3).IsChecked);
            Assert.False(Switch(20).IsChecked);
            Assert.True(loop.DeviceRows.Single(r => r.Id == 7).Missing);
            Assert.Throws<InvalidOperationException>(loop.ValidateDeviceSelection);
            Assert.Equal(before, Save(vm));
            Click(window, one);
            Assert.True(Assert.IsType<LoopDeviceChoice>(single.SelectedItem).Missing);
            Assert.Throws<InvalidOperationException>(loop.ValidateDeviceSelection);
            var missing = Save(vm);
            registry.SyncSlaves(new(devices.Select(d => new ConfiguredSlaveModel(d, bus))));
            Layout(window);
            Assert.Equal((byte)7, loop.SingleDevice?.Id);
            Assert.False(loop.SingleDevice!.Missing);
            Assert.Equal(loop.SingleDevice, single.SelectedItem);
            Assert.Equal(missing, Save(vm));
            loop.ValidateDeviceSelection();
            Click(window, many);
            Assert.Equal(before, Save(vm));
            Click(window, Switch(7));
            loop.ValidateDeviceSelection();
            registry.NotifyConnected(false);
            Layout(window);
            Assert.Equal("Из профиля", loop.DeviceSource);
            Assert.False(Switch(7).IsChecked);
            Click(window, picker.GetVisualDescendants().OfType<Button>().Single(c => Equals(c.Content, "Все")));
            Assert.Equal(new byte[] { 1, 3, 7, 12 }, loop.DeviceIds);
            Click(window, picker.GetVisualDescendants().OfType<Button>().Single(c => Equals(c.Content, "Снять все")));
            Assert.Empty(loop.DeviceIds);
            Click(window, one);
            Assert.Equal((byte)7, Assert.IsType<LoopDeviceChoice>(single.SelectedItem).Id);
            single.SelectedItem = loop.SingleDeviceOptions.Single(d => d.Id == null);
            Layout(window);
            Assert.True(loop.RepeatOnSameSlave);
            Assert.Empty(loop.DeviceIds);
            loop.ValidateDeviceSelection();
            Click(window, many);
            Assert.False(loop.RepeatOnSameSlave);
            Assert.Empty(loop.DeviceIds);
            vm.IsConnecting = true;
            Layout(window);
            Assert.False(one.IsEffectivelyEnabled);
            Assert.False(many.IsEffectivelyEnabled);
            Assert.False(single.IsEffectivelyEnabled);
            Assert.False(Switch(3).IsEffectivelyEnabled);
            Assert.False(plus.IsEffectivelyEnabled);
            Assert.False(pause.IsEffectivelyEnabled);
            vm.IsConnecting = false;
            vm.ApplyHardware(new HardwareConfiguration { Devices = Enumerable.Range(1, 24)
                .Select(id => Device((byte)id, $"Нагрузка № {id}")).ToList() });
            Layout(window);
            view.GetVisualDescendants().OfType<Nodify.NodifyEditor>().Single().FitToScreen();
            Layout(window);
            Click(window, Switch(1));
            Capture(window, "devices-paged");
            var firstPage = Save(vm);
            var next = picker.GetVisualDescendants().OfType<Button>().Single(b => b.Command == loop.NextDevicePageCommand);
            var previousPage = picker.GetVisualDescendants().OfType<Button>().Single(b => b.Command == loop.PreviousDevicePageCommand);
            Click(window, next);
            Assert.Equal(firstPage, Save(vm));
            Assert.False(next.IsEffectivelyEnabled);
            Assert.DoesNotContain(Switch(24).GetVisualAncestors().TakeWhile(v => v != picker), v => v is ScrollViewer);
            Click(window, Switch(24));
            Assert.Equal(new byte[] { 1, 24 }, loop.DeviceIds);
            Click(window, previousPage);
            Assert.True(Switch(1).IsChecked);
            Click(window, picker.GetVisualDescendants().OfType<Button>().Single(c => Equals(c.Content, "Все")));
            Assert.Equal(24, loop.DeviceIds.Length);
            Click(window, picker.GetVisualDescendants().OfType<Button>().Single(c => Equals(c.Content, "Снять все")));
            Assert.Empty(loop.DeviceIds);
        }
        finally
        {
            registry.SyncSlaves(previous);
            registry.NotifyConnected(connected);
        }
    });

    [Fact]
    public Task RangeLimitsShareOneRowOnlyWhenBothArePinned() => InEditor((vm, view, window) =>
    {
        var loop = new ForEachSlaveNodeViewModel { Location = new Point(90, 90), SelectedSlaveIds = [7] };
        var register = new CheckRegisterRangeNodeViewModel
            { CustomName = "Питание", LoopFields = ["Min", "Max"], Min = 10, Max = 20 };
        var variable = new CheckVariableRangeNodeViewModel
            { CustomName = "Температура", LoopFields = ["Max", "Min"], Min = -40, Max = 85 };
        loop.BodyGraph.Nodes.Add(register);
        loop.BodyGraph.Nodes.Add(variable);
        vm.Nodes.Add(loop);
        var before = Save(vm);
        Layout(window);
        Assert.Equal(before, Save(vm));

        TextBox Limit(NodeViewModel node, string key) => view.GetVisualDescendants().OfType<Grid>()
            .Single(row => row.DataContext == node && LoopField.GetKey(row) == key).Children.OfType<TextBox>().Single();
        foreach (var node in new NodeViewModel[] { register, variable })
        {
            var low = Limit(node, "Min");
            var high = Limit(node, "Max");
            var left = low.TranslatePoint(default, view)!.Value;
            var right = high.TranslatePoint(default, view)!.Value;
            Assert.Equal(left.Y, right.Y, 2);
            Assert.True(left.X < right.X);
            Assert.True(low.Bounds.Width > 60 && high.Bounds.Width > 60);
        }
        var pairedWidth = Limit(register, "Max").Bounds.Width;
        Limit(register, "Min").Text = "12";
        Limit(variable, "Max").Text = "90";
        Layout(window);
        Assert.Equal(12, register.Min);
        Assert.Equal(20, register.Max);
        Assert.Equal(-40, variable.Min);
        Assert.Equal(90, variable.Max);
        register.SetLoopField("Min", false);
        Layout(window);
        Assert.True(Limit(register, "Max").Bounds.Width > pairedWidth * 2);
        Assert.Equal(12, register.Min);
    });

    [Fact]
    public Task ChooseFieldsAndEditOnlySelectedValuesOnOuterCard() => InEditor((vm, view, window) =>
    {
        var loop = new ForEachSlaveNodeViewModel();
        var first = new CheckRegisterRangeNodeViewModel { Location = new Point(320, 90), Min = 11, Max = 64, CustomName = "Питание" };
        var second = new CheckRegisterRangeNodeViewModel { Location = new Point(810, 90), Min = 11, Max = 84, CustomName = "Сигнал" };
        loop.BodyGraph.Nodes.Add(first);
        loop.BodyGraph.Nodes.Add(second);
        vm.Nodes.Add(loop);
        Layout(window);
        Assert.Empty(Pins(view));
        vm.OpenCompositeNodeBodyCommand.Execute(loop);
        Layout(window);
        Assert.Empty(Pins(view));
        var menu = Open(window, view, first);
        CheckBox Pin(string key) => Pins(menu).Single(c => Equals(c.Tag, key));
        Click(window, Pin("Min"));
        Assert.Equal(new[] { "Min" }, first.LoopFields);
        vm.UndoCommand.Execute(null);
        Layout(window);
        Assert.False(Pin("Min").IsChecked);
        vm.RedoCommand.Execute(null);
        Layout(window);
        Assert.True(Pin("Min").IsChecked);
        Click(window, ButtonIn(menu, "CloseSelection"));
        menu = Open(window, view, second);
        Click(window, Pin("Min"));
        Click(window, Pin("LiveRead"));
        vm.UndoCommand.Execute(null);
        Layout(window);
        Assert.True(Pin("Min").IsChecked);
        Assert.False(Pin("LiveRead").IsChecked);
        vm.RedoCommand.Execute(null);
        Layout(window);
        Assert.Equal("2", Picker(view, second).FindControl<TextBlock>("Count")!.Text);
        Assert.False(second.LiveRead);
        Capture(TopLevel.GetTopLevel(menu)!, "picker");
        Click(window, ButtonIn(menu, "ClearSelection"));
        Assert.Empty(second.LoopFields);
        Assert.Equal(11, second.Min);
        vm.UndoCommand.Execute(null);
        Layout(window);
        Assert.Equal(new[] { "Min", "LiveRead" }, second.LoopFields);
        Click(window, ButtonIn(menu, "CloseSelection"));
        Capture(window, "body");
        var before = Save(vm);
        vm.GoBackGraphCommand.Execute(null);
        Layout(window);
        Assert.Equal(before, Save(vm));
        Assert.Empty(Pins(view));
        Assert.Empty(view.GetVisualDescendants().OfType<LoopFieldPicker>());
        Capture(window, "outside");
        TextBox Input(NodeViewModel source) => view.GetVisualDescendants().OfType<TextBox>().Single(t => t.DataContext == source);
        Assert.Equal("11", Input(first).Text);
        Input(second).Text = "25";
        Layout(window);
        Assert.Equal(25, second.Min);
        Assert.Same(second, loop.LoopGroups[1].Node);
        Assert.Equal(11, first.Min);
        Assert.Equal(84, second.Max);
        vm.UndoCommand.Execute(null);
        Layout(window);
        Assert.Same(vm.RootGraph, vm.CurrentGraph);
        Assert.Equal("11", Input(second).Text);
        vm.RedoCommand.Execute(null);
        Layout(window);
        Assert.Equal("25", Input(second).Text);
        var live = view.GetVisualDescendants().OfType<CheckBox>().Single(c => c.DataContext == second);
        Click(window, live);
        Assert.True(second.LiveRead);
        Input(first).Text = "abc";
        Layout(window);
        Assert.False(vm.CheckEditorInputs());
        Input(first).Text = "34";
        Layout(window);
        Assert.True(vm.CheckEditorInputs());
        vm.OpenCompositeNodeBodyCommand.Execute(loop);
        window.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
        Layout(window);
        menu = Open(window, view, first);
        Assert.True(Pin("Min").IsChecked);
        Capture(TopLevel.GetTopLevel(menu)!, "picker-dark");
        Click(window, Pin("Min"));
        Click(window, ButtonIn(menu, "CloseSelection"));
        vm.GoBackGraphCommand.Execute(null);
        Layout(window);
        Assert.Equal(34, first.Min);
        Assert.Same(second, Assert.Single(loop.LoopGroups).Node);
        Assert.DoesNotContain(view.GetVisualDescendants().OfType<TextBox>(), t => t.DataContext == first);
    });

    [Fact]
    public Task HiddenSelectionsCanBeRemovedAndRunningLocksTheMenu() => InEditor((vm, view, window) =>
    {
        var loop = new ForEachSlaveNodeViewModel();
        var write = new ModbusWriteNodeViewModel { Location = new Point(320, 90), VerifyDelayMs = 450, LoopFields = ["VerifyDelayMs"] };
        loop.BodyGraph.Nodes.Add(write);
        vm.Nodes.Add(loop);
        vm.OpenCompositeNodeBodyCommand.Execute(loop);
        Layout(window);
        var menu = Open(window, view, write);
        var delay = Pins(menu).Single(c => Equals(c.Tag, "VerifyDelayMs"));
        Assert.True(delay.IsChecked);
        Assert.Contains("скрыто", Assert.IsType<TextBlock>(delay.Content).Text);
        Click(window, delay);
        Assert.False(delay.IsVisible);
        Assert.Empty(write.LoopFields);
        Assert.Equal(450, write.VerifyDelayMs);
        Assert.False(ButtonIn(menu, "ClearSelection").IsEffectivelyEnabled);
        Click(window, Pins(menu).Single(c => Equals(c.Tag, "CustomName")));
        Assert.Equal(new[] { "CustomName" }, write.LoopFields);
        vm.IsConnecting = true;
        Layout(window);
        Assert.False(Picker(view, write).IsEffectivelyEnabled);
        Assert.False(menu.IsEffectivelyEnabled);
    });

    [Fact]
    public Task ProjectedEditorsKeepVisibilitySelectorsAndIndependentPairedValues() => InEditor((vm, view, window) =>
    {
        var loop = new ForEachSlaveNodeViewModel();
        var write = new ModbusWriteNodeViewModel { LoopFields = ["VerifyWrite", "VerifyDelayMs", "Address", "RegisterArea"] };
        var serial = new GetSerialNumberFromServerNodeViewModel { LoopFields = ["RetryDelayMs"], RetryCount = 7, RetryDelayMs = 123 };
        loop.BodyGraph.Nodes.Add(write);
        loop.BodyGraph.Nodes.Add(serial);
        vm.Nodes.Add(loop);
        Layout(window);
        var delay = view.GetVisualDescendants().OfType<NumericUpDown>().Single(c => c.DataContext == write);
        Assert.False(delay.IsEffectivelyVisible);
        var verify = view.GetVisualDescendants().OfType<CheckBox>().Single(c => c.DataContext == write);
        Click(window, verify);
        Assert.True(delay.IsEffectivelyVisible);
        delay.Value = 650;
        var address = view.GetVisualDescendants().OfType<TextBox>().Single(c => c.Name == "WriteRegisterAddressInput");
        address.Text = "150";
        var area = view.GetVisualDescendants().OfType<ComboBox>().Single(c => c.DataContext == write);
        area.SelectedItem = ModbusArea.Coil;
        var retry = view.GetVisualDescendants().OfType<TextBox>().Single(c => c.DataContext == serial);
        Assert.Equal("123", retry.Text);
        retry.Text = "321";
        Layout(window);
        Assert.Equal(7, serial.RetryCount);
        Assert.Equal(321, serial.RetryDelayMs);
        Assert.Equal(650, write.VerifyDelayMs);
        Assert.Equal(150, write.Address);
        Assert.Equal(ModbusArea.Coil, write.RegisterArea);
        vm.IsConnecting = true;
        Layout(window);
        Assert.False(verify.IsEffectivelyEnabled);
        Assert.False(delay.IsEffectivelyEnabled);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task RegisterListCanBeEditedAndUndoneOnItsCard(bool write) => InEditor((vm, view, window) =>
    {
        var title = write ? "Запись по устройствам" : "Проверка по устройствам";
        vm.AddNodeAtLocation(title, new Point(40, 40));
        var loop = Assert.Single(vm.Nodes.OfType<RegisterLoopNodeViewModel>());
        Layout(window);
        var editor = Assert.Single(view.GetVisualDescendants().OfType<RegisterRowsEditor>());
        var add = editor.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, loop.AddRowCaption));
        Click(window, add);
        var row = Assert.Single(loop.RegisterRows);
        var inputs = editor.GetVisualDescendants().OfType<NumericUpDown>().ToArray();
        NumericUpDown Field(string label) => inputs.Single(c => Avalonia.Automation.AutomationProperties.GetName(c) == label);
        Field("Адрес регистра").Value = 120;
        Field(write ? "Значение для записи" : "Минимум").Value = 10;
        if (!write) Field("Максимум").Value = 20;
        vm.UndoCommand.Execute(null);
        Assert.Same(vm.RootGraph, vm.CurrentGraph);
        if (row is CheckRegisterRangeNodeViewModel check) { Assert.Equal(120, check.Address); Assert.Equal(0, check.Max); }
        else { var w = Assert.IsType<ModbusWriteNodeViewModel>(row); Assert.Equal(120, w.Address); Assert.Equal(0, w.Value); }
        vm.RedoCommand.Execute(null);
        Layout(window);
        if (row is ModbusWriteNodeViewModel writeRow)
        {
            var retries = Field("Повторных проверок");
            Assert.False(retries.IsEffectivelyVisible);
            Click(window, editor.GetVisualDescendants().OfType<CheckBox>().Single(c => Equals(c.Content, "Проверить запись")));
            Assert.True(retries.IsEffectivelyVisible);
            retries.Value = 0;
            Assert.Equal(0, writeRow.VerifyRetryCount);
            vm.UndoCommand.Execute(null);
            Assert.Equal(2, writeRow.VerifyRetryCount);
        }
        var remove = editor.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "Удалить"));
        Click(window, remove);
        Assert.Empty(loop.RegisterRows);
        vm.UndoCommand.Execute(null);
        Assert.Same(row, Assert.Single(loop.RegisterRows));
        Assert.True(loop.HasSupportedBody());
        Layout(window);
        Assert.DoesNotContain(view.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, "Редактировать тело") && b.IsEffectivelyVisible);
        vm.IsTestRunning = true;
        Layout(window);
        Assert.False(editor.IsEffectivelyEnabled);
        vm.IsTestRunning = false;
    });

    [Fact]
    public Task EveryEditableNodeCanProjectItsFieldsWithoutChangingValues() => InEditor((vm, view, window) =>
    {
        var loop = new ForEachSlaveNodeViewModel();
        vm.Nodes.Add(loop);
        foreach (var sample in vm.AvailableNodes.Where(n => n is not (StartNodeViewModel or EndNodeViewModel)))
        {
            var node = sample.Clone();
            loop.BodyGraph.Nodes.Add(node);
            vm.OpenCompositeNodeBodyCommand.Execute(loop);
            Layout(window);
            var trigger = Picker(view, node).FindControl<Button>("Trigger")!;
            var flyout = Assert.IsType<Flyout>(trigger.Flyout);
            flyout.ShowAt(trigger);
            Layout(window);
            var menu = Assert.IsType<Grid>(flyout.Content);
            var choices = Pins(menu).ToArray();
            foreach (var choice in choices)
            {
                var caption = Assert.IsType<TextBlock>(choice.Content).Text;
                Assert.True(!string.IsNullOrWhiteSpace(caption) && !caption.StartsWith("Параметр"),
                    $"{node.GetType().Name} {choice.Tag} missing caption");
            }
            var keys = choices.Select(c => (string)c.Tag!).Where(key => !LoopField.Options.Any(o => o.Key == key)).ToArray();
            flyout.Hide();
            Layout(window);
            Assert.True(keys.Any(key => key != "RunOnlyOnFirstRun"), node.GetType().Name);
            if (node is not LabelNodeViewModel)
            {
                foreach (var input in view.GetVisualDescendants().OfType<Control>().Where(c => c.DataContext == node &&
                             c is TextBox { IsReadOnly: false } or CheckBox or ComboBox or NumericUpDown or PrinterPicker &&
                             !c.Classes.Contains("loopFieldToggle")))
                {
                    Assert.True(input.GetVisualAncestors().Prepend(input).OfType<Control>().Any(c => LoopField.GetKey(c) != null),
                        $"Missing loop field in {node.GetType().Name} for {input.GetType().Name} {input.Name}");
                }
            }
            Assert.Equal(keys.Length, keys.Distinct().Count());
            node.LoopFields = keys;
            var before = Save(vm);
            vm.GoBackGraphCommand.Execute(null);
            Layout(window);
            Assert.True(Save(vm) == before, node.GetType().Name);
            var projected = view.GetVisualDescendants().OfType<Control>().Where(c => c.DataContext == node).ToList();
            Assert.Contains(projected, c => c is TextBox or ComboBox or CheckBox);
            if (node is not LabelNodeViewModel)
                Assert.Equal(keys.Order(), projected.Select(LoopField.GetKey).OfType<string>().Order());
            loop.BodyGraph.Nodes.Remove(node);
            node.Dispose();
        }
    });

    private static LoopFieldPicker Picker(Control view, NodeViewModel node) =>
        view.GetVisualDescendants().OfType<LoopFieldPicker>().Single(p => p.DataContext == node);
    private static Button ButtonIn(Control menu, string name) =>
        menu.GetVisualDescendants().OfType<Button>().Single(b => b.Name == name);
    private static Grid Open(Window window, Control view, NodeViewModel node)
    {
        var trigger = Picker(view, node).FindControl<Button>("Trigger")!;
        Click(window, trigger);
        var flyout = Assert.IsType<Flyout>(trigger.Flyout);
        Assert.True(flyout.IsOpen);
        return Assert.IsType<Grid>(flyout.Content);
    }

    private static IEnumerable<CheckBox> Pins(Control view) =>
        view.GetVisualDescendants().OfType<CheckBox>().Where(c => c.Classes.Contains("loopFieldToggle"));
    private static string Save(TestViewModel vm) => GraphSerializer.Serialize(vm, "Пороги", DateTimeOffset.UnixEpoch, "Пороги");
    private static async Task InEditor(Action<TestViewModel, GraphEditorView, Window> action)
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(GraphEditorViewTests));
        await session.Dispatch(() =>
        {
            using var bus = new ModbusService();
            using var vm = new TestViewModel(bus, new SlaveManager(bus));
            using var view = new GraphEditorView { DataContext = vm };
            var window = new Window { Width = 1450, Height = 1100, Content = view };
            try { window.Show(); action(vm, view, window); }
            finally { window.Close(); }
        }, default);
    }

    private static void Layout(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Click(Window window, Control control)
    {
        Assert.True(control.IsEffectivelyVisible);
        control.BringIntoView();
        Layout(window);
        var top = TopLevel.GetTopLevel(control)!;
        var point = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), top)!.Value;
        HeadlessWindowExtensions.MouseDown(top, point, MouseButton.Left);
        HeadlessWindowExtensions.MouseUp(top, point, MouseButton.Left);
        Layout(window);
    }

    private static void Capture(TopLevel window, string name)
    {
        if (Environment.GetEnvironmentVariable("TFORTIS_LOOP_SCREENSHOTS") is not { } folder) return;
        using var frame = window.CaptureRenderedFrame();
        frame?.Save(Path.Combine(folder, $"loop-{name}.png"));
    }
}
