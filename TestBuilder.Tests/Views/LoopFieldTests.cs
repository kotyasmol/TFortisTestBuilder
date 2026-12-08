using Avalonia;
using Avalonia.Controls;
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
    public Task ClickPinAndEditOnlySelectedFieldsOnOuterCard() => InEditor((vm, view, window) =>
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
        CheckBox Pin(NodeViewModel node, string key) => Pins(view).Single(c => c.DataContext == node && Equals(c.Tag, key));
        Click(window, Pin(first, "Min"));
        Assert.Equal(new[] { "Min" }, first.LoopFields);
        vm.UndoCommand.Execute(null);
        Layout(window);
        Assert.False(Pin(first, "Min").IsChecked);
        vm.RedoCommand.Execute(null);
        Layout(window);
        Assert.True(Pin(first, "Min").IsChecked);
        Click(window, Pin(second, "Min"));
        Click(window, Pin(second, "LiveRead"));
        vm.UndoCommand.Execute(null);
        Layout(window);
        Assert.True(Pin(second, "Min").IsChecked);
        Assert.False(Pin(second, "LiveRead").IsChecked);
        vm.RedoCommand.Execute(null);
        Layout(window);
        Capture(window, "body");
        var before = Save(vm);
        vm.GoBackGraphCommand.Execute(null);
        Layout(window);
        Assert.Equal(before, Save(vm));
        Assert.Empty(Pins(view));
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
        Layout(window);
        Assert.True(Pin(first, "Min").IsChecked);
        Click(window, Pin(first, "Min"));
        vm.GoBackGraphCommand.Execute(null);
        Layout(window);
        Assert.Equal(34, first.Min);
        Assert.Same(second, Assert.Single(loop.LoopGroups).Node);
        Assert.DoesNotContain(view.GetVisualDescendants().OfType<TextBox>(), t => t.DataContext == first);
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
            var keys = Pins(view).Where(c => c.DataContext == node).Select(c => (string)c.Tag!).ToArray();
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
        var point = control.TranslatePoint(new Point(10, control.Bounds.Height / 2), window)!.Value;
        WorkspacePageTesting.MouseDown(window, point, MouseButton.Left);
        WorkspacePageTesting.MouseUp(window, point, MouseButton.Left);
        Layout(window);
    }

    private static void Capture(Window window, string name)
    {
        if (Environment.GetEnvironmentVariable("TFORTIS_LOOP_SCREENSHOTS") is not { } folder) return;
        using var frame = window.CaptureRenderedFrame();
        frame?.Save(Path.Combine(folder, $"loop-{name}.png"));
    }
}
