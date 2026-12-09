using System.Text.Json;
using System.Text.Json.Nodes;
using TestBuilder.Domain.Modbus;
using TestBuilder.Domain.Steps;
using TestBuilder.Serialization;
using TestBuilder.Services;
using TestBuilder.Services.Modbus;
using TestBuilder.Tests.Support;
using TestBuilder.ViewModels;
using TestBuilder.ViewModels.StepVM;

namespace TestBuilder.Tests.SerializationTests;

public class RemovedNodeSerializationTests
{
    public static IEnumerable<object[]> RemovedTypes()
    {
        string[] types =
        [
            "Check Register Equality", "Проверка равенства",
            "Poll Register", "Опрос регистра",
            "Get UPS Status", "GET_UPS_STATUS", "Получить UPS статус",
            "Get UPS Voltage", "GET_UPS_VOLTAGE", "Получить UPS напряжение",
            "Get IRP Status", "GET_IRP_STATUS", "Получить IRP статус",
            "Check IO-2 Sensors and Relay", "CHECK_IO2_SENSORS_AND_RELAY"
        ];
        foreach (var type in types)
            foreach (var legacyField in new[] { false, true })
                yield return new object[] { type, legacyField };
    }

    [Theory]
    [MemberData(nameof(RemovedTypes))]
    public void RemovedTypesAndAliasesOpenAndKeepTheirOriginalType(string type, bool legacyField)
    {
        var node = new NodeDto { Id = "removed" };
        if (legacyField) node.NodeType = type;
        else node.Type = type;

        using var modbus = new ModbusService();
        using var vm = new TestViewModel(modbus, new SlaveManager(modbus));
        GraphSerializer.Deserialize(JsonSerializer.Serialize(new GraphDto { Nodes = [node] }), vm);
        var old = Assert.IsType<LegacyNodeViewModel>(Assert.Single(vm.Nodes));
        Assert.Equal(type, old.Title);
        Assert.NotEmpty(old.Changes);
        var saved = JsonNode.Parse(GraphSerializer.Serialize(vm, "Проверка"))!["nodes"]![0]!;
        Assert.Equal(type, saved[legacyField ? "NodeType" : "type"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("body")]
    [InlineData("bodyGraph")]
    public void RemovedNodesOpenInsideDisabledCleanupAndNestedLoop(string bodyField)
    {
        var body = new GraphDto { Nodes = [new NodeDto { Id = "old", Type = "Poll Register" }] };
        var loop = new NodeDto { Id = "loop", Type = "For Slaves", Body = body };
        var subtest = new NodeDto { Id = "cleanup", Type = "Subtest", IsEnabled = false, RunOnFailure = true };
        var nested = new GraphDto { Nodes = [loop] };
        if (bodyField == "body") subtest.Body = nested;
        else subtest.BodyGraph = nested;

        using var modbus = new ModbusService();
        using var vm = new TestViewModel(modbus, new SlaveManager(modbus));
        GraphSerializer.Deserialize(JsonSerializer.Serialize(new GraphDto { Nodes = [subtest] }), vm);
        var cleanup = Assert.Single(vm.Nodes.OfType<SubtestNodeViewModel>());
        var restoredLoop = Assert.Single(cleanup.BodyGraph.Nodes.OfType<ForEachSlaveNodeViewModel>());
        var old = Assert.Single(restoredLoop.BodyGraph.Nodes.OfType<LegacyNodeViewModel>());
        Assert.Equal("Poll Register", old.Title);
        Assert.False(old.CanMigrate);
        Assert.True(cleanup.HasMigrationInBody);
        Assert.True(restoredLoop.HasMigrationInBody);
    }

    [Theory]
    [InlineData("GetUpsStatus", "Wait Variable Until")]
    [InlineData("GetUpsVoltage", "WAIT_VARIABLE_UNTIL")]
    [InlineData("GetIrpStatus", "Ожидание переменной")]
    [InlineData(" getirpstatus ", "Wait Variable Until")]
    public void RemovedPollActionsOpenWithHttpGetMigrationHint(string pollAction, string type)
    {
        var body = new GraphDto { Nodes = [new NodeDto { Id = "wait", Type = type, PollAction = pollAction }] };
        var profile = new GraphDto { Nodes = [new NodeDto { Id = "subtest", Type = "Subtest", BodyGraph = body }] };

        using var modbus = new ModbusService();
        using var vm = new TestViewModel(modbus, new SlaveManager(modbus));
        GraphSerializer.Deserialize(JsonSerializer.Serialize(profile), vm);
        var subtest = Assert.Single(vm.Nodes.OfType<SubtestNodeViewModel>());
        var old = Assert.Single(subtest.BodyGraph.Nodes.OfType<LegacyNodeViewModel>());
        Assert.Contains("HTTP GET", old.Changes);
        Assert.True(old.CanMigrate);
    }

    [Fact]
    public void WaitWithoutPollSettingsUsesUniversalHttpDefaults()
    {
        using var modbus = new ModbusService();
        using var vm = new TestViewModel(modbus, new SlaveManager(modbus));
        GraphSerializer.Deserialize("""{"nodes":[{"id":"wait","type":"Wait Variable Until"}]}""", vm);

        var wait = Assert.IsType<WaitVariableUntilNodeViewModel>(Assert.Single(vm.RootGraph.Nodes));
        Assert.Equal("HttpGet", wait.PollAction);
        Assert.Equal("/api/getUpsStatus", wait.Endpoint);
        Assert.Equal(HttpResponseValueType.Integer, wait.ResponseType);
        Assert.Equal(new[] { "HttpReachable", "SelftestSnapshot", "HttpGet", "None" }, wait.PollActions);
    }

    [Theory]
    [InlineData("PSW-2G6F+ · Полная проверка · 11.11.26.json")]
    [InlineData("PSW_UPS_Box_8x2Pro_full_algorithm_polling.json")]
    [InlineData("PSW+UPS-Box 8x2Pro · Параллельная проверка с SFP · 11.11.26.json")]
    [InlineData("manual_label_printing.json")]
    [InlineData("station_dashboard_demo.json")]
    public void CurrentProfilesLoadAndCompile(string file)
    {
        using var modbus = new ModbusService();
        using var vm = new TestViewModel(modbus, new SlaveManager(modbus));
        var path = TestBuilder.Tests.Support.TestProfilePaths.Find(file);
        var json = File.ReadAllText(path);
        GraphSerializer.Deserialize(json, vm);
        using var compiler = new GraphCompiler(modbus, NullLogger.Instance);

        Assert.NotNull(compiler.Compile(vm.RootGraph).StartNode);
        var remainingTypes = vm.AvailableNodes.Select(node => node.Title).ToArray();
        foreach (var data in RemovedTypes())
            Assert.DoesNotContain((string)data[0], remainingTypes);
    }

    [Fact]
    public void ReplacingLegacyEqualityKeepsIdentityPositionAndLinksAndCanBeUndone()
    {
        using var modbus = new ModbusService();
        using var vm = new TestViewModel(modbus, new SlaveManager(modbus)) { IsOperatorView = false };
        const string profile = """
            {"nodes":[{"id":"s","type":"Start"},{"id":"check-old","type":"Check Register Equality","slaveId":7,
            "address":12,"expectedValue":0,"liveRead":true,"x":150,"y":70,"customName":"Контроль"},
            {"id":"e","type":"End"}],"connections":[{"sourceNodeId":"s","sourceConnector":"Выход",
            "targetNodeId":"check-old","targetConnector":"Вход","vendorLink":42},
            {"sourceNodeId":"check-old","sourceConnector":"True","targetNodeId":"e","targetConnector":"Вход"}]}
            """;
        GraphSerializer.Deserialize(profile, vm);
        var before = GraphSerializer.Serialize(vm, "Проверка");
        var obsolete = Assert.Single(vm.Nodes.OfType<LegacyNodeViewModel>());
        using var compiler = new GraphCompiler(modbus, NullLogger.Instance);
        Assert.Contains("обновите ноду", Assert.Throws<InvalidOperationException>(() => compiler.Compile(vm.RootGraph)).Message);

        vm.MigrateLegacyNodeCommand.Execute(obsolete);
        var replacement = Assert.Single(vm.Nodes.OfType<CheckRegisterRangeNodeViewModel>());
        Assert.Equal((byte)7, replacement.SlaveId);
        Assert.Equal((ushort)12, replacement.Address);
        Assert.Equal(0, replacement.Min);
        Assert.Equal(0, replacement.Max);
        Assert.True(replacement.LiveRead);
        Assert.Equal("Контроль", replacement.DisplayTitle);
        Assert.Equal(obsolete.Location, replacement.Location);
        Assert.Same(replacement, vm.Connections[0].Target.Parent);
        Assert.Same(replacement, vm.Connections[1].Source.Parent);
        var saved = GraphSerializer.Serialize(vm, "Проверка");
        Assert.Contains("\"id\": \"check-old\"", saved);
        Assert.Contains("\"vendorLink\": 42", saved);
        Assert.NotNull(compiler.Compile(vm.RootGraph).StartNode);

        vm.UndoCommand.Execute(null);
        Assert.Equal(before, GraphSerializer.Serialize(vm, "Проверка"));
        vm.RedoCommand.Execute(null);
        Assert.Equal(saved, GraphSerializer.Serialize(vm, "Проверка"));
    }

    [Theory]
    [InlineData("GET_UPS_STATUS", "GetUpsStatus", "/api/getUpsStatus", "Dut.ups_rez", HttpResponseValueType.Integer)]
    [InlineData("Получить UPS напряжение", "GetUpsVoltage", "/api/getUpsVoltage", "Dut.akb_voltage", HttpResponseValueType.Number)]
    [InlineData("Get IRP Status", "GetIrpStatus", "/api/isUps", "Dut.ups_det", HttpResponseValueType.Integer)]
    public void HttpMigrationRestoresHistoricalDefaultsForReadsAndPolling(
        string type, string action, string path, string variable, HttpResponseValueType response)
    {
        using var bus = new ModbusService();
        using var vm = new TestViewModel(bus, new SlaveManager(bus)) { IsOperatorView = false };
        var graph = new GraphDto { Nodes = [
            new NodeDto { Id = "read", Type = type, Endpoint = "  " },
            new NodeDto { Id = "wait", Type = "Wait Variable Until", PollAction = action }
        ] };
        GraphSerializer.Deserialize(JsonSerializer.Serialize(graph), vm);
        foreach (var old in vm.Nodes.OfType<LegacyNodeViewModel>().ToArray())
            vm.MigrateLegacyNodeCommand.Execute(old);

        Assert.DoesNotContain("Migration Draft", GraphSerializer.Serialize(vm, "Проверка"));
        GraphSerializer.Deserialize(GraphSerializer.Serialize(vm, "Проверка"), vm);
        var read = Assert.Single(vm.Nodes.OfType<ReadHttpVariableNodeViewModel>());
        var wait = Assert.Single(vm.Nodes.OfType<WaitVariableUntilNodeViewModel>());
        Assert.Equal("http://192.168.0.1" + path, read.RequestUrl);
        Assert.Equal(read.RequestUrl, wait.RequestUrl);
        Assert.Equal(response, read.ResponseType);
        Assert.Equal(response, wait.ResponseType);
        Assert.Equal(variable, read.OutputVariableName);
        Assert.Equal("Dut.ups_rez", wait.VariableName);
        Assert.Equal("1", wait.ExpectedValue);
    }

    [Fact]
    public void WaitMigrationPreservesFullUrlAndConfiguredCondition()
    {
        using var bus = new ModbusService();
        using var vm = new TestViewModel(bus, new SlaveManager(bus)) { IsOperatorView = false };
        GraphSerializer.Deserialize("""
            {"nodes":[{"id":"wait","type":"Wait Variable Until","pollAction":"GetIrpStatus",
            "endpoint":"https://device:8080/api/isUPS?port=2","variableName":"Custom.Power",
            "expectedValue":0,"timeoutMs":850,"intervalMs":90,"requestTimeoutMs":65,"failOnTimeout":false}]}
            """, vm);
        vm.MigrateLegacyNodeCommand.Execute(Assert.Single(vm.Nodes.OfType<LegacyNodeViewModel>()));
        var wait = Assert.Single(vm.Nodes.OfType<WaitVariableUntilNodeViewModel>());
        Assert.Equal("", wait.BaseUrl);
        Assert.Equal("https://device:8080/api/isUPS?port=2", wait.RequestUrl);
        Assert.Equal("Custom.Power", wait.VariableName);
        Assert.Equal("0", wait.ExpectedValue);
        Assert.Equal(850, wait.TimeoutMs);
        Assert.Equal(90, wait.IntervalMs);
        Assert.Equal(65, wait.RequestTimeoutMs);
        Assert.False(wait.FailOnTimeout);
        Assert.False(wait.HasMissingMigrationSettings);
        wait.PollAction = "none";
        Assert.Empty(wait.RequestUrl);
    }

    [Fact]
    public void HttpMigrationFillsKnownPathAndKeepsExplicitEditsAcrossSave()
    {
        using var modbus = new ModbusService();
        using var vm = new TestViewModel(modbus, new SlaveManager(modbus)) { IsOperatorView = false };
        GraphSerializer.Deserialize("""
            {"nodes":[{"id":"up","type":"Get UPS Voltage","baseUrl":"http://192.168.10.77","timeoutMs":720,
            "outputVariableName":"Dut.battery","failOnError":false}]}
            """, vm);
        vm.MigrateLegacyNodeCommand.Execute(Assert.Single(vm.Nodes.OfType<LegacyNodeViewModel>()));
        var read = Assert.Single(vm.Nodes.OfType<ReadHttpVariableNodeViewModel>());
        Assert.Equal("http://192.168.10.77", read.BaseUrl);
        Assert.Equal("Dut.battery", read.OutputVariableName);
        Assert.Equal(HttpResponseValueType.Number, read.ResponseType);
        Assert.Equal(720, read.TimeoutMs);
        Assert.False(read.FailOnError);
        Assert.Equal("/api/getUpsVoltage", read.Endpoint);
        Assert.False(read.HasMissingMigrationSettings);
        read.Endpoint = ""; // An incomplete manual edit must still be saved as a draft.
        Assert.Contains("путь на устройстве", read.MigrationSettingsMessage);

        GraphSerializer.Deserialize(GraphSerializer.Serialize(vm, "Проверка"), vm);
        read = Assert.Single(vm.Nodes.OfType<ReadHttpVariableNodeViewModel>());
        using var compiler = new GraphCompiler(modbus, NullLogger.Instance);
        Assert.Contains("путь на устройстве", Assert.Throws<InvalidOperationException>(() =>
            compiler.Compile(vm.RootGraph, read, singleNode: true)).Message);
        read.Endpoint = "/battery";
        Assert.False(read.HasMissingMigrationSettings);
        Assert.DoesNotContain("Migration Draft", GraphSerializer.Serialize(vm, "Проверка"));
        Assert.NotNull(compiler.Compile(vm.RootGraph, read, singleNode: true).StartNode);
    }

    [Fact]
    public void UnknownVersionKeepsItsSettingsAndConnectorNames()
    {
        using var modbus = new ModbusService();
        using var vm = new TestViewModel(modbus, new SlaveManager(modbus));
        const string profile = """
            {"nodes":[{"id":"s","type":"Start"},{"id":"u","type":"Future Node (v9)","options":{"samples":[1,2]}},
            {"id":"e","type":"End"}],"connections":[{"sourceNodeId":"s","sourceConnector":"Выход","targetNodeId":"u","targetConnector":"Custom input"},
            {"sourceNodeId":"u","sourceConnector":"Custom result","targetNodeId":"e","targetConnector":"Вход"}]}
            """;
        GraphSerializer.Deserialize(profile, vm);
        var node = Assert.Single(vm.Nodes.OfType<LegacyNodeViewModel>());
        Assert.False(node.CanMigrate);
        Assert.Equal("Custom input", Assert.Single(node.Input).Title);
        Assert.Equal("Custom result", Assert.Single(node.Output).Title);
        var saved = JsonNode.Parse(GraphSerializer.Serialize(vm, "Проверка"))!;
        Assert.Equal(2, saved["nodes"]![1]!["options"]!["samples"]![1]!.GetValue<int>());
        Assert.Equal("Custom result", saved["connections"]![1]!["sourceConnector"]!.GetValue<string>());
    }

    [Fact]
    public void IncompatibleNodeFieldsKeepTheirOriginalValuesAfterSaving()
    {
        using var modbus = new ModbusService();
        using var vm = new TestViewModel(modbus, new SlaveManager(modbus));
        GraphSerializer.Deserialize("""
            {"nodes":[{"id":"u","type":"","NodeType":"Delay (v9)","milliseconds":{"seconds":2},
            "customName":"Задержка с новым форматом","extra":[1,2],"x":90,"y":110}],"connections":[]}
            """, vm);
        var old = Assert.IsType<LegacyNodeViewModel>(Assert.Single(vm.Nodes));
        Assert.Equal("Delay (v9)", old.Title);
        Assert.Equal("Задержка с новым форматом", old.DisplayTitle);
        Assert.False(old.CanMigrate);
        Assert.Contains("\"seconds\": 2", old.OriginalParameters);
        var saved = GraphSerializer.Serialize(vm, "Проверка");
        GraphSerializer.Deserialize(saved, vm);
        old = Assert.IsType<LegacyNodeViewModel>(Assert.Single(vm.Nodes));
        Assert.Equal("Delay (v9)", old.Title);
        Assert.Equal(90, old.Location.X);
        Assert.Equal(110, old.Location.Y);
        var raw = JsonNode.Parse(old.OriginalParameters)!;
        Assert.Equal(2, raw["milliseconds"]!["seconds"]!.GetValue<int>());
        Assert.Equal(2, raw["extra"]![1]!.GetValue<int>());
    }

    [Fact]
    public void OpensAnArchivedProfileWithLegacyHttpPolling()
    {
        using var modbus = new ModbusService();
        using var vm = new TestViewModel(modbus, new SlaveManager(modbus));
        var path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../docs/PSW_UPS_Box_8x2Pro_full_algorithm.json"));
        GraphSerializer.Deserialize(File.ReadAllText(path), vm);
        var legacy = TestBuilder.Services.Graph.ProfileModelAdaptation.All(vm.RootGraph).OfType<LegacyNodeViewModel>().ToArray();
        Assert.Contains(legacy, n => n.Title == "Wait Variable Until" && n.CanMigrate);
    }

    [Fact]
    public void MigrationPreservesARecoveryLinkAndItsOriginalFailureSource()
    {
        using var modbus = new ModbusService();
        using var vm = new TestViewModel(modbus, new SlaveManager(modbus)) { IsOperatorView = false };
        const string profile = """
            {"nodes":[{"id":"s","type":"Start"},{"id":"failed","type":"Check Variable Equality"},
            {"id":"old","type":"Get UPS Status","baseUrl":"http://192.168.10.77","endpoint":"/ups","outputVariableName":"Ups"},
            {"id":"e","type":"End"}],"connections":[{"sourceNodeId":"s","sourceConnector":"Выход","targetNodeId":"failed","targetConnector":"In"},
            {"sourceNodeId":"failed","sourceConnector":"False","targetNodeId":"old","targetConnector":"In"},
            {"sourceNodeId":"failed","sourceConnector":"True","targetNodeId":"e","targetConnector":"Вход"},
            {"sourceNodeId":"old","sourceConnector":"True","targetNodeId":"e","targetConnector":"Вход","recoversFailureOf":"failed"}]}
            """;
        GraphSerializer.Deserialize(profile, vm);
        vm.MigrateLegacyNodeCommand.Execute(Assert.Single(vm.Nodes.OfType<LegacyNodeViewModel>()));
        var replacement = Assert.Single(vm.Nodes.OfType<ReadHttpVariableNodeViewModel>());
        var recovery = Assert.Single(vm.Connections.Where(edge => edge.RecoversFailureOf != null));
        Assert.Same(replacement.TrueOut, recovery.Source);
        Assert.Same(Assert.Single(vm.Nodes.OfType<CheckVariableEqualityNodeViewModel>()), recovery.RecoversFailureOf);
    }
}
