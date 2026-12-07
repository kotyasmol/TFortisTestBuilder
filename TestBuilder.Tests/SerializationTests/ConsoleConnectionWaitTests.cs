using TestBuilder.Domain.Execution;
using TestBuilder.Domain.Modbus;
using TestBuilder.Domain.Monitoring;
using TestBuilder.Domain.Steps;
using TestBuilder.Services;
using TestBuilder.Services.Modbus;
using TestBuilder.Tests.Support;
using TestBuilder.ViewModels;
using TestBuilder.ViewModels.StepVM;

namespace TestBuilder.Tests.SerializationTests;

public class ConsoleConnectionWaitTests
{
    private static ConsoleDeviceDefinition Device() => new() { Id = "dut", Name = "Процессор", PortDescriptionContains = "CH340" };

    [Fact]
    public async Task WaitsForLateUsb_OpensWithoutWriting_ThenReusesPortForCommands()
    {
        var catalog = new Catalog(call => call < 2 ? [] : [new("COM-STAND", "CH340"), new("COM-DUT", "CH340")]);
        var port = new Port(); var opened = new List<string>();
        using var session = new SerialConsoleSession(catalog, _ => ["COM-STAND"], d => { opened.Add(d.PortName); return port; });
        var context = new TestContext(new RegisterState()); context.SetVariable("Reply", "previous");
        var step = new SerialConsoleStep(new() { DeviceId = "dut", ConnectOnly = true, TimeoutMs = 5000, OutputVariableName = "Reply" }, session, NullLogger.Instance, Device());
        Assert.Equal(StepResult.True, await step.ExecuteAsync(context, default));
        Assert.Equal(new[] { "COM-DUT" }, opened); Assert.Empty(port.Writes); Assert.Equal(0, port.DiscardCount);
        Assert.Equal("previous", context.GetVariable<string>("Reply"));
        Assert.Equal("ready", await session.ExchangeAsync(Device(), "version", "ready", 50, 500, default));
        Assert.Equal(new[] { "version\n" }, port.Writes); Assert.Single(opened); Assert.Equal(2, catalog.Calls);
    }

    [Fact]
    public async Task AppearedButNotYetOpenablePortIsRetried()
    {
        var failed = new Port { FailOpen = true }; var working = new Port(); int opens = 0;
        using var session = new SerialConsoleSession(new Catalog(_ => [new("COM-DUT", "CH340")]), _ => [], _ => ++opens == 1 ? failed : working);
        await session.ConnectAsync(Device(), 5000, default);
        Assert.True(failed.Disposed); Assert.True(working.IsOpen); Assert.Equal(2, opens); Assert.Empty(working.Writes);
    }

    [Fact]
    public async Task SendOnlyWritesOnceAndClearsPreviousReplyWithoutReading()
    {
        var port = new Port { FailRead = true };
        using var session = new SerialConsoleSession(new Catalog(_ => [new("COM-DUT", "CH340")]), _ => [], _ => port);
        var context = new TestContext(new RegisterState());
        context.SetVariable("Reply", "previous");
        var options = new SerialConsoleOptions { DeviceId = "dut", Mode = SerialConsoleMode.SendOnly, Command = "set LED", OutputVariableName = "Reply" };
        var step = new SerialConsoleStep(options, session, NullLogger.Instance, Device());

        Assert.Equal(StepResult.True, await step.ExecuteAsync(context, default));
        Assert.Equal("set LED\n", Assert.Single(port.Writes));
        Assert.False(context.Variables.ContainsKey("Reply"));

        port.FailWrite = true;
        Assert.Equal(StepResult.False, await step.ExecuteAsync(context, default));
    }

    [Theory]
    [InlineData("", "", StepResult.True, null)]
    [InlineData("", "value", StepResult.True, "value")]
    [InlineData("END", "", StepResult.False, null)]
    [InlineData("END", "partial", StepResult.False, null)]
    public async Task ExchangeAcceptsSilenceOnlyWithoutARequiredMarker(
        string marker, string received, StepResult expectedResult, string? expectedResponse)
    {
        var port = new Port { Read = new Queue<string>([received]) };
        using var session = new SerialConsoleSession(new Catalog(_ => [new("COM-DUT", "CH340")]), _ => [], _ => port);
        var context = new TestContext(new RegisterState());
        var options = new SerialConsoleOptions
        {
            DeviceId = "dut",
            Command = """ubus call tf_hwsys setParam '{"name":"SYS_LED","value":"1"}'""",
            ResponseTerminator = marker,
            QuietMs = 50,
            TimeoutMs = 500
        };
        context.SetVariable(options.OutputVariableName, "previous");
        var step = new SerialConsoleStep(options, session, NullLogger.Instance, Device());

        Assert.Equal(expectedResult, await step.ExecuteAsync(context, default));
        Assert.Equal(options.Command + "\n", Assert.Single(port.Writes));
        Assert.Equal(expectedResponse, context.GetVariable<string>(options.OutputVariableName));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WaitForTextKeepsBufferedBootOutputAndFindsMarkerAcrossReads(bool useProfileDevice)
    {
        var port = new Port { Read = new Queue<string>(["boot\nTFortis is ", "ready for hard work\n"]) };
        var opened = new List<string>();
        using var session = new SerialConsoleSession(new Catalog(_ => [new("COM-DUT", "CH340")]), _ => [], d => { opened.Add(d.PortName); return port; });
        var device = useProfileDevice ? Device() : null;
        var context = new TestContext(new RegisterState());
        var options = new SerialConsoleOptions
        {
            DeviceId = device?.Id ?? "", PortName = useProfileDevice ? "" : "COM-DUT",
            Mode = SerialConsoleMode.WaitForText, Command = "must not send",
            ResponseTerminator = "TFortis is ready for hard work", OutputVariableName = "Reply", TimeoutMs = 1000
        };
        var connect = new SerialConsoleStep(options with { ConnectOnly = true }, session, NullLogger.Instance, device);
        Assert.Equal(StepResult.True, await connect.ExecuteAsync(context, default));
        var step = new SerialConsoleStep(options, session, NullLogger.Instance, device);

        Assert.Equal(StepResult.True, await step.ExecuteAsync(context, default));
        Assert.Equal("boot\nTFortis is ready for hard work\n", context.GetVariable<string>("Reply"));
        Assert.Empty(port.Writes);
        Assert.Equal(0, port.DiscardCount);
        Assert.Equal("COM-DUT", Assert.Single(opened));

        var missing = new SerialConsoleStep(options with { TimeoutMs = 100 }, session, NullLogger.Instance, device);
        Assert.Equal(StepResult.False, await missing.ExecuteAsync(context, default));
        Assert.False(context.Variables.ContainsKey("Reply"));
    }

    [Fact]
    public async Task WaitForTextTimeoutIncludesWaitingForThePortLock()
    {
        var reading = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var port = new Port { Read = new Queue<string>(), OnRead = () => reading.TrySetResult() };
        using var session = new SerialConsoleSession(new Catalog(_ => [new("COM-DUT", "CH340")]), _ => [], _ => port);
        using var cancel = new CancellationTokenSource();
        var device = Device();
        var first = session.WaitForTextAsync(device, "first marker", 10000, cancel.Token);
        try
        {
            await reading.Task.WaitAsync(TimeSpan.FromSeconds(2));
            var second = session.WaitForTextAsync(device, "second marker", 100, default);
            var error = await Assert.ThrowsAsync<TimeoutException>(() => second.WaitAsync(TimeSpan.FromSeconds(2)));
            Assert.Contains("second marker", error.Message);
            Assert.False(first.IsCompleted);
        }
        finally
        {
            cancel.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        }
    }

    [Fact]
    public async Task MissingPortTimesOut_AndCancellationRemainsCancellation()
    {
        using var session = new SerialConsoleSession(new Catalog(_ => []), _ => [], _ => throw new Exception("Must not open"));
        var error = await Assert.ThrowsAsync<TimeoutException>(() => session.ConnectAsync(Device(), 100, default));
        Assert.Contains("USB-UART не подключился", error.Message);
        using var cancel = new CancellationTokenSource(100);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.ConnectAsync(Device(), 10000, cancel.Token));
        // Both paths release the gate.
        await Assert.ThrowsAsync<TimeoutException>(() => session.ConnectAsync(Device(), 100, default));
    }

    [Fact]
    public async Task AmbiguousPortsFailWithoutOpening_AndTimeoutReturnsFalseFromStep()
    {
        using var ambiguous = new SerialConsoleSession(new Catalog(_ => [new("COM1", "CH340"), new("COM2", "CH340")]), _ => [], _ => throw new Exception("Must not open"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => ambiguous.ConnectAsync(Device(), 5000, default));
        using var missing = new SerialConsoleSession(new Catalog(_ => []), _ => []);
        var step = new SerialConsoleStep(new() { DeviceId = "dut", ConnectOnly = true, TimeoutMs = 100 }, missing, NullLogger.Instance, Device());
        Assert.Equal(StepResult.False, await step.ExecuteAsync(new TestContext(new RegisterState()), default));
    }

    [Fact]
    public void ConnectionModeSurvivesCloneAndJson_AndPreflightDoesNotSearchForPort()
    {
        using var bus = new ModbusService(); using var vm = new TestViewModel(bus, new SlaveManager(bus));
        vm.RootGraph.Hardware = ConnectionProfileTests.Hardware();
        vm.RootGraph.Hardware.ConsoleDevices = [Device()];
        var node = new SerialConsoleNodeViewModel { DeviceId = "dut", ConnectOnly = true, TimeoutMs = 120000 };
        vm.RootGraph.Nodes.Add(node);
        var clone = Assert.IsType<SerialConsoleNodeViewModel>(node.Clone()); Assert.True(clone.ConnectOnly);
        GraphCompiler.ValidateRunConnections(vm.RootGraph, vm.RootGraph.Hardware, "COM-STAND");
        var json = GraphSerializer.Serialize(vm, "Проверка"); Assert.Contains("Serial Console (connect v1)", json);
        GraphSerializer.Deserialize(json, vm);
        var loaded = Assert.Single(vm.RootGraph.Nodes.OfType<SerialConsoleNodeViewModel>());
        Assert.True(loaded.ConnectOnly); Assert.Equal(120000, loaded.TimeoutMs);
    }

    private sealed class Catalog(Func<int, IReadOnlyList<SerialPortInfo>> list) : ISerialPortCatalog
    {
        public int Calls;
        public Task<IReadOnlyList<SerialPortInfo>> GetPortsAsync(CancellationToken token)
        { token.ThrowIfCancellationRequested(); return Task.FromResult(list(++Calls)); }
    }
    private sealed class Port : IConsolePort
    {
        public bool IsOpen { get; private set; }
        public bool FailOpen, Disposed, FailRead, FailWrite;
        public int DiscardCount;
        public List<string> Writes = [];
        public Queue<string>? Read;
        public Action? OnRead;
        public void Open() { if (FailOpen) throw new IOException("USB is starting"); IsOpen = true; }
        public void DiscardInBuffer() => DiscardCount++;
        public void Write(string text) { if (FailWrite) throw new IOException("UART write failed"); Writes.Add(text); }
        public string ReadExisting()
        {
            OnRead?.Invoke();
            if (FailRead) throw new IOException("Unexpected read");
            return Read == null ? "ready" : Read.TryDequeue(out var text) ? text : "";
        }
        public void Dispose() { IsOpen = false; Disposed = true; }
    }
}
