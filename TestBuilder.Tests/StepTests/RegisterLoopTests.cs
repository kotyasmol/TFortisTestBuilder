using TestBuilder.Domain.Execution;
using TestBuilder.Domain.Modbus;
using TestBuilder.Domain.Monitoring;
using TestBuilder.Services;
using TestBuilder.Services.Help;
using TestBuilder.Services.Modbus;
using TestBuilder.Tests.Support;
using TestBuilder.ViewModels;
using TestBuilder.ViewModels.StepVM;

namespace TestBuilder.Tests.StepTests;

[Collection("Graph editor UI")]
public class RegisterLoopTests
{
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task RowsRunInOrderOnEachSelectedDevice(bool write, bool failSecondRow)
    {
        using var port = new ModbusService();
        using var vm = new TestViewModel(port, new SlaveManager(port)) { IsOperatorView = false };
        var bus = new RecordingBus(failSecondRow);
        using var compiler = new GraphCompiler(bus, NullLogger.Instance);
        RegisterLoopNodeViewModel node = write ? new WriteRegistersLoopNodeViewModel() : new CheckRegistersLoopNodeViewModel();
        vm.Nodes.Add(node);
        node.SelectedSlaveIds = [7, 3];
        Assert.Throws<InvalidOperationException>(() => compiler.Compile(vm.RootGraph, node, true));
        node.AddRegisterCommand.Execute(null);
        node.AddRegisterCommand.Execute(null);
        for (var i = 0; i < node.RegisterRows.Length; i++)
        {
            if (node.RegisterRows[i] is ModbusWriteNodeViewModel w)
            {
                w.Address = (ushort)(100 + i); w.Value = (ushort)(10 + i); w.VerifyWrite = i == 0;
                w.VerifyRetryCount = i;
            }
            else if (node.RegisterRows[i] is CheckRegisterRangeNodeViewModel r)
            {
                r.Address = (ushort)(100 + i); r.Min = r.Max = 10 + i;
            }
        }
        var json = GraphSerializer.Serialize(vm, "Регистры");
        GraphSerializer.Deserialize(json, vm);
        var restored = Assert.Single(vm.Nodes.OfType<RegisterLoopNodeViewModel>());
        Assert.Equal(node.GetType(), restored.GetType());
        Assert.Equal(json, GraphSerializer.Serialize(vm, "Регистры"));
        Assert.NotNull(UserGuide.ForNode(restored.GetType()));
        Assert.True(restored.HasSupportedBody());
        if (write)
            Assert.Equal(new[] { 0, 1 }, restored.RegisterRows.Cast<ModbusWriteNodeViewModel>().Select(r => r.VerifyRetryCount));
        var graph = compiler.Compile(vm.RootGraph, restored, true);
        var ctx = new TestContext(new RegisterState()) { CurrentSlaveId = 12 };
        var status = await new TestExecutor().ExecuteAsync(graph.StartNode, ctx, default);
        Assert.Equal(failSecondRow ? ExecutionStatus.Failed : ExecutionStatus.Completed, status);
        Assert.Equal((byte)12, ctx.CurrentSlaveId);
        var expected = new List<string>();
        foreach (var id in failSecondRow ? new[] { 3 } : new[] { 3, 7 })
        {
            if (write) expected.Add($"W {id}/100=10");
            expected.Add($"R {id}/100");
            expected.Add(write ? $"W {id}/101=11" : $"R {id}/101");
        }
        Assert.Equal(expected, bus.Calls);
    }

    [Fact]
    public void TemplateAndClipboardKeepIndependentListsAndUnsupportedRowsRemainEditableAsMigrationCards()
    {
        using var port = new ModbusService();
        using var vm = new TestViewModel(port, new SlaveManager(port)) { IsOperatorView = false };
        var loop = new CheckRegistersLoopNodeViewModel { SelectedSlaveIds = [3] };
        loop.AddRegisterCommand.Execute(null);
        vm.Nodes.Add(loop);
        var check = Assert.IsType<CheckRegisterRangeNodeViewModel>(Assert.Single(loop.RegisterRows));
        check.Address = 100;
        check.Min = 10;
        check.Max = 20;
        var template = GraphSerializer.SerializeSubtest("Питание", loop);
        using var imported = Assert.IsType<CheckRegistersLoopNodeViewModel>(Assert.Single(GraphSerializer.ReadTemplate(template).Nodes));
        Assert.Equal(20, Assert.IsType<CheckRegisterRangeNodeViewModel>(Assert.Single(imported.RegisterRows)).Max);
        vm.SelectedNodes.Add(loop);
        Assert.True(vm.CopyNodes());
        vm.PasteNodes();
        var copy = Assert.IsType<CheckRegistersLoopNodeViewModel>(Assert.Single(vm.SelectedNodes));
        var copiedRow = Assert.IsType<CheckRegisterRangeNodeViewModel>(Assert.Single(copy.RegisterRows));
        copiedRow.Min = 25;
        Assert.Equal(10, check.Min);
        using var compiler = new GraphCompiler(port, NullLogger.Instance);
        Assert.Contains("минимум", Assert.Throws<InvalidOperationException>(() => compiler.Compile(vm.RootGraph, copy, true)).Message);
        copy.SelectedSlaveIds = [];
        Assert.Throws<InvalidOperationException>(() => compiler.Compile(vm.RootGraph, copy, true));

        var json = GraphSerializer.Serialize(vm, "Пример").Replace("Check Register Range", "Future Register Operation");
        GraphSerializer.Deserialize(json, vm);
        Assert.All(vm.RootGraph.Nodes, n => Assert.IsType<LegacyNodeViewModel>(n));
        Assert.Contains("Future Register Operation", GraphSerializer.Serialize(vm, "Пример"));
    }

    private sealed class RecordingBus(bool fail) : IModbusService
    {
        public List<string> Calls { get; } = new();
        public Task<bool> WriteRegisterAsync(byte slaveId, ushort address, ushort value, bool verify = true, CancellationToken cancellationToken = default)
        {
            Calls.Add($"W {slaveId}/{address}={value}");
            return Task.FromResult(!(fail && address == 101));
        }
        public Task<ushort[]> ReadRegistersAsync(byte slaveId, ushort address, ushort count, CancellationToken cancellationToken = default)
        {
            Calls.Add($"R {slaveId}/{address}");
            return Task.FromResult(new[] { (ushort)(fail && address == 101 ? 0 : address - 90) });
        }
        public Task<bool> CheckPortAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);
        public void SubscribeRegister(byte slaveId, ushort address, Action<ushort[]> callback) { }
    }
}
