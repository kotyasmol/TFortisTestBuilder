using Avalonia;
using Avalonia.Automation;
using TestBuilder.Tests.SerializationTests;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TestBuilder.Domain.Execution;
using TestBuilder.Domain.Modbus;
using TestBuilder.Domain.Monitoring;
using TestBuilder.Services;
using TestBuilder.Services.Modbus;
using TestBuilder.Tests.Support;
using TestBuilder.ViewModels;
using TestBuilder.ViewModels.NodifyVM;
using TestBuilder.ViewModels.StepVM;
using TestBuilder.Views;
using TestBuilder.Views.TestViews;

namespace TestBuilder.Tests.Views;

[Collection("Graph editor UI")]
public class SubtestLibraryTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("tf-subtests-").FullName;
    private static string Bundled => Path.Combine(AppContext.BaseDirectory, "Общие шаблоны");
    public void Dispose() => Directory.Delete(_folder, true);

    [Theory]
    [InlineData("01 - Последовательность по устройствам.json", 0, false)]
    [InlineData("02 - Мин. и макс. по устройствам.json", 100, false)]
    [InlineData("02 - Мин. и макс. по устройствам.json", 100, true)]
    public async Task ExamplesReadBothRegistersOnEachSlaveAndStopOnFailure(string file, int start, bool fail)
    {
        using var node = GraphSerializer.ReadTemplate(File.ReadAllText(Path.Combine(Bundled, file))).Nodes.Single();
        var subtest = Assert.IsType<SubtestNodeViewModel>(node);
        var bus = new RecordingBus(fail);
        using var compiler = new GraphCompiler(bus, NullLogger.Instance);
        var run = compiler.Compile(subtest.BodyGraph);
        var context = new TestContext(new RegisterState()) { CurrentSlaveId = 7, IsConnected = true };
        var status = await new TestExecutor().ExecuteAsync(run.StartNode, context, default);
        Assert.Equal(!fail, status == ExecutionStatus.Completed);
        Assert.Equal((byte)7, context.CurrentSlaveId);
        Assert.Equal(Enumerable.Range(1, fail ? 2 : 3).SelectMany(id => new[] { (id, start), (id, start + 1) }), bus.Reads);
    }

    [Fact]
    public async Task SavedLoopTravelsWithoutProfileAndInsertsIndependentUndoableCopies()
    {
        using var bus = new ModbusService();
        using var vm = new TestViewModel(bus, new SlaveManager(bus)) { Library = new(Bundled, _folder) };
        vm.RefreshSubtests();
        var entry = vm.ReadySubtests.Single(t => t.Name == "Мин. и макс. по устройствам");
        vm.InsertSubtest(entry.DragId, new Point(14, 90));
        var original = Assert.IsType<SubtestNodeViewModel>(Assert.Single(vm.Nodes));
        vm.OpenCompositeNodeBodyCommand.Execute(original);
        Assert.Same(original, vm.CurrentComposite);
        var loop = original.BodyGraph.Nodes.OfType<ForEachSlaveNodeViewModel>().Single();
        loop.Step = 2;
        var before = GraphSerializer.Serialize(vm, "Source");
        var json = GraphSerializer.SerializeSubtest("Только нечётные", loop);
        var path = await vm.Library.AddAsync(json);
        Assert.Equal(before, GraphSerializer.Serialize(vm, "Source"));
        Assert.Equal(3, vm.Nodes.Count);
        Assert.DoesNotContain("hardware", json);
        var release = Directory.CreateDirectory(Path.Combine(_folder, "Общие шаблоны")).FullName;
        File.Copy(path, Path.Combine(release, "custom.json"));
        using var other = new TestViewModel(bus, new SlaveManager(bus)) { Library = new(release, Path.Combine(_folder, "other")) };
        other.RefreshSubtests();
        var transferred = Assert.Single(other.ReadySubtests);
        Assert.Equal("Только нечётные", transferred.Name);
        other.InsertSubtest(transferred.DragId, new Point(40, 90));
        other.InsertSubtest(transferred.DragId, new Point(700, 90));
        var copy = Assert.IsType<ForEachSlaveNodeViewModel>(other.Nodes[0]);
        Assert.Equal(new Point(40, 90), copy.Location);
        Assert.Equal(2, copy.Step);
        Assert.Equal(3, copy.BodyGraph.Connections.Count);
        Assert.All(copy.BodyGraph.Connections, c => Assert.Contains(c.Source.Parent, copy.BodyGraph.Nodes));
        var second = Assert.IsType<ForEachSlaveNodeViewModel>(other.Nodes[1]);
        Assert.NotSame(copy.BodyGraph.Nodes[1], second.BodyGraph.Nodes[1]);
        other.UndoCommand.Execute(null);
        Assert.Same(copy, Assert.Single(other.Nodes));
        other.RedoCommand.Execute(null);
        Assert.Equal(2, other.Nodes.Count);
        File.Delete(Path.Combine(release, "custom.json"));
        GraphSerializer.Deserialize(GraphSerializer.Serialize(other, "Destination"), other);
        Assert.All(other.Nodes, n => Assert.Equal(2, Assert.IsType<ForEachSlaveNodeViewModel>(n).Step));
    }

    [Fact]
    public async Task WorkstationUsesReadableFoldersAndKeepsEarlierTemplatesAvailable()
    {
        var app = Path.Combine(_folder, "Комплект");
        var docs = Path.Combine(_folder, "Документы");
        var data = Path.Combine(_folder, "Local");
        var library = SubtestLibrary.ForWorkstation(app, docs, data);
        var shared = Directory.CreateDirectory(Path.Combine(app, "Общие шаблоны")).FullName;
        var oldShared = Directory.CreateDirectory(Path.Combine(app, "reference", "subtests")).FullName;
        var oldLocal = Directory.CreateDirectory(Path.Combine(data, "TFortisTestBuilder", "subtests")).FullName;
        using var node = new SubtestNodeViewModel();
        var sample = GraphSerializer.SerializeSubtest("Пример", node);
        File.WriteAllText(Path.Combine(shared, "Пример.json"), sample);
        File.WriteAllText(Path.Combine(oldShared, "example.json"), sample);
        var previousShared = Directory.CreateDirectory(Path.Combine(app, "Общие подтесты")).FullName;
        var previousLocal = Directory.CreateDirectory(Path.Combine(docs, "TFortisTestBuilder", "Мои подтесты")).FullName;
        File.WriteAllText(Path.Combine(previousShared, "A.json"), GraphSerializer.SerializeSubtest("Общий", node));
        File.WriteAllText(Path.Combine(previousLocal, "B.json"), GraphSerializer.SerializeSubtest("Личный", node));
        var oldFile = Path.Combine(oldLocal, "old.json");
        File.WriteAllText(oldFile, GraphSerializer.SerializeSubtest("Старый", node));
        var saved = await library.AddAsync(GraphSerializer.SerializeSubtest("Новый", node));
        Assert.Equal(Path.Combine(docs, "TFortisTestBuilder", "Мои шаблоны", "Новый.json"), saved);
        var folders = library.Load(out var error);
        Assert.Empty(error);
        Assert.Equal(new[] { "Общие шаблоны", "Мои шаблоны", "Общие из прежней версии",
            "Мои из прежней версии", "Мои из локальной папки" }, folders.Select(f => f.Name));
        Assert.Equal(new[] { "Пример", "Новый", "Общий", "Личный", "Старый" }, folders.Select(f => Assert.Single(f.Templates).Name));
        Assert.True(File.Exists(oldFile));
        Assert.Equal(shared, folders[0].DirectoryPath);
    }

    [Fact]
    public async Task InvalidFilesAreIsolatedAndCollisionsDoNotOverwrite()
    {
        var library = new SubtestLibrary(Path.Combine(_folder, "absent"), _folder);
        using var node = new SubtestNodeViewModel();
        var first = await library.AddAsync(GraphSerializer.SerializeSubtest("A/B", node));
        var second = await library.AddAsync(GraphSerializer.SerializeSubtest("A:B", node));
        Assert.NotEqual(first, second);
        await Assert.ThrowsAsync<InvalidOperationException>(() => library.AddAsync("""{"name":"Профиль","nodes":[]}"""));
        await File.WriteAllTextAsync(Path.Combine(_folder, "bad.json"), "{");
        var loaded = library.Load(out var warning);
        Assert.Contains("bad.json", warning);
        Assert.Equal(new[] { "A/B", "A:B" }, loaded.SelectMany(f => f.Templates).Select(e => e.Name).OrderBy(n => n, StringComparer.Ordinal));
        using var bus = new ModbusService();
        using var vm = new TestViewModel(bus, new SlaveManager(bus), false) { Library = library };
        vm.RefreshSubtests();
        vm.InsertSubtest(vm.ReadySubtests.First().DragId, default);
        Assert.Empty(vm.Nodes);
    }

    [Fact]
    public void ActionGraphBecomesASubtestAndConsoleLinksAreCheckedAtInsertion()
    {
        using var bus = new ModbusService();
        using var action = new TestViewModel(bus, new SlaveManager(bus)) { IsActionGraphEditor = true };
        Assert.True(action.ShowSaveNestedGraph);
        action.Nodes.Add(new StartNodeViewModel());
        action.Nodes.Add(new SerialConsoleNodeViewModel { DeviceId = "uart-3" });
        action.Nodes.Add(new EndNodeViewModel());
        action.Connect(action.Nodes[0].Output[0], action.Nodes[1].Input[0]);
        action.Connect(action.Nodes[1].Output[0], action.Nodes[2].Input[0]);
        var json = GraphSerializer.SerializeSubtest("Консоль", action.RootGraph, "");
        File.WriteAllText(Path.Combine(_folder, "uart.json"), json);
        using var target = new TestViewModel(bus, new SlaveManager(bus)) { Library = new(_folder, Path.Combine(_folder, "other")) };
        target.RefreshSubtests();
        var template = Assert.Single(target.ReadySubtests);
        using var copy = Assert.IsType<SubtestNodeViewModel>(GraphSerializer.ReadTemplate(template.Json).Nodes.Single());
        Assert.Equal(2, copy.BodyGraph.Connections.Count);
        target.InsertSubtest(template.DragId, default);
        Assert.Empty(target.Nodes);
        Assert.Contains("uart-3", target.SubtestMessage);
    }

    [Fact]
    public async Task PaletteCreatesDetachedSubtestAndContextMenuSavesIt()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(GraphEditorViewTests));
        await session.Dispatch<bool>(async () =>
        {
            using var bus = new ModbusService();
            var personal = Path.Combine(_folder, "Мои шаблоны");
            using var vm = new TestViewModel(bus, new SlaveManager(bus)) { Library = new(Bundled, personal) };
            using var editor = new GraphEditorView { DataContext = vm };
            var window = new Window { Content = editor, Width = 1260, Height = 760 };
            void Layout() { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); }
            try
            {
                window.Show(); Layout();
                var palette = editor.GetVisualDescendants().OfType<NodePaletteView>().Single();
                Assert.False(Directory.Exists(personal));
                Assert.True(vm.IsSubtestLibraryOpen);
                foreach (var name in new[] { "Последовательность по устройствам", "Мин. и макс. по устройствам" })
                    Assert.Contains(palette.GetVisualDescendants().OfType<TextBlock>(), b => b.Text == name && b.IsEffectivelyVisible);
                vm.ToggleSubtestsCommand.Execute(null); Layout();
                Assert.False(vm.IsSubtestLibraryOpen);
                vm.ToggleSubtestsCommand.Execute(null); Layout();
                Assert.Equal(2, vm.ReadySubtests.Count());
                foreach (var label in new[] { "Шаблоны графов", "Общие шаблоны", "Мои шаблоны", "+ Новый шаблон" })
                    Assert.Contains(palette.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == label);
                var opened = new List<string>();
                palette.OpenDirectoryAsync = dir => { opened.Add(dir.FullName); return Task.FromResult(true); };
                foreach (var folder in palette.GetVisualDescendants().OfType<Button>().Where(b => b.DataContext is SubtestFolder))
                    folder.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(new[] { Bundled, personal }, opened);
                var button = editor.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "NewSubtest");
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Layout();
                var page = Assert.IsType<SubtestEditorView>(Assert.Single(window.OpenPages()));
                var draft = Assert.IsType<TestViewModel>(page.GetVisualDescendants().OfType<GraphEditorView>().Single().DataContext);
                Assert.False(draft.CanStartRun);
                page.FindControl<TextBox>("NameInput")!.Text = "Выдержка";
                var save = page.FindControl<Button>("SaveButton")!;
                save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Contains("Соедините", page.FindControl<TextBlock>("ErrorText")!.Text);
                var delay = new DelayNodeViewModel { Milliseconds = 333 };
                draft.Nodes.Add(delay);
                draft.Connections.Add(new ConnectionViewModel(draft.Nodes[0].Output.Single(), delay.In));
                draft.Connections.Add(new ConnectionViewModel(delay.Out, draft.Nodes[1].Input.Single()));
                save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                for (var i = 0; i < 100 && !vm.ReadySubtests.Any(t => t.Name == "Выдержка"); i++) await Task.Delay(20);
                Layout();
                Assert.Empty(window.OpenPages());
                Assert.Empty(vm.Nodes);
                var saved = vm.ReadySubtests.Single(t => t.Name == "Выдержка");
                vm.InsertSubtest(saved.DragId, default); Layout();
                var copy = Assert.IsType<SubtestNodeViewModel>(Assert.Single(vm.Nodes));
                Assert.Equal(333, copy.BodyGraph.Nodes.OfType<DelayNodeViewModel>().Single().Milliseconds);
                var nested = editor.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "SaveNestedGraph");
                Assert.False(nested.IsVisible);
                vm.OpenCompositeNodeBodyCommand.Execute(copy); Layout();
                Assert.True(nested.IsVisible);
                nested.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Layout();
                var cancel = Assert.IsType<SubtestEditorView>(Assert.Single(window.OpenPages()));
                cancel.FindControl<Button>("CancelButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Task.Yield(); Layout();
                Assert.Single(Directory.GetFiles(personal, "*.json"));
                vm.GoBackGraphCommand.Execute(null); Layout();
                editor.OpenGraphMenu(copy); Layout();
                var item = editor.NodeRunMenu!.Items.OfType<MenuItem>().Single(i => Equals(i.Header, "Сохранить как шаблон…"));
                item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); Layout();
                var rename = Assert.IsType<SubtestEditorView>(Assert.Single(window.OpenPages()));
                rename.FindControl<TextBox>("NameInput")!.Text = "Копия";
                rename.FindControl<Button>("SaveButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                for (var i = 0; i < 100 && !vm.ReadySubtests.Any(t => t.Name == "Копия"); i++) await Task.Delay(20);
                Assert.Contains(vm.ReadySubtests, t => t.Name == "Копия");
                Assert.Equal("Выдержка", copy.Name);
            }
            finally { window.Close(); }
            return true;
        }, default);
    }

    [Fact]
    public async Task SelectedFragmentKeepsLayoutAndInternalEdgesWithoutTouchingSourceOrClipboard()
    {
        using var bus = new ModbusService();
        using var vm = new TestViewModel(bus, new SlaveManager(bus)) { Library = new(Path.Combine(_folder, "app"), _folder) };
        var start = new StartNodeViewModel();
        var delay = new DelayNodeViewModel { Location = new(-55, 340), Milliseconds = 300 };
        var loop = new ForEachSlaveNodeViewModel { Location = new(345, 140), Step = 3 };
        loop.BodyGraph.Connections.Add(new(loop.BodyGraph.Nodes[0].Output.Single(), loop.BodyGraph.Nodes[1].Input.Single()));
        var end = new EndNodeViewModel();
        foreach (var n in new NodeViewModel[] { start, delay, loop, end }) vm.Nodes.Add(n);
        vm.Connect(start.Output[0], delay.In);
        vm.Connect(delay.Out, loop.In);
        vm.Connect(loop.SuccessOut, end.Input[0]);
        vm.SelectedNodes.Add(delay);
        Assert.True(vm.CopyNodes());
        vm.SelectedNodes.Add(loop);
        var before = GraphSerializer.Serialize(vm, "Тест");
        var selected = vm.TemplateSelection(loop);
        Assert.Equal(2, selected.Length);
        var json = GraphSerializer.SerializeSelection("Фрагмент", vm.CurrentGraph, selected);
        await vm.Library.AddAsync(json);
        Assert.Equal(before, GraphSerializer.Serialize(vm, "Тест"));
        Assert.Equal(1, vm.CopiedNodeCount);
        vm.RefreshSubtests();
        var entry = Assert.Single(vm.ReadySubtests);
        vm.InsertSubtest(entry.DragId, new(100, 500));
        Assert.Equal(6, vm.Nodes.Count);
        Assert.Equal(4, vm.Connections.Count);
        var added = Assert.IsType<DelayNodeViewModel>(vm.Nodes[4]);
        var addedLoop = Assert.IsType<ForEachSlaveNodeViewModel>(vm.Nodes[5]);
        Assert.Equal(new Point(100, 700), added.Location);
        Assert.Equal(new Point(500, 500), addedLoop.Location);
        Assert.Equal(300, added.Milliseconds);
        Assert.Equal(3, addedLoop.Step);
        Assert.NotSame(loop.BodyGraph.Nodes[0], addedLoop.BodyGraph.Nodes[0]);
        Assert.Single(addedLoop.BodyGraph.Connections);
        Assert.Same(added.Out, vm.Connections.Last().Source);
        Assert.Same(addedLoop.In, vm.Connections.Last().Target);
        Assert.False(added.In.IsConnected);
        Assert.False(addedLoop.SuccessOut.IsConnected);
        vm.UndoCommand.Execute(null);
        Assert.Equal(before, GraphSerializer.Serialize(vm, "Тест"));
        vm.RedoCommand.Execute(null);
        vm.InsertSubtest(entry.DragId, new(0, 900));
        GraphSerializer.Deserialize(GraphSerializer.Serialize(vm, "Тест"), vm);
        Assert.Equal(8, vm.Nodes.Count);
        Assert.Equal(5, vm.Connections.Count);
        Assert.Same(vm.Nodes[6], vm.Connections.Last().Source.Parent);
        Assert.Same(vm.Nodes[7], vm.Connections.Last().Target.Parent);
    }

    [Fact]
    public void RecoveryEdgesKeepTheirTargetOrRequireIncludingIt()
    {
        using var bus = new ModbusService();
        using var vm = new TestViewModel(bus, new SlaveManager(bus));
        var (first, second, link) = BranchRecoveryGraphTests.Fill(vm.RootGraph);
        var error = Assert.Throws<InvalidOperationException>(() => GraphSerializer.SerializeSelection(
            "Ошибка", vm.RootGraph, new[] { second, link.Target.Parent! }));
        Assert.Contains(first.DisplayTitle, error.Message);
        var selection = vm.Nodes.Skip(1).Take(4).ToArray();
        var copy = GraphSerializer.ReadTemplate(GraphSerializer.SerializeSelection("Повтор", vm.RootGraph, selection));
        try
        {
            var recovered = Assert.Single(copy.Connections.Where(e => e.RecoversFailureOf != null));
            Assert.Same(copy.Nodes[0], recovered.RecoversFailureOf);
            Assert.NotSame(first, recovered.RecoversFailureOf);
        }
        finally { copy.DisposeNodes(); }
    }

    [Fact]
    public async Task RenamesSharedAndPersonalEntriesWithoutChangingGraphDataOrOverwritingFiles()
    {
        var shared = Directory.CreateDirectory(Path.Combine(_folder, "app")).FullName;
        var library = new SubtestLibrary(shared, _folder);
        var original = File.ReadAllText(Directory.GetFiles(Bundled, "*.json").First());
        var source = Path.Combine(shared, "sample.json");
        File.WriteAllText(source, original);
        var sample = Assert.Single(library.Load(out _).SelectMany(f => f.Templates));
        await library.RenameAsync(sample, "Моё название");
        var renamed = Assert.Single(new SubtestLibrary(shared, _folder).Load(out _).SelectMany(f => f.Templates));
        Assert.Equal("Моё название", renamed.Name);
        Assert.Equal(original, File.ReadAllText(source));
        var elsewhere = new SubtestLibrary(Path.Combine(_folder, "empty"), Path.Combine(_folder, "other"));
        var personal = await elsewhere.AddAsync(renamed.Json);
        var entry = Assert.Single(elsewhere.Load(out _).SelectMany(f => f.Templates));
        Assert.Equal(renamed.Name, entry.Name);
        var occupied = Path.Combine(_folder, "other", "Занято.json");
        File.WriteAllText(occupied, "keep");
        await Assert.ThrowsAsync<IOException>(() => elsewhere.RenameAsync(entry, "Занято"));
        Assert.Equal("keep", File.ReadAllText(occupied));
        await elsewhere.RenameAsync(entry, "Новое");
        Assert.False(File.Exists(personal));
        var json = File.ReadAllText(Path.Combine(_folder, "other", "Новое.json"));
        Assert.Equal("Новое", new SubtestTemplate(json).Name);
        Assert.Equal(GraphSerializer.RenameTemplate(original, "Новое"), json);
    }

    [Fact]
    public async Task MenuSavesOneOrManyNodesAndPaletteRenamesTheTemplate()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(GraphEditorViewTests));
        await session.Dispatch<bool>(async () =>
        {
            using var bus = new ModbusService();
            using var vm = new TestViewModel(bus, new SlaveManager(bus)) { Library = new(Path.Combine(_folder, "empty"), _folder) };
            var first = new DelayNodeViewModel { Milliseconds = 777 };
            var second = new DelayNodeViewModel { Location = new(600, 20) };
            vm.Nodes.Add(first); vm.Nodes.Add(second); vm.Connect(first.Out, second.In);
            using var editor = new GraphEditorView { DataContext = vm };
            var window = new Window { Content = editor, Width = 1360, Height = 770 };
            void Layout() { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); }
            async Task Save(string name)
            {
                Layout();
                var page = Assert.IsType<SubtestEditorView>(Assert.Single(window.OpenPages()));
                page.FindControl<TextBox>("NameInput")!.Text = name;
                page.FindControl<Button>("SaveButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                for (var i = 0; i < 100 && !vm.ReadySubtests.Any(t => t.Name == name); i++) await Task.Delay(20);
                Layout();
                Assert.Empty(window.OpenPages());
            }
            try
            {
                window.Show(); Layout();
                foreach (var node in new[] { first, second })
                {
                    vm.SelectedNodes.Add(node);
                    editor.OpenGraphMenu(node); Layout();
                    var menu = editor.NodeRunMenu!;
                    var item = menu.Items.OfType<MenuItem>().Single(i => Equals(i.Header, "Создать шаблон из выделения…"));
                    item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); menu.Close();
                    await Save(node == first ? "Одна" : "Связка");
                }
                var single = vm.ReadySubtests.Single(t => t.Name == "Одна");
                var pencil = editor.GetVisualDescendants().OfType<Button>().Single(b =>
                    ReferenceEquals(b.DataContext, single) && AutomationProperties.GetName(b) == "Переименовать шаблон");
                pencil.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Save("Задержка 777");
                Assert.DoesNotContain(vm.ReadySubtests, t => t.Name == "Одна");
                Assert.Equal(2, vm.Nodes.Count);
                vm.InsertSubtest(vm.ReadySubtests.Single(t => t.Name == "Задержка 777").DragId, new(0, 800));
                Assert.Equal(777, Assert.IsType<DelayNodeViewModel>(vm.Nodes[2]).Milliseconds);
                vm.InsertSubtest(vm.ReadySubtests.Single(t => t.Name == "Связка").DragId, new(0, 1300));
                Assert.Equal(5, vm.Nodes.Count);
                Assert.Equal(2, vm.Connections.Count);
            }
            finally { window.Close(); }
            return true;
        }, default);
    }

    private sealed class RecordingBus(bool fail) : IModbusService
    {
        internal List<(int Slave, int Address)> Reads { get; } = new();
        public Task<ushort[]> ReadRegistersAsync(byte slaveId, ushort address, ushort count, CancellationToken cancellationToken = default)
        {
            Reads.Add((slaveId, address));
            ushort value = address switch { 100 => 10, 101 when fail && slaveId == 2 => 111, 101 => 110, _ => 1 };
            return Task.FromResult(new[] { value });
        }
        public Task<bool> WriteRegisterAsync(byte slaveId, ushort address, ushort value, bool verify = true,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> CheckPortAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public void SubscribeRegister(byte slaveId, ushort address, Action<ushort[]> callback) => throw new NotSupportedException();
    }
}
