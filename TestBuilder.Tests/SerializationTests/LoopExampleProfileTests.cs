using TestBuilder.Domain.Modbus;
using TestBuilder.Services;
using TestBuilder.Services.Modbus;
using TestBuilder.Tests.Support;
using TestBuilder.ViewModels;
using TestBuilder.ViewModels.StepVM;

namespace TestBuilder.Tests.SerializationTests;

[Collection("Graph editor UI")]
public class LoopExampleProfileTests
{
    [Theory]
    [InlineData(1, "Одно устройство")]
    [InlineData(2, "Несколько устройств")]
    [InlineData(3, "Повтор до успеха")]
    public void OldAndUpdatedProfilesOpenWithExpectedMigrationAndLoopSettings(int number, string title)
    {
        using var bus = new ModbusService();
        using var vm = new TestViewModel(bus, new SlaveManager(bus)) { IsOperatorView = false };
        using var compiler = new GraphCompiler(bus, NullLogger.Instance);
        foreach (var old in new[] { true, false })
        {
            var directory = old ? "Старые" : "Обновлённые";
            var version = old ? "старый" : "обновлённый";
            var path = TestProfilePaths.Find(Path.Combine("Проверка цикла и миграции", directory,
                $"{number:D2} · {title} · {version}.json"));
            GraphSerializer.Deserialize(File.ReadAllText(path), vm);
            var loop = Assert.Single(vm.RootGraph.Nodes.OfType<ForEachSlaveNodeViewModel>());
            Assert.Equal(2, vm.RootGraph.Connections.Count);
            Assert.Equal(2, loop.BodyGraph.Connections.Count);
            Assert.Equal(number != 2, loop.IsSingleDevice);
            Assert.Equal(number == 3, loop.RepeatOnSameSlave);
            Assert.Equal(number == 3 || (!old && number == 2) ? 3 : 1, loop.RepeatCount);
            Assert.Equal(number == 3, loop.UntilSuccess);
            if (number == 3)
                Assert.Equal(old ? (int?)null : 1, loop.RetryTimeoutSeconds);
            else
                Assert.Equal(number == 1 ? new byte[] { 3 } : new byte[] { 3, 7 },
                    loop.DeviceRows.Where(d => d.Selected).Select(d => d.Id));

            Assert.Equal(old && number != 2, loop.HasMigrationInBody);
            if (loop.HasMigrationInBody)
            {
                Assert.Throws<InvalidOperationException>(() => compiler.Compile(vm.RootGraph));
                vm.OpenCompositeNodeBodyCommand.Execute(loop);
                var legacy = Assert.Single(loop.BodyGraph.Nodes.OfType<LegacyNodeViewModel>());
                Assert.True(legacy.CanMigrate);
                vm.MigrateLegacyNodeCommand.Execute(legacy);
                Assert.Equal(2, loop.BodyGraph.Connections.Count);
            }
            if (number == 3)
            {
                var read = Assert.Single(loop.BodyGraph.Nodes.OfType<ReadHttpVariableNodeViewModel>());
                Assert.Equal("http://127.0.0.1:18765", read.BaseUrl);
                Assert.Equal("Demo.Status", read.OutputVariableName);
                Assert.Equal(500, read.TimeoutMs);
                Assert.Equal(old, read.HasMissingMigrationSettings);
                if (old)
                {
                    Assert.Empty(read.Endpoint);
                    Assert.Throws<InvalidOperationException>(() => compiler.Compile(vm.RootGraph));
                    read.Endpoint = "/status.txt";
                }
                Assert.Equal("/status.txt", read.Endpoint);
            }
            else
            {
                var check = Assert.Single(loop.BodyGraph.Nodes.OfType<CheckRegisterRangeNodeViewModel>());
                Assert.True(check.UseCurrentSlaveId);
                Assert.Equal(100, check.Address);
                Assert.Equal(10, check.Min);
                Assert.Equal(number == 1 ? 10 : 20, check.Max);
                if (!old) Assert.Equal(new[] { "Min", "Max" }, check.LoopFields);
            }
            Assert.NotNull(compiler.Compile(vm.RootGraph).StartNode);
        }
    }
}
