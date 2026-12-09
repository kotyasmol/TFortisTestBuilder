using System.Text.Json.Nodes;
using TestBuilder.Domain.Execution;
using TestBuilder.Domain.Modbus;
using TestBuilder.Services;
using TestBuilder.Services.Http;
using TestBuilder.Services.Modbus;
using TestBuilder.Tests.Support;
using TestBuilder.ViewModels;
using TestBuilder.ViewModels.Graphs;
using TestBuilder.ViewModels.NodifyVM;
using TestBuilder.ViewModels.StepVM;

namespace TestBuilder.Tests.SerializationTests;

public class ParallelGraphCompilationTests
{
    private const string SourceProfile = "PSW_UPS_Box_8x2Pro_full_algorithm_polling.json";
    private const string ParallelProfile = "PSW+UPS-Box 8x2Pro · Параллельная проверка с SFP · 11.11.26.json";
    private const string OptimizedProfile = "PSW_UPS_Box_8x2Pro_parallel_el60.json";
    private const string BootStage = "06. Загрузка DUT и получение серийного номера";
    private const string SelftestStage = "07. Проверка selftest DUT";
    private const string ParallelBootStage = "06. Ожидание загрузки DUT";
    private const string SerialAndSelftestStage = "07. Серийный номер и селфтест DUT";
    private const string HeaterStage = "08. Проверка нагревателя 1";
    private const string SecondHeaterStage = "09. Проверка нагревателя 2";
    private const string SensorsStage = "09a. Проверка Sensor1 и Sensor2";

    [Fact]
    public void SameOutputFanout_CompilesBothBranchesAndNearestJoin()
    {
        var start = new StartNodeViewModel();
        var left = new DelayNodeViewModel();
        var right = new DelayNodeViewModel();
        var join = new DelayNodeViewModel();
        var end = new EndNodeViewModel();
        var graph = Graph(start, left, right, join, end);
        Connect(graph, start, left);
        Connect(graph, start, right);
        Connect(graph, left, join);
        Connect(graph, right, join);
        Connect(graph, join, end);

        var compiled = Compile(graph);
        var fork = compiled.StartNode.ParallelTransitions[StepResult.Next];

        Assert.Equal(new NodeViewModel[] { left, right }, fork.Branches.Select(b => b.Source));
        Assert.Same(join, fork.JoinNode.Source);
        Assert.Same(end, fork.JoinNode.Next!.Source);
    }

    [Fact]
    public void TrueAndFalseOutputs_RemainAlternativeTransitions()
    {
        var start = new StartNodeViewModel();
        var condition = new CheckVariableEqualityNodeViewModel();
        var yes = new DelayNodeViewModel();
        var no = new DelayNodeViewModel();
        var end = new EndNodeViewModel();
        var graph = Graph(start, condition, yes, no, end);
        Connect(graph, start, condition);
        Connect(graph, condition, yes, condition.TrueOut);
        Connect(graph, condition, no, condition.FalseOut);
        Connect(graph, yes, end);
        Connect(graph, no, end);

        var compiledCondition = Compile(graph).StartNode.Next!;

        Assert.Empty(compiledCondition.ParallelTransitions);
        Assert.Same(yes, compiledCondition.OnTrue!.Source);
        Assert.Same(no, compiledCondition.OnFalse!.Source);
    }

    [Fact]
    public void TrueOutputFanout_DoesNotChangeSeparateFalseTransition()
    {
        var start = new StartNodeViewModel();
        var condition = new CheckVariableEqualityNodeViewModel();
        var left = new DelayNodeViewModel();
        var right = new DelayNodeViewModel();
        var join = new DelayNodeViewModel();
        var failure = new EndNodeViewModel();
        var end = new EndNodeViewModel();
        var graph = Graph(start, condition, left, right, join, failure, end);
        Connect(graph, start, condition);
        Connect(graph, condition, left, condition.TrueOut);
        Connect(graph, condition, right, condition.TrueOut);
        Connect(graph, condition, failure, condition.FalseOut);
        Connect(graph, left, join);
        Connect(graph, right, join);
        Connect(graph, join, end);

        var compiledCondition = Compile(graph).StartNode.Next!;

        Assert.Same(join, compiledCondition.ParallelTransitions[StepResult.True].JoinNode.Source);
        Assert.Same(failure, compiledCondition.OnFalse!.Source);
        Assert.False(compiledCondition.ParallelTransitions.ContainsKey(StepResult.False));
    }

    [Fact]
    public void ParallelBranchesWithoutJoin_AreRejected()
    {
        var start = new StartNodeViewModel();
        var left = new EndNodeViewModel();
        var right = new EndNodeViewModel();
        var graph = Graph(start, left, right);
        Connect(graph, start, left);
        Connect(graph, start, right);

        Assert.Throws<InvalidOperationException>(() => Compile(graph));
    }

    [Fact]
    public void DuplicateConnection_IsRejectedInsteadOfExecutingBranchTwice()
    {
        var start = new StartNodeViewModel();
        var end = new EndNodeViewModel();
        var graph = Graph(start, end);
        Connect(graph, start, end);
        Connect(graph, start, end);

        Assert.Throws<InvalidOperationException>(() => Compile(graph));
    }

    [Fact]
    public void ConditionalBranchesWithTwoNearestCommonNodes_AreRejected()
    {
        var start = new StartNodeViewModel();
        var left = new CheckVariableEqualityNodeViewModel();
        var right = new CheckVariableEqualityNodeViewModel();
        var firstJoin = new DelayNodeViewModel();
        var secondJoin = new DelayNodeViewModel();
        var end = new EndNodeViewModel();
        var graph = Graph(start, left, right, firstJoin, secondJoin, end);
        Connect(graph, start, left);
        Connect(graph, start, right);
        foreach (var condition in new[] { left, right })
        {
            Connect(graph, condition, firstJoin, condition.TrueOut);
            Connect(graph, condition, secondJoin, condition.FalseOut);
        }
        Connect(graph, firstJoin, end);
        Connect(graph, secondJoin, end);

        Assert.Throws<InvalidOperationException>(() => Compile(graph));
    }

    [Fact]
    public void CrossBranchSharedNodeBeforeMandatoryJoin_IsRejected()
    {
        var start = new StartNodeViewModel();
        var left = new DelayNodeViewModel();
        var right = new CheckVariableEqualityNodeViewModel();
        var shared = new DelayNodeViewModel();
        var join = new EndNodeViewModel();
        var graph = Graph(start, left, right, shared, join);
        Connect(graph, start, left);
        Connect(graph, start, right);
        Connect(graph, left, shared);
        Connect(graph, right, shared, right.TrueOut);
        Connect(graph, right, join, right.FalseOut);
        Connect(graph, shared, join);

        Assert.Throws<InvalidOperationException>(() => Compile(graph));
    }

    [Fact]
    public void ExternalEntranceIntoParallelBranch_IsRejected()
    {
        var start = new StartNodeViewModel();
        var left = new DelayNodeViewModel();
        var right = new DelayNodeViewModel();
        var external = new DelayNodeViewModel();
        var join = new EndNodeViewModel();
        var graph = Graph(start, left, right, external, join);
        Connect(graph, start, left);
        Connect(graph, start, right);
        Connect(graph, left, join);
        Connect(graph, right, join);
        Connect(graph, external, left);

        Assert.Throws<InvalidOperationException>(() => Compile(graph));
    }

    [Fact]
    public void CycleInsideParallelBranch_IsRejected()
    {
        var start = new StartNodeViewModel();
        var condition = new CheckVariableEqualityNodeViewModel();
        var repeat = new DelayNodeViewModel();
        var right = new DelayNodeViewModel();
        var join = new EndNodeViewModel();
        var graph = Graph(start, condition, repeat, right, join);
        Connect(graph, start, condition);
        Connect(graph, start, right);
        Connect(graph, condition, repeat, condition.TrueOut);
        Connect(graph, repeat, condition);
        Connect(graph, condition, join, condition.FalseOut);
        Connect(graph, right, join);

        Assert.Throws<InvalidOperationException>(() => Compile(graph));
    }

    [Fact]
    public void SerialLegacyCycle_RemainsSupported()
    {
        var start = new StartNodeViewModel();
        var condition = new CheckVariableEqualityNodeViewModel();
        var repeat = new DelayNodeViewModel();
        var end = new EndNodeViewModel();
        var graph = Graph(start, condition, repeat, end);
        Connect(graph, start, condition);
        Connect(graph, condition, repeat, condition.TrueOut);
        Connect(graph, repeat, condition);
        Connect(graph, condition, end, condition.FalseOut);

        var compiledCondition = Compile(graph).StartNode.Next!;

        Assert.Empty(compiledCondition.ParallelTransitions);
        Assert.Same(compiledCondition, compiledCondition.OnTrue!.Next);
    }

    [Fact]
    public void SuccessfulExitBeforeJoin_IsRejected()
    {
        var start = new StartNodeViewModel();
        var condition = new CheckVariableEqualityNodeViewModel();
        var deadEnd = new DelayNodeViewModel();
        var right = new DelayNodeViewModel();
        var join = new EndNodeViewModel();
        var graph = Graph(start, condition, deadEnd, right, join);
        Connect(graph, start, condition);
        Connect(graph, start, right);
        Connect(graph, condition, join, condition.TrueOut);
        Connect(graph, condition, deadEnd, condition.FalseOut);
        Connect(graph, right, join);

        Assert.Throws<InvalidOperationException>(() => Compile(graph));
    }

    [Fact]
    public void UnconnectedFalseFailureExit_DoesNotPreventValidJoin()
    {
        var start = new StartNodeViewModel();
        var condition = new CheckVariableEqualityNodeViewModel();
        var right = new DelayNodeViewModel();
        var join = new EndNodeViewModel();
        var graph = Graph(start, condition, right, join);
        Connect(graph, start, condition);
        Connect(graph, start, right);
        Connect(graph, condition, join, condition.TrueOut);
        Connect(graph, right, join);

        var fork = Compile(graph).StartNode.ParallelTransitions[StepResult.Next];

        Assert.Same(join, fork.JoinNode.Source);
        Assert.Null(fork.Branches[0].OnFalse);
    }

    [Fact]
    public void NestedDiamonds_HaveSeparateInnerAndOuterJoins()
    {
        var start = new StartNodeViewModel();
        var innerFork = new DelayNodeViewModel();
        var right = new DelayNodeViewModel();
        var innerLeft = new DelayNodeViewModel();
        var innerRight = new DelayNodeViewModel();
        var innerJoin = new DelayNodeViewModel();
        var outerJoin = new EndNodeViewModel();
        var graph = Graph(start, innerFork, right, innerLeft, innerRight, innerJoin, outerJoin);
        Connect(graph, start, innerFork);
        Connect(graph, start, right);
        Connect(graph, innerFork, innerLeft);
        Connect(graph, innerFork, innerRight);
        Connect(graph, innerLeft, innerJoin);
        Connect(graph, innerRight, innerJoin);
        Connect(graph, innerJoin, outerJoin);
        Connect(graph, right, outerJoin);

        var outer = Compile(graph).StartNode.ParallelTransitions[StepResult.Next];
        var inner = outer.Branches[0].ParallelTransitions[StepResult.Next];

        Assert.Same(outerJoin, outer.JoinNode.Source);
        Assert.Same(innerJoin, inner.JoinNode.Source);
        Assert.Equal(2, inner.Branches.Count);
    }

    [Fact]
    public void SameModbusSlaveInDifferentBranches_IsRejected()
    {
        var first = new ModbusWriteNodeViewModel { SlaveId = 23, Address = 1215, Value = 1 };
        var second = new ModbusWriteNodeViewModel { SlaveId = 23, Address = 1220, Value = 1 };

        Assert.Throws<InvalidOperationException>(() => Compile(TwoBranchGraph(first, second)));
    }

    [Fact]
    public void DutNetworkAndPowerChangeInDifferentBranches_AreRejected()
    {
        var selftest = new SelfTestCheckNodeViewModel();
        var power = new ModbusWriteNodeViewModel { SlaveId = 23, Address = 1200, Value = 0 };

        Assert.Throws<InvalidOperationException>(() => Compile(TwoBranchGraph(selftest, power)));
    }

    [Fact]
    public void DutNetworkAndHeaterInDifferentBranches_AreAllowed()
    {
        var selftest = new SelfTestCheckNodeViewModel();
        var heater = new ModbusWriteNodeViewModel { SlaveId = 23, Address = 1215, Value = 1 };

        var compiled = Compile(TwoBranchGraph(selftest, heater));

        Assert.Equal(2, compiled.StartNode.ParallelTransitions[StepResult.Next].Branches.Count);
    }

    [Fact]
    public void SameRegisterAddressOnAnotherDevice_DoesNotInheritHeaterSafety()
    {
        var power = new ModbusWriteNodeViewModel { SlaveId = 23, Address = 1215, Value = 1 };
        var graph = TwoBranchGraph(new SelfTestCheckNodeViewModel(), power);
        graph.Hardware!.Devices.Single(d => d.SlaveId == 23).IdentificationValue = 7;

        Assert.Throws<InvalidOperationException>(() => Compile(graph));
    }

    [Fact]
    public void OperatorPromptInsideParallelBranch_IsRejected()
    {
        Assert.Throws<InvalidOperationException>(() => Compile(TwoBranchGraph(
            new OperatorActionNodeViewModel(), new DelayNodeViewModel())));
    }

    [Fact]
    public void CycleInsideEnabledSubtestBody_InParallelBranchIsRejected()
    {
        var subtest = SubtestWithBodyCycle();

        Assert.Throws<InvalidOperationException>(() => Compile(TwoBranchGraph(
            subtest, new DelayNodeViewModel())));
    }

    [Fact]
    public void SameSubtestBodyCycle_OutsideParallelRegionRemainsSupported()
    {
        var start = new StartNodeViewModel();
        var subtest = SubtestWithBodyCycle();
        var end = new EndNodeViewModel();
        var graph = Graph(start, subtest, end);
        Connect(graph, start, subtest);
        Connect(graph, subtest, end);

        var compiled = Compile(graph);

        Assert.Same(subtest, compiled.StartNode.Next!.Source);
        Assert.Empty(compiled.StartNode.Next.ParallelTransitions);
    }

    [Fact]
    public void BoundedForSlaves_WithAcyclicBodyRemainsSupportedInsideParallelBranch()
    {
        var loop = new ForEachSlaveNodeViewModel { FromSlaveId = 1, ToSlaveId = 3, Step = 2 };
        var bodyStart = loop.BodyGraph.Nodes.OfType<BodyStartNodeViewModel>().Single();
        var bodyEnd = loop.BodyGraph.Nodes.OfType<BodyEndNodeViewModel>().Single();
        var load = new ModbusWriteNodeViewModel { UseCurrentSlaveId = true, Address = 1414, Value = 1 };
        loop.BodyGraph.Nodes.Add(load);
        Connect(loop.BodyGraph, bodyStart, load);
        Connect(loop.BodyGraph, load, bodyEnd);
        var independentLoad = new ModbusWriteNodeViewModel { SlaveId = 5, Address = 1414, Value = 1 };

        var graph = TwoBranchGraph(loop, independentLoad);
        var compiled = Compile(graph);
        Assert.Equal(2, compiled.StartNode.ParallelTransitions[StepResult.Next].Branches.Count);

        // Only the explicit selection can overlap the other branch once the range was edited.
        loop.SelectedSlaveIds = [1, 5];
        Assert.Contains("Modbus", Assert.Throws<InvalidOperationException>(() => Compile(graph)).Message);
        independentLoad.SlaveId = 3;
        Assert.Equal(2, Compile(graph).StartNode.ParallelTransitions[StepResult.Next].Branches.Count);
    }

    [Theory]
    [InlineData(1500)]
    [InlineData(1501)]
    public void SensorWriteAndDutNetworkInDifferentBranches_AreRejected(int address)
    {
        var sensor = new ModbusWriteNodeViewModel { SlaveId = 21, Address = (ushort)address, Value = 1 };

        Assert.Throws<InvalidOperationException>(() => Compile(TwoBranchGraph(
            sensor, new SelfTestCheckNodeViewModel())));
    }

    [Theory]
    [InlineData(1100)]
    [InlineData(1101)]
    [InlineData(1109)]
    [InlineData(1210)]
    [InlineData(1300)]
    [InlineData(1301)]
    [InlineData(1302)]
    [InlineData(1303)]
    public void OtherModelPowerWrites_AreRejectedInsideParallelRegion(int address)
    {
        var power = new ModbusWriteNodeViewModel { SlaveId = 23, Address = (ushort)address, Value = 0 };

        Assert.Throws<InvalidOperationException>(() => Compile(TwoBranchGraph(
            power, new DelayNodeViewModel())));
    }

    [Theory]
    [InlineData(1412)]
    [InlineData(1413)]
    [InlineData(1414)]
    [InlineData(1415)]
    [InlineData(1420)]
    [InlineData(1421)]
    [InlineData(1430)]
    public void PoeLoadChangesAndDutNetworkInDifferentBranches_AreRejected(int address)
    {
        var load = new ModbusWriteNodeViewModel { SlaveId = 1, Address = (ushort)address, Value = 1 };

        Assert.Throws<InvalidOperationException>(() => Compile(TwoBranchGraph(
            load, new SelfTestCheckNodeViewModel())));
    }

    [Fact]
    public void IndependentPoeLoadDevices_CanBeConfiguredInDifferentBranches()
    {
        var first = new ModbusWriteNodeViewModel { SlaveId = 1, Address = 1412, Value = 15000 };
        var second = new ModbusWriteNodeViewModel { SlaveId = 3, Address = 1414, Value = 1 };

        var compiled = Compile(TwoBranchGraph(first, second));

        Assert.Equal(2, compiled.StartNode.ParallelTransitions[StepResult.Next].Branches.Count);
    }

    [Fact]
    public void WorkingParallelProfile_KeepsHardwareSettingsAndDocumentedStageDifferences()
    {
        // Compare effective settings: editor saves may add defaults, renumber IDs
        // and move/recolor nested nodes without changing the hardware sequence.
        var original = NormalizeProfile(SourceProfile);
        var parallel = NormalizeProfile(ParallelProfile);
        Assert.Equal(original["deviceModel"]!.GetValue<string>(), parallel["deviceModel"]!.GetValue<string>());
        Assert.NotEqual(original["name"]!.GetValue<string>(), parallel["name"]!.GetValue<string>());
        Assert.Contains("Параллельная проверка", parallel["configurationName"]!.GetValue<string>());

        // The 16.11 production map intentionally enables bounded state-write
        // retries for EL-60v5 automatic-load controls. Keep every other hardware
        // field under the same strict comparison; do not rewrite either profile.
        var expectedHardware = original["hardware"]!.DeepClone();
        var retryRegisters = expectedHardware["Devices"]!.AsArray().OfType<JsonObject>()
            .Where(device => device["IdentificationValue"]?.GetValue<int>() == 4)
            .SelectMany(device => device["Registers"]!.AsArray().OfType<JsonObject>())
            .Where(register => register["Address"]!.GetValue<int>() is 1420 or 1421).ToArray();
        Assert.Equal(16, retryRegisters.Length);
        foreach (var register in retryRegisters) register["RetryWriteOnMismatch"] = true;
        Assert.True(JsonNode.DeepEquals(expectedHardware, parallel["hardware"]));
        var originalNodes = Stages(original);
        var parallelNodes = Stages(parallel);
        Assert.Equal(originalNodes.Keys.Order(), parallelNodes.Keys.Order());
        foreach (var (key, node) in originalNodes)
        {
            if (key is "10. DataTest" or SensorsStage or "Отчёт при ошибке" or BootStage or SelftestStage) continue;
            var copiedNode = parallelNodes[key];
            var expected = node.DeepClone().AsObject();
            var actual = copiedNode.DeepClone().AsObject();
            expected.Remove("id");
            actual.Remove("id");
            if (key == "15. Запись и проверка MAC")
            {
                var timeoutNode = expected["bodyGraph"]!["nodes"]!.AsArray()
                    .Single(n => n!["type"]!.GetValue<string>() == "Selftest Check")!;
                timeoutNode["timeoutMs"] = 250000;
            }
            Assert.True(JsonNode.DeepEquals(expected, actual), $"Changed original settings for stage {key}.");
        }

        AssertProTopology(original, parallel, parallelBoot: true);
        AssertBootAndSelftestParameters(originalNodes, parallelNodes);
        Assert.Equal("Start (connections v1)", original["nodes"]![0]!["type"]!.GetValue<string>());
        Assert.Equal(GraphSerializer.CatalogSerialsStartType, parallel["nodes"]![0]!["type"]!.GetValue<string>());
    }

    [Fact]
    public void OptimizedProfile_KeepsHardwareSequencesAndOtherStages()
    {
        var original = NormalizeProfile(SourceProfile);
        var optimized = NormalizeProfile(OptimizedProfile);
        Assert.Equal(original["deviceModel"]!.GetValue<string>(), optimized["deviceModel"]!.GetValue<string>());
        Assert.NotEqual(original["name"]!.GetValue<string>(), optimized["name"]!.GetValue<string>());
        Assert.NotEqual(original["configurationName"]!.GetValue<string>(), optimized["configurationName"]!.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(original["hardware"], optimized["hardware"]));
        AssertProTopology(original, optimized);

        var originalNodes = Stages(original);
        var optimizedNodes = Stages(optimized);
        Assert.Equal(originalNodes.Keys.Order(), optimizedNodes.Keys.Order());
        foreach (var (key, node) in originalNodes)
        {
            var copy = optimizedNodes[key];
            if (key is not ("02. Сброс PoE-нагрузок EL60v5" or "04. Настройка PoE-нагрузок EL60v5"))
            {
                Assert.True(JsonNode.DeepEquals(node, copy), $"Changed unrelated stage {key}.");
                continue;
            }

            var originalLoop = node["bodyGraph"]!["nodes"]!.AsArray()
                .Single(n => n!["type"]!.GetValue<string>() == "For Slaves")!;
            var loops = copy["bodyGraph"]!["nodes"]!.AsArray()
                .Where(n => n!["type"]!.GetValue<string>() == "For Slaves").ToArray();
            Assert.Equal(3, loops.Length);
            Assert.Equal("Start (parallel v1)", copy["bodyGraph"]!["nodes"]![0]!["type"]!.GetValue<string>());
            foreach (var loop in loops)
            {
                var normalized = loop!.DeepClone();
                foreach (var field in new[] { "id", "fromSlaveId", "toSlaveId" })
                    normalized[field] = originalLoop[field]!.DeepClone();
                normalized["body"]!["name"] = originalLoop["body"]!["name"]!.DeepClone();
                Assert.True(JsonNode.DeepEquals(originalLoop, normalized),
                    $"Changed per-device writes, verification, delays or transitions in stage {key}.");
            }

            var normalizedStage = copy.DeepClone();
            normalizedStage["bodyGraph"] = node["bodyGraph"]!.DeepClone();
            normalizedStage["description"] = node["description"]!.DeepClone();
            Assert.True(JsonNode.DeepEquals(node, normalizedStage));
        }
    }

    [Theory]
    [InlineData(ParallelProfile)]
    [InlineData(OptimizedProfile)]
    public void ParallelProfile_RoundTripKeepsForkJoinAndOldVersionGuard(string file)
    {
        using var modbus = new ModbusService();
        var originalVm = new TestViewModel(modbus, new SlaveManager(modbus));
        var profileName = GraphSerializer.Deserialize(ReadProfile(file), originalVm);
        AssertProFork(Compile(originalVm.RootGraph), parallelBoot: file == ParallelProfile);
        if (file == OptimizedProfile) AssertEl60Forks(originalVm.RootGraph);

        var saved = GraphSerializer.Serialize(originalVm, profileName);
        Assert.Equal(file == ParallelProfile ? GraphSerializer.CatalogSerialsStartType : "Start (connections v1)",
            JsonNode.Parse(saved)!["nodes"]![0]!["type"]!.GetValue<string>());
        var loadedVm = new TestViewModel(modbus, new SlaveManager(modbus));
        GraphSerializer.Deserialize(saved, loadedVm);

        AssertProFork(Compile(loadedVm.RootGraph), parallelBoot: file == ParallelProfile);
        if (file == OptimizedProfile) AssertEl60Forks(loadedVm.RootGraph);
        Assert.Equal(originalVm.RootGraph.ConfigurationName, loadedVm.RootGraph.ConfigurationName);
        Assert.Equal(originalVm.RootGraph.DeviceModel, loadedVm.RootGraph.DeviceModel);
        Assert.Equal(originalVm.RootGraph.Connections.Count, loadedVm.RootGraph.Connections.Count);
        Assert.Equal(2, loadedVm.RootGraph.Nodes.OfType<SubtestNodeViewModel>().Count(n => n.RunOnFailure));
        if (file == ParallelProfile)
        {
            Assert.Equal(3, loadedVm.RootGraph.QuickActions.Count);
            var reprint = Assert.Single(loadedVm.RootGraph.QuickActions, a => a.Name == "Повторить этикетку");
            var label = Assert.Single(reprint.Graph.Nodes.OfType<PrintLabelNodeViewModel>());
            Assert.True(label.UseLastTestLabel); Assert.Equal(1, label.Copies); Assert.Equal("", label.PrinterName);
            Compile(reprint.Graph);
            foreach (var (name, slave, address) in new[] { ("AC1", 23, 1200), ("UPS / АКБ", 17, 1706) })
            {
                var action = Assert.Single(loadedVm.RootGraph.QuickActions, a => a.Name == name);
                Assert.Equal(originalVm.RootGraph.QuickActions.Single(a => a.Name == name).Id, action.Id);
                Assert.Equal(TestBuilder.Models.ProfileActionDisplay.Toggle, action.Display);
                var binding = Assert.IsType<TestBuilder.Models.ProfileActionStateBinding>(action.StateBinding);
                foreach (var (graph, rule, value) in new[] { (action.Graph, binding.On, 1), (action.OffGraph, binding.Off, 0) })
                {
                    var write = Assert.Single(graph.Nodes.OfType<ModbusWriteNodeViewModel>());
                    var condition = Assert.Single(rule.Conditions);
                    Assert.True(condition.IsMapped(loadedVm.RootGraph.Hardware));
                    Assert.Equal(write.SlaveId, condition.SlaveId);
                    Assert.Equal(write.Address, condition.Address);
                    Assert.Equal(write.RegisterArea, condition.Area);
                    Assert.Equal(TestBuilder.Models.RegisterComparison.Equal, condition.Comparison);
                    Assert.Equal(value, condition.Value);
                    Assert.Equal(slave, write.SlaveId);
                    Assert.Equal(address, write.Address);
                    Assert.Equal(value, write.Value);
                    Assert.True(write.VerifyWrite);
                    Assert.False(write.UseCurrentSlaveId);
                    Assert.Equal(3, graph.Nodes.Count);
                    Assert.Equal(2, graph.Connections.Count);
                    Compile(graph);
                }
            }
        }
    }

    [Fact]
    public void SerialProfile_SerializationKeepsLegacyStartType()
    {
        using var modbus = new ModbusService();
        var vm = new TestViewModel(modbus, new SlaveManager(modbus));
        var name = GraphSerializer.Deserialize(ReadProfile(SourceProfile), vm);

        var json = GraphSerializer.Serialize(vm, name);

        Assert.DoesNotContain("parallel v1", json);
        Assert.Empty(Compile(vm.RootGraph).StartNode.ParallelTransitions);
    }

    [Fact]
    public void FutureParallelVersion_PreservesGraphForMigrationAndRejectsExecution()
    {
        using var modbus = new ModbusService();
        using var vm = new TestViewModel(modbus, new SlaveManager(modbus));
        var profile = JsonNode.Parse(ReadProfile(ParallelProfile))!;
        profile["nodes"]![0]!["type"] = "Start (parallel v2)";
        var name = GraphSerializer.Deserialize(profile.ToJsonString(), vm);

        var legacy = Assert.Single(vm.Nodes.OfType<LegacyNodeViewModel>());
        Assert.Equal("Start (parallel v2)", legacy.Title);
        Assert.False(legacy.CanMigrate);
        Assert.Equal(profile["connections"]!.AsArray().Count, vm.Connections.Count);
        var saved = GraphSerializer.Serialize(vm, name);
        GraphSerializer.Deserialize(saved, vm);
        Assert.Equal("Start (parallel v2)", Assert.Single(vm.Nodes.OfType<LegacyNodeViewModel>()).Title);
        Assert.Equal(profile["connections"]!.AsArray().Count, vm.Connections.Count);
        Assert.Contains("обновите ноду", Assert.Throws<InvalidOperationException>(() => Compile(vm.RootGraph)).Message);
        Assert.Throws<InvalidOperationException>(() =>
            GraphCompiler.ValidateRunConnections(vm.RootGraph, vm.RootGraph.Hardware, null));
    }

    [Fact]
    public void ParallelLoopBody_SerializationGuardsBothBodyAndContainingRoot()
    {
        using var modbus = new ModbusService();
        var vm = new TestViewModel(modbus, new SlaveManager(modbus));
        vm.RootGraph.Clear();
        var start = new StartNodeViewModel();
        var loop = new ForEachSlaveNodeViewModel { FromSlaveId = 1, ToSlaveId = 1 };
        var end = new EndNodeViewModel();
        foreach (var node in new NodeViewModel[] { start, loop, end }) vm.RootGraph.Nodes.Add(node);
        Connect(vm.RootGraph, start, loop);
        Connect(vm.RootGraph, loop, end);
        var bodyStart = loop.BodyGraph.Nodes.OfType<BodyStartNodeViewModel>().Single();
        var bodyEnd = loop.BodyGraph.Nodes.OfType<BodyEndNodeViewModel>().Single();
        var first = new DelayNodeViewModel();
        var second = new DelayNodeViewModel();
        loop.BodyGraph.Nodes.Add(first);
        loop.BodyGraph.Nodes.Add(second);
        Connect(loop.BodyGraph, bodyStart, first);
        Connect(loop.BodyGraph, bodyStart, second);
        Connect(loop.BodyGraph, first, bodyEnd);
        Connect(loop.BodyGraph, second, bodyEnd);

        var json = GraphSerializer.Serialize(vm, "Nested parallel");

        Assert.Contains("\"type\": \"Start (parallel v1)\"", json);
        Assert.Contains("\"type\": \"Body Start (parallel v1)\"", json);
        var loaded = new TestViewModel(modbus, new SlaveManager(modbus));
        GraphSerializer.Deserialize(json, loaded);
        var body = loaded.RootGraph.Nodes.OfType<ForEachSlaveNodeViewModel>().Single().BodyGraph;
        var fork = Compile(body).StartNode.ParallelTransitions[StepResult.Next];
        Assert.Equal(2, fork.Branches.Count);
        Assert.IsType<BodyEndNodeViewModel>(fork.JoinNode.Source);
    }

    [Theory]
    [InlineData("sourceNodeId", "missing")]
    [InlineData("targetNodeId", "missing")]
    [InlineData("sourceConnector", "missing")]
    [InlineData("targetConnector", "missing")]
    public void MalformedSavedConnection_IsRejectedInsteadOfDroppingBranch(string property, string value)
    {
        using var modbus = new ModbusService();
        var vm = new TestViewModel(modbus, new SlaveManager(modbus));
        var existingNodes = vm.RootGraph.Nodes.ToArray();
        var existingConnections = vm.RootGraph.Connections.ToArray();
        vm.RootGraph.Title = "Несохранённый граф";
        vm.RootGraph.DeviceModel = "Исходная модель";
        var profile = JsonNode.Parse(ReadProfile(ParallelProfile))!;
        var connection = profile["connections"]!.AsArray()
            .First(c => c!["sourceNodeId"]!.GetValue<string>() == "4")!;
        connection[property] = value;

        Assert.Throws<InvalidOperationException>(() => GraphSerializer.Deserialize(profile.ToJsonString(), vm));
        Assert.Equal(existingNodes, vm.RootGraph.Nodes);
        Assert.Equal(existingConnections, vm.RootGraph.Connections);
        Assert.Equal("Несохранённый граф", vm.RootGraph.Title);
        Assert.Equal("Исходная модель", vm.RootGraph.DeviceModel);
    }

    private static void AssertEl60Forks(GraphWorkspaceViewModel root)
    {
        foreach (var prefix in new[] { "02.", "04." })
        {
            var stage = root.Nodes.OfType<SubtestNodeViewModel>().Single(n => n.Name.StartsWith(prefix));
            var fork = Compile(stage.BodyGraph, root.Hardware).StartNode.ParallelTransitions[StepResult.Next];
            Assert.IsType<EndNodeViewModel>(fork.JoinNode.Source);
            var loops = fork.Branches.Select(n => Assert.IsType<ForEachSlaveNodeViewModel>(n.Source)).ToArray();
            Assert.Equal(new[] { (1, 5), (7, 11), (13, 15) },
                loops.Select(n => ((int)n.FromSlaveId, (int)n.ToSlaveId)));
            Assert.All(loops, loop =>
            {
                Assert.Equal(2, loop.Step);
                Assert.True(loop.StopOnError);
            });
            Assert.All(fork.Branches, branch =>
            {
                Assert.Same(fork.JoinNode, branch.Next);
                Assert.Null(branch.OnFalse);
            });
        }
    }

    private static void AssertProFork(CompiledGraph graph, bool parallelBoot)
    {
        var power = FindNode(graph.StartNode, n => n.Source is SubtestNodeViewModel s && s.Name.StartsWith("05."));
        if (parallelBoot)
        {
            var bootFork = power.ParallelTransitions[StepResult.True];
            Assert.Equal(new[] { ParallelBootStage, HeaterStage },
                bootFork.Branches.Select(n => ((SubtestNodeViewModel)n.Source!).Name));
            Assert.Equal(SerialAndSelftestStage, ((SubtestNodeViewModel)bootFork.JoinNode.Source!).Name);
            Assert.Equal(SecondHeaterStage, ((SubtestNodeViewModel)bootFork.Branches[1].OnTrue!.Source!).Name);
            Assert.Same(bootFork.JoinNode, bootFork.Branches[0].OnTrue);
            Assert.Same(bootFork.JoinNode, bootFork.Branches[1].OnTrue!.OnTrue);
            Assert.Equal(SensorsStage, ((SubtestNodeViewModel)bootFork.JoinNode.OnTrue!.Source!).Name);

            var body = Compile(((SubtestNodeViewModel)bootFork.JoinNode.Source!).BodyGraph);
            var serial = Assert.IsType<TestNode>(body.StartNode.Next);
            Assert.IsType<GetSerialNumberFromServerNodeViewModel>(serial.Source);
            Assert.IsType<CheckVariableRangeNodeViewModel>(serial.OnTrue!.Source);
            var settle = serial.OnTrue.OnTrue!;
            Assert.IsType<DelayNodeViewModel>(settle.Source);
            Assert.IsType<SelfTestCheckNodeViewModel>(settle.Next!.Source);
            return;
        }

        Assert.Empty(power.ParallelTransitions);
        var boot = Assert.IsType<TestNode>(power.OnTrue);
        Assert.Equal(BootStage, Assert.IsType<SubtestNodeViewModel>(boot.Source).Name);
        var fork = boot.ParallelTransitions[StepResult.True];
        Assert.Equal(new[] { SelftestStage, HeaterStage },
            fork.Branches.Select(n => ((SubtestNodeViewModel)n.Source!).Name));
        Assert.Equal(SensorsStage, ((SubtestNodeViewModel)fork.JoinNode.Source!).Name);
        Assert.Equal(SecondHeaterStage, ((SubtestNodeViewModel)fork.Branches[1].OnTrue!.Source!).Name);
        Assert.Same(fork.JoinNode, fork.Branches[0].OnTrue);
        Assert.Same(fork.JoinNode, fork.Branches[1].OnTrue!.OnTrue);
    }

    private static TestNode FindNode(TestNode start, Func<TestNode, bool> predicate)
    {
        var pending = new Stack<TestNode>();
        var visited = new HashSet<TestNode>();
        pending.Push(start);
        while (pending.TryPop(out var node))
        {
            if (!visited.Add(node)) continue;
            if (predicate(node)) return node;
            foreach (var next in new[] { node.Next, node.OnTrue, node.OnFalse })
                if (next != null) pending.Push(next);
            foreach (var fork in node.ParallelTransitions.Values)
            {
                pending.Push(fork.JoinNode);
                foreach (var branch in fork.Branches) pending.Push(branch);
            }
        }
        throw new InvalidOperationException("Expected node was not compiled.");
    }

    private static GraphWorkspaceViewModel TwoBranchGraph(NodeViewModel left, NodeViewModel right)
    {
        var start = new StartNodeViewModel();
        var end = new EndNodeViewModel();
        var graph = Graph(start, left, right, end);
        graph.Hardware = new HardwareConfiguration
        {
            Devices = new() { Device(23, 8, 1215, 1220), Device(1, 4, 1412, 1413, 1414, 1415, 1420, 1421, 1430),
                Device(3, 4, 1414), Device(5, 4, 1414) }
        };
        Connect(graph, start, left);
        Connect(graph, start, right);
        Connect(graph, left, end);
        Connect(graph, right, end);
        return graph;

        static DeviceDefinition Device(byte slave, ushort identification, params int[] addresses) => new()
        {
            SlaveId = slave,
            IdentificationValue = identification,
            Registers = addresses.Select(a => new RegisterDefinition { Address = a, Writable = true }).ToList()
        };
    }

    private static SubtestNodeViewModel SubtestWithBodyCycle()
    {
        var subtest = new SubtestNodeViewModel { Name = "Циклический подтест", IsEnabled = true };
        var start = subtest.BodyGraph.Nodes.OfType<StartNodeViewModel>().Single();
        var end = subtest.BodyGraph.Nodes.OfType<EndNodeViewModel>().Single();
        var condition = new CheckVariableEqualityNodeViewModel();
        var repeat = new DelayNodeViewModel { Milliseconds = 0 };
        subtest.BodyGraph.Nodes.Add(condition);
        subtest.BodyGraph.Nodes.Add(repeat);
        Connect(subtest.BodyGraph, start, condition);
        Connect(subtest.BodyGraph, condition, repeat, condition.TrueOut);
        Connect(subtest.BodyGraph, repeat, condition);
        Connect(subtest.BodyGraph, condition, end, condition.FalseOut);
        return subtest;
    }

    private static GraphWorkspaceViewModel Graph(params NodeViewModel[] nodes)
    {
        var graph = new GraphWorkspaceViewModel();
        foreach (var node in nodes) graph.Nodes.Add(node);
        return graph;
    }

    private static void Connect(GraphWorkspaceViewModel graph, NodeViewModel source, NodeViewModel target,
        ConnectorViewModel? output = null) => graph.Connections.Add(new ConnectionViewModel(
            output ?? source.Output[0], target.Input[0]));

    private static CompiledGraph Compile(GraphWorkspaceViewModel graph, HardwareConfiguration? profileHardware = null)
    {
        using var modbus = new ModbusService();
        using var http = new HttpRequestService();
        using var compiler = new GraphCompiler(modbus, http, NullLogger.Instance) { ProfileHardware = profileHardware };
        return compiler.Compile(graph);
    }

    private static string ReadProfile(string filename) => File.ReadAllText(TestBuilder.Tests.Support.TestProfilePaths.Find(filename));

    private static JsonNode NormalizeProfile(string filename)
    {
        using var modbus = new ModbusService();
        using var vm = new TestViewModel(modbus, new SlaveManager(modbus));
        var name = GraphSerializer.Deserialize(ReadProfile(filename), vm);
        var profile = JsonNode.Parse(GraphSerializer.Serialize(vm, name))!;
        NormalizeForComparison(profile);
        return profile;

        static void NormalizeForComparison(JsonNode? node)
        {
            if (node is JsonObject obj)
            {
                foreach (var field in new[] { "x", "y", "color" }) obj.Remove(field);
                // A saved debug number has no effect when the node requests the number from the server.
                if (obj["useFixedSerialNumber"]?.GetValue<bool>() == false)
                    obj.Remove("fixedSerialNumber");
                if (obj["nodes"] is JsonArray nodes && obj["connections"] is JsonArray connections)
                    NormalizeGraphNodeIds(nodes, connections);
                foreach (var property in obj) NormalizeForComparison(property.Value);
            }
            else if (node is JsonArray array)
                foreach (var item in array) NormalizeForComparison(item);
        }
    }

    private static Dictionary<string, JsonNode> Stages(JsonNode profile) => profile["nodes"]!.AsArray()
        .OfType<JsonObject>().Where(node => node["name"] != null).ToDictionary(StageKey, node => (JsonNode)node);

    private static string StageKey(JsonNode node)
    {
        var name = node["name"]?.GetValue<string>();
        if (name == null) return node["type"]!.GetValue<string>().Split(' ')[0];
        if (name == ParallelBootStage) return BootStage;
        if (name == SerialAndSelftestStage) return SelftestStage;
        return name.StartsWith("10. DataTest", StringComparison.Ordinal) ? "10. DataTest" : name;
    }

    private static void AssertBootAndSelftestParameters(Dictionary<string, JsonNode> original, Dictionary<string, JsonNode> parallel)
    {
        var originalBoot = Actions(original[BootStage]);
        var originalSelftest = Actions(original[SelftestStage]);
        originalBoot.Single(node => (string?)node["type"] == "Read Selftest Field (v1)")["timeoutMs"] = 250000;
        originalSelftest.Single(node => (string?)node["type"] == "Selftest Check")["timeoutMs"] = 250000;
        Assert.Equal(originalBoot.Take(3).Select(node => node.ToJsonString()),
            Actions(parallel[BootStage]).Select(node => node.ToJsonString()));
        Assert.Equal(originalBoot.Skip(3).Concat(originalSelftest).Select(node => node.ToJsonString()),
            Actions(parallel[SelftestStage]).Select(node => node.ToJsonString()));

        static JsonObject[] Actions(JsonNode stage) => stage["bodyGraph"]!["nodes"]!.AsArray().OfType<JsonObject>()
            .Where(node => (string?)node["type"] is not ("Start" or "End")).Select(node =>
            {
                var copy = node.DeepClone().AsObject();
                copy.Remove("id");
                return copy;
            }).ToArray();
    }

    private static void AssertProTopology(JsonNode original, JsonNode parallel, bool parallelBoot = false)
    {
        var expected = Links(original).ToList();
        Assert.True(expected.Remove($"{SelftestStage}|Success|{HeaterStage}|In"));
        expected.Add($"{SelftestStage}|Success|{SensorsStage}|In");
        if (parallelBoot)
        {
            Assert.True(expected.Remove($"{SecondHeaterStage}|Success|{SensorsStage}|In"));
            expected.Add($"05. Подача питания DUT|Success|{HeaterStage}|In");
            expected.Add($"{SecondHeaterStage}|Success|{SelftestStage}|In");
        }
        else
            expected.Add($"{BootStage}|Success|{HeaterStage}|In");
        Assert.Equal(expected.Order(StringComparer.Ordinal), Links(parallel).Order(StringComparer.Ordinal));

        static IEnumerable<string> Links(JsonNode profile)
        {
            var byId = profile["nodes"]!.AsArray().OfType<JsonObject>()
                .ToDictionary(node => node["id"]!.GetValue<string>(), StageKey);
            return profile["connections"]!.AsArray().OfType<JsonObject>().Select(c =>
                $"{byId[c["sourceNodeId"]!.GetValue<string>()]}|{c["sourceConnector"]}|" +
                $"{byId[c["targetNodeId"]!.GetValue<string>()]}|{c["targetConnector"]}");
        }
    }

    private static void NormalizeGraphNodeIds(JsonArray nodes, JsonArray connections)
    {
        // These comparisons cover behavior and transitions across profile variants.
        // ID preservation during save is checked by the round-trip tests.
        var ids = nodes.Select((node, index) => (Old: node!["id"]!.GetValue<string>(), New: index.ToString()))
            .ToDictionary(id => id.Old, id => id.New);
        foreach (var node in nodes) node!["id"] = ids[node["id"]!.GetValue<string>()];
        foreach (var connection in connections)
        {
            connection!["sourceNodeId"] = ids[connection["sourceNodeId"]!.GetValue<string>()];
            connection["targetNodeId"] = ids[connection["targetNodeId"]!.GetValue<string>()];
        }
    }
}
