using TestBuilder.Domain.Execution;
using TestBuilder.Domain.Modbus;
using TestBuilder.Domain.Monitoring;
using TestBuilder.Services;
using TestBuilder.Services.Graph;
using TestBuilder.Services.Modbus;
using TestBuilder.Tests.Support;
using TestBuilder.ViewModels;
using TestBuilder.ViewModels.StepVM;

namespace TestBuilder.Tests.StepTests;

[Collection("Graph editor UI")]
public class LoopDeviceTests
{
    [Fact]
    public async Task CompiledLoopUsesOnlySelectedIdsForExecutionReportsAndParallelChecks()
    {
        using var bus = new ModbusService();
        using var compiler = new GraphCompiler(bus, NullLogger.Instance);
        using var vm = new TestViewModel(bus, new SlaveManager(bus));
        var loop = new ForEachSlaveNodeViewModel { SelectedSlaveIds = [9, 2, 9, 5] };
        vm.Nodes.Add(loop);
        var body = loop.BodyGraph;
        var check = new CheckRegisterRangeNodeViewModel
        {
            UseCurrentSlaveId = true, Address = 100, Min = 1, Max = 10, ResultVariableName = "Power.{slaveId}"
        };
        body.Nodes.Add(check);
        body.Connections.Add(new(body.Nodes.OfType<BodyStartNodeViewModel>().Single().Output[0], check.Input[0]));
        body.Connections.Add(new(check.Output[0], body.Nodes.OfType<BodyEndNodeViewModel>().Single().Input[0]));

        var ids = new byte[] { 2, 5, 9 };
        Assert.Equal(ids, ParallelResourceValidator.GetLoopSlaves(loop, null));
        var sources = ReportSourceCatalog.Collect(vm.RootGraph, ReportSourceKind.Variable);
        Assert.Equal(ids.Select(id => $"Power.{id}.Value"), sources.Where(k => k.StartsWith("Power.") && k.EndsWith(".Value")));
        var graph = compiler.Compile(vm.RootGraph, loop, singleNode: true);
        loop.SelectedSlaveIds = [4];
        var context = new TestContext(new RegisterState()) { CurrentSlaveId = 12 };
        context.SetVariable("slaveId", (byte)12);
        foreach (var id in ids) context.RegisterState.Update(id, 100, id);
        Assert.Equal(ExecutionStatus.Completed, await new TestExecutor().ExecuteAsync(graph.StartNode, context, default));
        Assert.Equal(ids.Select(id => $"Power.{id}.Value"), context.Variables.Keys.Where(k => k.EndsWith(".Value")).Order());
        Assert.Equal((byte)12, context.CurrentSlaveId);
        Assert.Equal((byte)12, context.Variables["slaveId"]);
        loop.SelectedSlaveIds = [];
        Assert.Contains("выберите", Assert.Throws<InvalidOperationException>(() => compiler.Compile(vm.RootGraph, loop, true)).Message);
        Assert.Throws<InvalidOperationException>(() => GraphCompiler.ValidateRunConnections(vm.RootGraph, null, null));
        loop.RepeatOnSameSlave = true;
        GraphCompiler.ValidateRunConnections(vm.RootGraph, null, null);
    }

    [Fact]
    public void NewRepeatCountIsVersionedAndOldHiddenCountsStayInactive()
    {
        using var bus = new ModbusService();
        using var vm = new TestViewModel(bus, new SlaveManager(bus));
        var loop = new ForEachSlaveNodeViewModel { SelectedSlaveIds = [3, 7], RepeatCount = 3, PauseSeconds = 1.25m };
        vm.Nodes.Add(loop);
        string Save() => GraphSerializer.Serialize(vm, "Цикл", DateTimeOffset.UnixEpoch, "Цикл");
        var saved = Save();
        Assert.Contains("For Slaves (per device v1)", saved);
        GraphSerializer.Deserialize(saved, vm);
        Assert.Equal(saved, Save());
        var restored = Assert.IsType<ForEachSlaveNodeViewModel>(Assert.Single(vm.Nodes));
        Assert.Equal(3, restored.RepeatCount);
        Assert.Equal(1250, restored.RepeatDelayMs);
        Assert.Equal("ID 3 → ID 7. На каждом 3 раза. Всего 6 раз.", restored.RunSummary);
        var old = saved.Replace("For Slaves (per device v1)", "For Slaves (selection v1)");
        GraphSerializer.Deserialize(old, vm);
        restored = Assert.IsType<ForEachSlaveNodeViewModel>(Assert.Single(vm.Nodes));
        Assert.Equal(1, restored.RepeatCount);
        Assert.Equal(old, Save());
        restored.IncreaseCountCommand.Execute(null);
        Assert.Contains("Всего 4 раза", restored.RunSummary);
        vm.UndoCommand.Execute(null);
        Assert.Equal(old, Save());
    }

    [Fact]
    public async Task CompiledDeadlineCancelsOperatorConfirmationWithoutStoppingTheWholeRun()
    {
        using var bus = new ModbusService();
        using var compiler = new GraphCompiler(bus, NullLogger.Instance);
        using var vm = new TestViewModel(bus, new SlaveManager(bus));
        var loop = new ForEachSlaveNodeViewModel { SelectedSlaveIds = [3], RepeatCount = 3,
            UntilSuccess = true, RetryTimeoutSeconds = 1 };
        vm.Nodes.Add(loop);
        var body = loop.BodyGraph;
        var prompt = new OperatorActionNodeViewModel { Message = "Подтвердите действие" };
        body.Nodes.Add(prompt);
        body.Connections.Add(new(body.Nodes.OfType<BodyStartNodeViewModel>().Single().Output[0], prompt.Input[0]));
        body.Connections.Add(new(prompt.Output[0], body.Nodes.OfType<BodyEndNodeViewModel>().Single().Input[0]));
        var graph = compiler.Compile(vm.RootGraph, loop, singleNode: true);
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        var requests = 0;
        var context = new TestContext(new RegisterState())
        {
            OperatorPrompt = async (_, token) =>
            {
                requests++;
                await Task.Delay(Timeout.Infinite, token);
                return true;
            }
        };
        Assert.Equal(ExecutionStatus.Failed, await new TestExecutor().ExecuteAsync(graph.StartNode, context, guard.Token));
        Assert.Equal(1, requests);
        Assert.False(guard.IsCancellationRequested);
        Assert.Contains("Время ожидания истекло", Assert.Single(context.ReportEntries).Value);
        Assert.Equal(TestErrorCode.Loop, context.Failure?.Code);
        Assert.Equal((byte)3, context.Failure?.SlaveId);
        Assert.Equal("Цикл", context.Failure?.StepName);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TimedRetriesRoundTripAndLegacyRetriesKeepTheirAttemptLimit(bool keepAddress)
    {
        using var bus = new ModbusService();
        using var vm = new TestViewModel(bus, new SlaveManager(bus));
        var loop = new ForEachSlaveNodeViewModel { SelectedSlaveIds = keepAddress ? null : [3, 7],
            RepeatOnSameSlave = keepAddress, RepeatCount = 3, UntilSuccess = true, RetryTimeoutSeconds = null };
        vm.Nodes.Add(loop);
        string Save() => GraphSerializer.Serialize(vm, "Цикл", DateTimeOffset.UnixEpoch, "Цикл");
        var legacy = Save();
        Assert.DoesNotContain("retryTimeoutSeconds", legacy);
        GraphSerializer.Deserialize(legacy, vm);
        Assert.Equal(legacy, Save());
        loop = Assert.IsType<ForEachSlaveNodeViewModel>(Assert.Single(vm.Nodes));
        Assert.Null(loop.RetryTimeoutSeconds);
        Assert.Contains("без ограничения времени", loop.RunSummary);
        loop.TimeoutInputSeconds = 12;
        var timed = Save();
        Assert.Contains("For Slaves (timed v1)", timed);
        Assert.Contains("retryTimeoutSeconds", timed);
        vm.UndoCommand.Execute(null);
        Assert.Equal(legacy, Save());
        vm.RedoCommand.Execute(null);
        Assert.Equal(timed, Save());
        GraphSerializer.Deserialize(timed, vm);
        Assert.Equal(timed, Save());
        loop = Assert.IsType<ForEachSlaveNodeViewModel>(Assert.Single(vm.Nodes));
        Assert.Equal(keepAddress, loop.RepeatOnSameSlave);
        Assert.Equal(3, loop.RepeatCount);
        Assert.Equal(12, loop.RetryTimeoutSeconds);
        using var copy = (ForEachSlaveNodeViewModel)loop.Clone();
        Assert.Equal(12, copy.RetryTimeoutSeconds);
        loop.RetryTimeoutSeconds = 0;
        Assert.Throws<InvalidOperationException>(loop.ValidateDeviceSelection);
        loop.UntilSuccess = false;
        loop.ValidateDeviceSelection();
    }

    [Fact]
    public void SwitchingModesPreservesSelectionsButSerializesOnlyTheActiveTarget()
    {
        using var bus = new ModbusService();
        using var vm = new TestViewModel(bus, new SlaveManager(bus));
        var loop = new ForEachSlaveNodeViewModel { SelectedSlaveIds = [3, 7], RepeatCount = 4 };
        vm.Nodes.Add(loop);
        string Save() => GraphSerializer.Serialize(vm, "Цикл", DateTimeOffset.UnixEpoch, "Цикл");
        var old = Save();
        Assert.DoesNotContain("singleDevice", old);
        loop.ChooseSingleDeviceCommand.Execute(null);
        Assert.True(loop.IsSingleDevice);
        Assert.Empty(loop.DeviceIds);
        loop.SingleDevice = loop.SingleDeviceOptions.Single(d => d.Id == null);
        Assert.True(loop.RepeatOnSameSlave);
        loop.ChooseMultipleDevicesCommand.Execute(null);
        Assert.Equal(old, Save());
        loop.DeviceRows.Single(d => d.Id == 3).Selected = false;
        Assert.False(loop.IsSingleDevice);
        Assert.Equal(new byte[] { 7 }, loop.DeviceIds);
        var multi = Save();
        loop.ChooseSingleDeviceCommand.Execute(null);
        Assert.True(loop.RepeatOnSameSlave);
        Assert.Equal(4, loop.RepeatCount);
        var console = Save();
        GraphSerializer.Deserialize(console, vm);
        loop = Assert.IsType<ForEachSlaveNodeViewModel>(Assert.Single(vm.Nodes));
        Assert.True(loop.RepeatOnSameSlave);
        Assert.Equal(console, Save());
        loop.ChooseMultipleDevicesCommand.Execute(null);
        Assert.Empty(loop.DeviceIds);
        GraphSerializer.Deserialize(multi, vm);
        loop = Assert.IsType<ForEachSlaveNodeViewModel>(Assert.Single(vm.Nodes));
        Assert.False(loop.IsSingleDevice);
        Assert.Equal(multi, Save());
        using var copy = (ForEachSlaveNodeViewModel)loop.Clone();
        Assert.False(copy.IsSingleDevice);
        loop.ChooseSingleDeviceCommand.Execute(null);
        Assert.True(loop.IsSingleDevice);
        Assert.Equal(new byte[] { 7 }, loop.DeviceIds);
        var single = Save();
        Assert.Equal(FirstRunProfileKey.Create(null, multi), FirstRunProfileKey.Create(null, single));
        var template = GraphSerializer.SerializeSubtest("Одно устройство", loop);
        using var imported = Assert.IsType<ForEachSlaveNodeViewModel>(Assert.Single(GraphSerializer.ReadTemplate(template).Nodes));
        Assert.True(imported.IsSingleDevice);
        Assert.Equal(new byte[] { 7 }, imported.DeviceIds);
        loop.DeviceTarget = new LoopTarget([3, 7], false, true);
        Assert.Throws<InvalidOperationException>(loop.ValidateDeviceSelection);
    }

    [Fact]
    public void OldRangesAndNestedPinsSurviveUntilEditedAndSparseSelectionRoundTrips()
    {
        using var bus = new ModbusService();
        using var vm = new TestViewModel(bus, new SlaveManager(bus));
        var outer = new ForEachSlaveNodeViewModel { RepeatOnSameSlave = true };
        var loop = new ForEachSlaveNodeViewModel { FromSlaveId = 1, ToSlaveId = 7, Step = 2,
            LoopFields = ["FromSlaveId", "ToSlaveId", "Step"] };
        outer.BodyGraph.Nodes.Add(loop);
        vm.Nodes.Add(outer);
        string Save() => GraphSerializer.Serialize(vm, "Цикл", DateTimeOffset.UnixEpoch, "Цикл");
        var old = Save();
        Assert.DoesNotContain("selectedSlaveIds", old);
        Assert.Equal(new byte[] { 1, 3, 5, 7 }, loop.DeviceIds);
        Assert.Equal(new[] { "SelectedSlaveIds" }, Assert.Single(outer.LoopGroups).Fields);
        loop.DeviceRows.Single(d => d.Id == 3).Selected = false;
        Assert.Equal(new byte[] { 1, 5, 7 }, loop.DeviceIds);
        var saved = Save();
        Assert.Contains("For Slaves (selection v1)", saved);
        Assert.Contains("selectedSlaveIds", saved);
        vm.UndoCommand.Execute(null);
        Assert.Equal(old, Save());
        vm.RedoCommand.Execute(null);
        Assert.Equal(saved, Save());
        using var copy = (ForEachSlaveNodeViewModel)loop.Clone();
        Assert.NotSame(loop.SelectedSlaveIds, copy.SelectedSlaveIds);
        var template = GraphSerializer.SerializeSubtest("Выбор", loop);
        using var restored = Assert.IsType<ForEachSlaveNodeViewModel>(Assert.Single(GraphSerializer.ReadTemplate(template).Nodes));
        Assert.Equal(new byte[] { 1, 5, 7 }, restored.DeviceIds);
        GraphSerializer.Deserialize(saved, vm);
        Assert.Equal(saved, Save());
        var inner = vm.Nodes.OfType<ForEachSlaveNodeViewModel>().Single().BodyGraph.Nodes.OfType<ForEachSlaveNodeViewModel>().Single();
        inner.ClearDevicesCommand.Execute(null);
        GraphSerializer.Deserialize(Save(), vm);
        Assert.Empty(vm.Nodes.OfType<ForEachSlaveNodeViewModel>().Single().BodyGraph.Nodes.OfType<ForEachSlaveNodeViewModel>().Single().DeviceIds);
    }
}
