using System.Text.Json;
using TestBuilder.Domain.Modbus;
using TestBuilder.Domain.Steps;
using TestBuilder.Services;
using TestBuilder.Services.Graph;
using TestBuilder.Services.Modbus;
using TestBuilder.Tests.Support;
using TestBuilder.ViewModels;
using TestBuilder.ViewModels.StepVM;

namespace TestBuilder.Tests.SerializationTests;

public class FullProfileSerializationTests
{
    [Theory]
    [InlineData("PSW+UPS-Box 8x2Pro · Параллельная проверка с SFP · 11.11.26.json", 32, "PSW+UPS-Box 8x2Pro")]
    [InlineData("PSW-2G6F+ · Полная проверка · 11.11.26.json", 6, "PSW-2G6F+")]
    [InlineData("RTL-SW · Проверка платы · 11.11.26.json", 313, "RTL-SW")]
    [InlineData("RTL-POE · Проверка платы · 11.11.26.json", 312, "RTL-POE")]
    public void StandardProfileUsesDisplayFilenameAndCatalogModel(string filename, int code, string serverType)
    {
        var path = TestProfilePaths.Find(filename);
        using var profile = ReadProfile(filename);
        Assert.Equal(Path.GetFileNameWithoutExtension(path), GraphSerializer.ReadProfile(path).DisplayName);
        Assert.True(profile.RootElement.GetProperty("useCatalogSerials").GetBoolean());
        var catalog = EquipmentCatalog.Load(Path.GetDirectoryName(path)!);
        var model = catalog.Resolve(profile.RootElement.GetProperty("deviceModelId").GetString(), null);
        Assert.Equal(code, model!.LabelCode);
        Assert.Equal(serverType, model.EffectiveServerDeviceType);
    }
    [Theory]
    [InlineData("", "", "Dut.cpu_id")]
    [InlineData("33", " (prefix v1)", "")]
    public void SerialSettingsAndReportSourceSurviveCloningAndProfileRoundTrip(string prefix, string typeSuffix, string cpuIdVariableName)
    {
        using var modbus = new ModbusService();
        using var vm = new TestViewModel(modbus, new SlaveManager(modbus));
        var serial = new GetSerialNumberFromServerNodeViewModel
        {
            DeviceType = "new-model",
            ExpectedSerialPrefix = prefix,
            CpuIdVariableName = cpuIdVariableName
        };
        var report = new BuildTestReportNodeViewModel
        {
            SerialVariableName = "Dut.SerialNumber",
            ExpectedSerialPrefix = prefix
        };
        vm.RootGraph.Nodes.Add(serial.Clone());
        vm.RootGraph.Nodes.Add(report.Clone());

        var json = GraphSerializer.Serialize(vm, "New product");
        Assert.Contains($"\"Get Serial Number{typeSuffix}\"", json);
        Assert.Contains($"\"Build Test Report{typeSuffix}\"", json);
        GraphSerializer.Deserialize(json, vm);

        var restoredSerial = Assert.Single(vm.RootGraph.Nodes.OfType<GetSerialNumberFromServerNodeViewModel>());
        var restoredReport = Assert.Single(vm.RootGraph.Nodes.OfType<BuildTestReportNodeViewModel>());
        Assert.Equal("new-model", restoredSerial.DeviceType);
        Assert.Equal(prefix, restoredSerial.ExpectedSerialPrefix);
        Assert.Equal(cpuIdVariableName, restoredSerial.CpuIdVariableName);
        Assert.Equal("Dut.SerialNumber", restoredReport.SerialVariableName);
        Assert.Equal(prefix, restoredReport.ExpectedSerialPrefix);
    }

    [Theory]
    [InlineData("PSW-2G6F+ · Полная проверка · 11.11.26.json", "/test.shtml")]
    [InlineData("PSW_UPS_Box_8x2Pro_full_algorithm_polling.json", "/cgi-bin/luci/admin/statistics/deviceinfo")]
    public void SelftestUrlsFollowSwitchFamily(string profileFile, string expectedPath)
    {
        using var profile = ReadProfile(profileFile);
        var selftestNodes = AllNodes(profile.RootElement)
            .Where(node => node.GetProperty("type").GetString() == "Selftest Check")
            .ToArray();

        Assert.NotEmpty(selftestNodes);
        Assert.All(selftestNodes, node => Assert.Contains(expectedPath,
            node.GetProperty("url").GetString(), StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("PSW-2G6F+ · Полная проверка · 11.11.26.json", "Set PSW MAC (UDP)", "Set Pro MAC")]
    [InlineData("PSW_UPS_Box_8x2Pro_full_algorithm_polling.json", "Set Pro MAC", "Set PSW MAC (UDP)")]
    public void MacWriterFollowsSwitchFamily(string profileFile, string expectedType, string forbiddenType)
    {
        using var profile = ReadProfile(profileFile);
        var types = AllNodes(profile.RootElement)
            .Select(node => node.GetProperty("type").GetString()).ToArray();

        Assert.Contains(expectedType, types);
        Assert.DoesNotContain(forbiddenType, types);
    }

    [Theory]
    [InlineData("PSW_UPS_Box_8x2Pro_full_algorithm_polling.json")]
    [InlineData("PSW_UPS_Box_8x2Pro_parallel_el60.json")]
    public void ProProfilesCheckBothSfpPortsAtGigabit(string file)
    {
        using var profile = ReadProfile(file);
        using var modbus = new ModbusService();
        using var vm = new TestViewModel(modbus, new SlaveManager(modbus));
        GraphSerializer.Deserialize(profile.RootElement.GetRawText(), vm);
        var subtest = vm.RootGraph.Nodes.OfType<SubtestNodeViewModel>()
            .Single(n => n.Name == "10. DataTest портов 0..9");
        var node = subtest.BodyGraph.Nodes.OfType<RunDataTestNodeViewModel>().Single();
        Assert.True(node.AllowGigabit);
        Assert.True(node.Bidirectional);
        Assert.True(node.FailOnError);
        Assert.True(subtest.StopOnError);
        Assert.Equal(5000, node.DurationMs);
        Assert.Equal(1, node.AllowedLossPercent);
        Assert.Equal(2, node.AllowedTxDeficitPercent);
        var lines = node.PortsText.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(5, lines.Length);
        Assert.Equal("port8-9,192.168.0.10,192.168.0.11,1000", lines[4]);
        Assert.All(lines.Take(4), line => Assert.EndsWith(",100", line));
        Assert.NotNull(new GraphCompiler(modbus, NullLogger.Instance).Compile(vm.RootGraph));
        var serialized = GraphSerializer.Serialize(vm, file);
        GraphSerializer.Deserialize(serialized, vm);
        var restored = vm.RootGraph.Nodes.OfType<SubtestNodeViewModel>()
            .Single(n => n.Name == "10. DataTest портов 0..9")
            .BodyGraph.Nodes.OfType<RunDataTestNodeViewModel>().Single();
        Assert.True(restored.AllowGigabit);
        Assert.Equal(node.PortsText, restored.PortsText);
        Assert.True(restored.Bidirectional);
    }

    [Fact]
    public void StandProfileTestsEightCopperLinesAndBothSfpPortsAfterRoundTrip()
    {
        using var profile = ReadProfile("PSW+UPS-Box 8x2Pro · Параллельная проверка с SFP · 11.11.26.json");
        using var modbus = new ModbusService();
        using var vm = new TestViewModel(modbus, new SlaveManager(modbus));
        GraphSerializer.Deserialize(profile.RootElement.GetRawText(), vm);
        GraphSerializer.Deserialize(GraphSerializer.Serialize(vm, "Stand"), vm);
        var subtest = vm.RootGraph.Nodes.OfType<SubtestNodeViewModel>().Single(n => n.Name.StartsWith("10. DataTest"));
        var copper = subtest.BodyGraph.Nodes.OfType<RunDataTestNodeViewModel>().Single();
        Assert.False(copper.AllowGigabit);
        var pairs = copper.PortsText.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(4, pairs.Length);
        Assert.All(pairs, p => Assert.EndsWith(",100", p));
        Assert.Contains("Медь 4,192.168.0.10,192.168.0.11,100", pairs);
        Assert.DoesNotContain("192.168.0.8,", copper.PortsText);
        var sfp = subtest.BodyGraph.Nodes.OfType<SubtestNodeViewModel>().Single();
        Assert.True(sfp.IsEnabled);
        Assert.True(sfp.StopOnError);
        var gigabit = sfp.BodyGraph.Nodes.OfType<RunDataTestNodeViewModel>().Single();
        Assert.True(gigabit.AllowGigabit);
        Assert.Equal("SFP,192.168.0.8,192.168.0.9,1000", gigabit.PortsText);
        Assert.True(gigabit.Bidirectional);
        Assert.True(gigabit.FailOnError);
        var waits = vm.RootGraph.Nodes.OfType<SubtestNodeViewModel>()
            .SelectMany(n => n.BodyGraph.Nodes.OfType<SelfTestCheckNodeViewModel>()).ToArray();
        Assert.Equal(3, waits.Length);
        Assert.All(waits, wait => Assert.Equal(250000, wait.TimeoutMs));
        Assert.Equal("cpu_id", Assert.Single(waits, wait => wait.IsReadingField).ReadField);
        Assert.Contains(subtest.BodyGraph.Connections, c => ReferenceEquals(c.Source.Parent, copper) && ReferenceEquals(c.Target.Parent, sfp));
        Assert.NotNull(new GraphCompiler(modbus, NullLogger.Instance).Compile(vm.RootGraph));
    }

    [Theory]
    [InlineData("Check Register Range (capture v1)")]
    [InlineData("Check Variable Equality (capture v1)")]
    [InlineData("Compare Variables (capture v1)")]
    [InlineData("Wait Variable Until (capture v1)")]
    public void ResultCaptureTypeRequiresName(string type)
    {
        var json = JsonSerializer.Serialize(new
        {
            name = "capture",
            nodes = new[] { new { id = "0", type, x = 0, y = 0 } },
            connections = Array.Empty<object>()
        });
        using var modbus = new ModbusService();
        using var vm = new TestViewModel(modbus, new SlaveManager(modbus));
        var error = Assert.Throws<InvalidOperationException>(() => GraphSerializer.Deserialize(json, vm));
        Assert.Contains("Укажите переменную результата", error.Message);
    }

    [Fact]
    public void CustomLabelTemplateTravelsWithProfileAndClone()
    {
        using var modbus = new ModbusService();
        using var vm = new TestViewModel(modbus, new SlaveManager(modbus));
        var template = new LabelTemplateDefinition { Name = "New product", Command = "^XA^FD{{Serial}}^FS^XZ", WidthDots = 500 };
        var node = new PrintLabelNodeViewModel { LabelTemplate = template };
        vm.RootGraph.Nodes.Add(node);
        var json = GraphSerializer.Serialize(vm, "Custom label");
        Assert.Contains("labelTemplate", json);
        GraphSerializer.Deserialize(json, vm);
        var restored = Assert.Single(vm.RootGraph.Nodes.OfType<PrintLabelNodeViewModel>());
        Assert.Equal(template.Id, restored.LabelTemplate!.Id);
        Assert.Equal(500, restored.LabelTemplate.WidthDots);
        template.Command = "modified";
        Assert.Equal("^XA^FD{{Serial}}^FS^XZ", restored.LabelTemplate.Command);
        var clone = Assert.IsType<PrintLabelNodeViewModel>(restored.Clone());
        restored.LabelTemplate.Command = "changed again";
        Assert.Equal("^XA^FD{{Serial}}^FS^XZ", clone.LabelTemplate!.Command);
    }

    private static JsonDocument ReadProfile(string file) => JsonDocument.Parse(File.ReadAllText(TestProfilePaths.Find(file)));

    private static IEnumerable<JsonElement> AllNodes(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            if (element.TryGetProperty("type", out _)) yield return element;
            foreach (var property in element.EnumerateObject())
                foreach (var node in AllNodes(property.Value)) yield return node;
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
                foreach (var node in AllNodes(item)) yield return node;
        }
    }

    [Fact]
    public void LegacyGigabitDataTestProfile_IsMigratedTo100Mbit()
    {
        const string json = """
            {
              "name": "legacy-data-test",
              "nodes": [
                {
                  "id": "0",
                  "type": "Run Data Test",
                  "x": 0,
                  "y": 0,
                  "targetBandwidthMbps": 1000,
                  "portsText": "port0-1,192.168.0.2,192.168.0.3,1000"
                }
              ],
              "connections": []
            }
            """;

        using var modbus = new ModbusService();
        var viewModel = new TestViewModel(modbus, new SlaveManager(modbus));

        GraphSerializer.Deserialize(json, viewModel);

        var dataTestNode = viewModel.RootGraph.Nodes.OfType<RunDataTestNodeViewModel>().Single();
        Assert.Equal(100, dataTestNode.TargetBandwidthMbps);
        Assert.Equal("port0-1,192.168.0.2,192.168.0.3,100", dataTestNode.PortsText);
        Assert.Equal(2.0, dataTestNode.AllowedTxDeficitPercent);
        Assert.True(dataTestNode.Bidirectional);
    }

    [Fact]
    public void FullPollingProfile_LoadsThroughApplicationSerializer()
    {
        var profilePath = TestProfilePaths.Find("PSW_UPS_Box_8x2Pro_full_algorithm_polling.json");
        var json = File.ReadAllText(profilePath);

        using var modbus = new ModbusService();
        var viewModel = new TestViewModel(modbus, new SlaveManager(modbus));

        var profileName = GraphSerializer.Deserialize(json, viewModel);

        Assert.Equal("PSW_UPS_Box_8x2Pro_full_algorithm_polling", profileName);
        Assert.True(GraphConnectionRequirements.RequiresStandConnection(viewModel.RootGraph));
        var startupSubtest = viewModel.RootGraph.Nodes
            .OfType<SubtestNodeViewModel>()
            .Single(node => node.Name == "06. Загрузка DUT и получение серийного номера");
        var dataTestSubtest = viewModel.RootGraph.Nodes
            .OfType<SubtestNodeViewModel>()
            .Single(node => node.Name == "10. DataTest портов 0..9");
        var inOutSubtest = viewModel.RootGraph.Nodes
            .OfType<SubtestNodeViewModel>()
            .Single(node => node.Name == "09a. Проверка Sensor1 и Sensor2");
        var batterySubtest = viewModel.RootGraph.Nodes
            .OfType<SubtestNodeViewModel>()
            .Single(node => node.Name == "проверка акб (упс)");
        var reportSubtest = viewModel.RootGraph.Nodes
            .OfType<SubtestNodeViewModel>()
            .Single(node => node.Name == "17. Отчёт о проверке");
        var emergencyShutdownSubtest = viewModel.RootGraph.Nodes
            .OfType<SubtestNodeViewModel>()
            .Single(node => node.Name == "Аварийное выключение стенда");
        var failureReportSubtest = viewModel.RootGraph.Nodes
            .OfType<SubtestNodeViewModel>()
            .Single(node => node.Name == "Отчёт при ошибке");
        var serialSubtest = viewModel.RootGraph.Nodes
            .OfType<SubtestNodeViewModel>()
            .Single(node => node.Name == "15. Запись и проверка MAC");
        var printSubtest = viewModel.RootGraph.Nodes
            .OfType<SubtestNodeViewModel>()
            .Single(node => node.Name == "16. Печать этикеток");
        Assert.Contains(viewModel.AvailableNodes, node => node is ReadHttpVariableNodeViewModel);
        Assert.DoesNotContain(viewModel.AvailableNodes, node => node.Title == "Check IO-2 Sensors and Relay");
        Assert.False(reportSubtest.RunOnFailure);
        Assert.True(emergencyShutdownSubtest.RunOnFailure);
        Assert.True(failureReportSubtest.RunOnFailure);
        Assert.True(
            viewModel.RootGraph.Nodes.IndexOf(emergencyShutdownSubtest) <
            viewModel.RootGraph.Nodes.IndexOf(failureReportSubtest));
        var buildReport = reportSubtest.BodyGraph.Nodes.OfType<BuildTestReportNodeViewModel>().Single();
        var sendReport = reportSubtest.BodyGraph.Nodes.OfType<SendTestReportNodeViewModel>().Single();
        Assert.Empty(reportSubtest.BodyGraph.Nodes.OfType<OperatorActionNodeViewModel>());
        Assert.Equal("SerialNumber", buildReport.SerialVariableName);
        Assert.Equal("TestReportText", buildReport.ReportVariableName);
        Assert.Equal("production", buildReport.TestType);
        Assert.Equal("TestReportText", sendReport.ReportVariableName);
        Assert.Equal("https://iccid.fort-telecom.ru", sendReport.ServerBaseUrl);
        Assert.Contains(
            reportSubtest.BodyGraph.Connections,
            connection => ReferenceEquals(connection.Source, buildReport.TrueOut) &&
                          ReferenceEquals(connection.Target, sendReport.In));
        Assert.Empty(reportSubtest.BodyGraph.Nodes.OfType<SelfTestCheckNodeViewModel>());
        Assert.Contains(
            reportSubtest.BodyGraph.Connections,
            connection => connection.Source.Parent is StartNodeViewModel &&
                          ReferenceEquals(connection.Target.Parent, buildReport));

        Assert.Empty(failureReportSubtest.BodyGraph.Nodes.OfType<SelfTestCheckNodeViewModel>());
        var failureBuildReport = failureReportSubtest.BodyGraph.Nodes
            .OfType<BuildTestReportNodeViewModel>()
            .Single();
        var failureSendReport = failureReportSubtest.BodyGraph.Nodes
            .OfType<SendTestReportNodeViewModel>()
            .Single();
        Assert.Empty(failureReportSubtest.BodyGraph.Nodes.OfType<OperatorActionNodeViewModel>());
        var failureSerialGuard = failureReportSubtest.BodyGraph.Nodes
            .OfType<CheckVariableRangeNodeViewModel>()
            .Single();
        Assert.Equal("SerialNumber", failureBuildReport.SerialVariableName);
        Assert.Equal("TestReportText", failureBuildReport.ReportVariableName);
        Assert.Equal("TestReportText", failureSendReport.ReportVariableName);
        Assert.Equal("https://iccid.fort-telecom.ru", failureSendReport.ServerBaseUrl);
        Assert.Equal("SerialNumber", failureSerialGuard.VariableName);
        Assert.Equal(3200000, failureSerialGuard.Min);
        Assert.Equal(3299999, failureSerialGuard.Max);
        Assert.Contains(
            failureReportSubtest.BodyGraph.Connections,
            connection => ReferenceEquals(connection.Source.Parent, failureSerialGuard) &&
                          connection.Source.Title == "True" &&
                          ReferenceEquals(connection.Target.Parent, failureBuildReport));
        Assert.Contains(
            failureReportSubtest.BodyGraph.Connections,
            connection => ReferenceEquals(connection.Source, failureBuildReport.TrueOut) &&
                          ReferenceEquals(connection.Target, failureSendReport.In));
        var serialNode = startupSubtest.BodyGraph.Nodes
            .OfType<GetSerialNumberFromServerNodeViewModel>()
            .Single();
        Assert.Equal("https://iccid.fort-telecom.ru", serialNode.ServerBaseUrl);
        Assert.Equal("Dut.cpu_id", serialNode.CpuIdVariableName);
        Assert.False(serialNode.UseFixedSerialNumber);
        Assert.DoesNotContain("\"fixedSerialNumber\"", json);
        Assert.Empty(serialSubtest.BodyGraph.Nodes.OfType<GetSerialNumberFromServerNodeViewModel>());
        Assert.Single(serialSubtest.BodyGraph.Nodes.OfType<SelfTestCheckNodeViewModel>());
        var setMacNode = serialSubtest.BodyGraph.Nodes
            .OfType<SetProMacNodeViewModel>()
            .Single();
        Assert.Equal("set_mac_pro.bat", setMacNode.BatchPath);
        Assert.Equal("PSW+UPS-Box 8x2Pro", setMacNode.BoardVersion);
        Assert.Equal("Dut.NewMac", setMacNode.MacVariableName);
        Assert.Equal(60000, setMacNode.TimeoutMs);
        var printNode = printSubtest.BodyGraph.Nodes
            .OfType<PrintLabelNodeViewModel>()
            .Single();
        Assert.Equal("TSC TE310", printNode.PrinterName);
        Assert.Equal("SerialNumber", printNode.SerialVariableName);
        Assert.Equal("SerialShort", printNode.SerialShortVariableName);
        Assert.Equal("Dut.default_mac", printNode.MacVariableName);
        Assert.False(printNode.UseManualSerialNumber);
        Assert.Equal(string.Empty, printNode.ManualSerialNumber);
        Assert.Equal(4, printNode.Copies);
        Assert.True(printNode.UseQtProZplFormat);
        Assert.True(printNode.FailOnPrinterError);
        Assert.Contains(
            startupSubtest.BodyGraph.Connections,
            connection => connection.Source.Parent is DelayNodeViewModel &&
                          connection.Target.Parent is ClearArpCacheNodeViewModel);
        var startupDelay = startupSubtest.BodyGraph.Nodes
            .OfType<DelayNodeViewModel>()
            .Single(node => node.Milliseconds == 5000);
        var startupSelftest = startupSubtest.BodyGraph.Nodes
            .OfType<SelfTestCheckNodeViewModel>()
            .Single();
        Assert.Equal(5000, startupDelay.Milliseconds);
        Assert.Equal(300000, startupSelftest.TimeoutMs);
        Assert.Equal(5000, startupSelftest.PollIntervalMs);
        Assert.Equal("cpu_id", startupSelftest.ReadField);
        Assert.Contains(startupSubtest.BodyGraph.Connections, connection =>
            ReferenceEquals(connection.Source, startupSelftest.TrueOut) &&
            ReferenceEquals(connection.Target.Parent, serialNode));
        var serialRange = Assert.Single(startupSubtest.BodyGraph.Nodes.OfType<CheckVariableRangeNodeViewModel>());
        Assert.Equal("SerialNumber", serialRange.VariableName);
        Assert.Contains(startupSubtest.BodyGraph.Connections, connection =>
            ReferenceEquals(connection.Source.Parent, serialNode) && ReferenceEquals(connection.Target.Parent, serialRange));

        Assert.All(inOutSubtest.BodyGraph.Nodes.OfType<ModbusWriteNodeViewModel>(), n => Assert.Equal(21, n.SlaveId));
        Assert.Equal(2, inOutSubtest.BodyGraph.Nodes.OfType<WaitVariableUntilNodeViewModel>().Count());
        Assert.Empty(inOutSubtest.BodyGraph.Nodes.OfType<WaitUntilNodeViewModel>());
        Assert.Empty(inOutSubtest.BodyGraph.Nodes.OfType<ReadHttpVariableNodeViewModel>());
        Assert.DoesNotContain(inOutSubtest.BodyGraph.Nodes.OfType<ModbusWriteNodeViewModel>(), n => n.Address == 1507);
        Assert.Contains(
            viewModel.RootGraph.Connections,
            connection => ReferenceEquals(connection.Source.Parent, inOutSubtest) &&
                          ReferenceEquals(connection.Target.Parent, dataTestSubtest));

        var dataTestNode = dataTestSubtest.BodyGraph.Nodes
            .OfType<RunDataTestNodeViewModel>()
            .Single();
        Assert.Equal(5000, dataTestNode.InterPairDelayMs);
        Assert.Equal(100, dataTestNode.TargetBandwidthMbps);
        Assert.Equal(2.0, dataTestNode.AllowedTxDeficitPercent);
        Assert.True(dataTestNode.Bidirectional);
        var portLines = dataTestNode.PortsText.Split(
            new[] { '\r', '\n' },
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Equal(
            new[]
            {
                "port0-1,192.168.0.2,192.168.0.3,100",
                "port2-3,192.168.0.4,192.168.0.5,100",
                "port4-5,192.168.0.6,192.168.0.7,100",
                "port6-7,192.168.0.8,192.168.0.9,100",
                "port8-9,192.168.0.10,192.168.0.11,1000"
            },
            portLines);
        Assert.Contains(
            dataTestSubtest.BodyGraph.Connections,
            connection => connection.Source.Parent is StartNodeViewModel &&
                          ReferenceEquals(connection.Target.Parent, dataTestNode));

        var allSubtestNames = viewModel.RootGraph.Nodes
            .OfType<SubtestNodeViewModel>()
            .Select(node => node.Name)
            .ToArray();
        Assert.DoesNotContain("12. UPS: переход на АКБ", allSubtestNames);
        Assert.DoesNotContain("13. UPS: подтверждение питания от АКБ", allSubtestNames);
        Assert.DoesNotContain("14. UPS: возврат на AC1", allSubtestNames);

        var waits = batterySubtest.BodyGraph.Nodes
            .OfType<WaitVariableUntilNodeViewModel>()
            .ToArray();
        Assert.Equal(3, waits.Length);
        Assert.Equal("напряжение АКБ", waits[1].ReportName);
        Assert.All(new[] { waits[0], waits[2] }, wait => Assert.Empty(wait.ReportName));
        foreach (var wait in waits)
        {
            Assert.Equal("20..27", wait.ExpectedValue);
            Assert.Equal("Dut.akb_voltage", wait.VariableName);
            Assert.Equal(VariableComparisonType.Number, wait.ComparisonType);
            Assert.Equal("SelftestSnapshot", wait.PollAction);
            Assert.Contains("/cgi-bin/luci/admin/statistics/deviceinfo", wait.Endpoint);
            Assert.Equal(HttpResponseValueType.String, wait.ResponseType);
            Assert.Equal(30000, wait.RequestTimeoutMs);
            Assert.Equal(5000, wait.IntervalMs);
            Assert.Equal(160000, wait.TimeoutMs);
            Assert.True(wait.FailOnTimeout);
        }
        Assert.DoesNotContain(
            batterySubtest.BodyGraph.Nodes.OfType<WaitVariableUntilNodeViewModel>(),
            wait => wait.VariableName == "Dut.akb_det");

        var writes = batterySubtest.BodyGraph.Nodes
            .OfType<ModbusWriteNodeViewModel>()
            .ToArray();
        Assert.Equal(
            new[]
            {
                (SlaveId: (byte)17, Address: (ushort)1706, Value: (ushort)1),
                (SlaveId: (byte)23, Address: (ushort)1200, Value: (ushort)0),
                (SlaveId: (byte)23, Address: (ushort)1200, Value: (ushort)1),
                (SlaveId: (byte)17, Address: (ushort)1706, Value: (ushort)0)
            },
            writes.Select(write => (write.SlaveId, write.Address, write.Value)).ToArray());
        Assert.All(writes, write => Assert.True(write.VerifyWrite));
        Assert.Empty(batterySubtest.BodyGraph.Nodes.OfType<DelayNodeViewModel>());

        var executionNodes = batterySubtest.BodyGraph.Nodes
            .Where(node => node is not StartNodeViewModel && node is not EndNodeViewModel)
            .ToArray();
        Assert.Equal(7, executionNodes.Length);
        for (var index = 0; index < executionNodes.Length - 1; index++)
        {
            var source = executionNodes[index];
            var target = executionNodes[index + 1];
            Assert.Contains(
                batterySubtest.BodyGraph.Connections,
                connection => ReferenceEquals(connection.Source.Parent, source) &&
                              ReferenceEquals(connection.Target.Parent, target));
        }

        Assert.Contains(
            viewModel.RootGraph.Connections,
            connection => ReferenceEquals(connection.Source.Parent, dataTestSubtest) &&
                          ReferenceEquals(connection.Target.Parent, batterySubtest));
        Assert.Contains(
            viewModel.RootGraph.Connections,
            connection => ReferenceEquals(connection.Source.Parent, batterySubtest) &&
                          connection.Target.Parent is SubtestNodeViewModel target &&
                          target.Name == "15. Запись и проверка MAC");
    }
}
