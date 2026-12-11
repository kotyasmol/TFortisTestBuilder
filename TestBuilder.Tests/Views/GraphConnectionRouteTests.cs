using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nodify;
using TestBuilder.Services;
using TestBuilder.Services.Modbus;
using TestBuilder.Domain.Modbus;
using TestBuilder.ViewModels;
using TestBuilder.ViewModels.StepVM;
using TestBuilder.Views.TestViews;

namespace TestBuilder.Tests.Views;

[Collection("Graph editor UI")]
public class GraphConnectionRouteTests
{
    [Fact]
    public void BackwardConnectionLeavesTheOutputOnTheRightAndApproachesTheInputFromTheLeft()
    {
        Rect[] boxes = [new(410, 30, 205, 175), new(80, 270, 205, 175),
            new(80, 30, 205, 175), new(410, 270, 205, 175)];
        var outlet = new Point(607, 60);
        var inlet = new Point(88, 300);
        var route = Assert.IsType<Point[]>(new GraphConnectionRouter(boxes).Route(outlet, inlet, 0, 1));
        Assert.Equal(outlet, route[0]);
        Assert.Equal(inlet, route[^1]);
        Assert.True(route[1].X > boxes[0].Right);
        Assert.True(route[^2].X < boxes[1].Left);
        AssertClear(route, boxes);
    }

    [Fact]
    public void LaterWireCanUseAnotherLaneAroundTheSameBlock()
    {
        Rect[] boxes = [new(10, 10, 100, 165), new(510, 10, 100, 165), new(205, 10, 195, 100)];
        var router = new GraphConnectionRouter(boxes);
        var first = Assert.IsType<Point[]>(router.Route(new(105, 55), new(515, 55), 0, 1));
        var second = Assert.IsType<Point[]>(router.Route(new(105, 70), new(515, 70), 0, 1));
        AssertClear(first, boxes);
        AssertClear(second, boxes);
        var firstLane = MainLane(first);
        Assert.NotEqual(firstLane, MainLane(second));
        static double MainLane(Point[] route) => route.Zip(route.Skip(1))
            .Single(pair => pair.First.Y == pair.Second.Y && Math.Abs(pair.First.X - pair.Second.X) >= 195).First.Y;
    }

    [Fact]
    public void CloseAlignedNodesKeepAStraightConnection()
    {
        Rect[] boxes = [new(10, 0, 100, 100), new(156, 0, 100, 100)];
        var outlet = new Point(105, 40);
        var inlet = new Point(161, 40);
        Assert.Equal(new[] { outlet, inlet }, new GraphConnectionRouter(boxes).Route(outlet, inlet, 0, 1));
    }

    [Theory]
    [InlineData(28)]
    [InlineData(8)]
    public void TallBarrierAndNarrowExitKeepTheWireOutsideCards(int gap)
    {
        Rect[] boxes = [new(0, 0, 100, 100), new(700, 200, 150, 100),
            new(100 + gap, -600, 200, 1500), new(450, -750, 100, 400)];
        var route = Assert.IsType<Point[]>(new GraphConnectionRouter(boxes).Route(new(95, 50), new(705, 250), 0, 1));
        AssertClear(route, boxes);
        Assert.True(route.Min(p => p.Y) <= -600 || route.Max(p => p.Y) >= 900);
    }

    [Fact]
    public async Task ArrowTipsAndSharedApproachesAreCleanInTheExistingProductionLayout()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(GraphEditorViewTests));
        await session.Dispatch(() =>
        {
            var json = File.ReadAllText(TestProfilePaths.Find("PSW+UPS-Box 8x2Pro · Параллельная проверка с SFP · 11.11.26.json"));
            using var bus = new ModbusService();
            using var vm = new TestViewModel(bus, new SlaveManager(bus)) { IsOperatorView = false };
            var title = GraphSerializer.Deserialize(json, vm);
            var before = GraphSerializer.Serialize(vm, title);
            using var view = new GraphEditorView { DataContext = vm };
            var window = new Window { Width = 1440, Height = 900, Content = view };
            try
            {
                window.Show();
                Layout(window);
                var editor = view.FindControl<NodifyEditor>("Editor")!;
                editor.ViewportZoom = 0.60;
                editor.ViewportLocation = new Point(1410, -290);
                Layout(window);
                var nodes = editor.GetVisualDescendants().OfType<ItemContainer>().ToArray();
                var wires = editor.GetVisualDescendants().OfType<RoutedGraphConnection>().ToArray();
                Assert.Equal(vm.Connections.Count, wires.Length);
                foreach (var wire in wires)
                {
                    var connection = Assert.IsType<TestBuilder.ViewModels.NodifyVM.ConnectionViewModel>(wire.DataContext);
                    var source = nodes.Single(n => n.DataContext == connection.Source.Parent);
                    var target = nodes.Single(n => n.DataContext == connection.Target.Parent);
                    var boxes = new[] { source, target }.Concat(nodes.Where(n => n != source && n != target))
                        .Select(n => new Rect(n.Location, n.Bounds.Size)).ToArray();
                    AssertClear(Assert.IsType<Point[]>(wire.Route), boxes);
                }

                var nearbyWires = wires.Where(wire => wire.Target.X is > 1970 and < 3000).ToArray();
                Assert.NotEmpty(nearbyWires);
                foreach (var wire in nearbyWires)
                {
                    var connection = Assert.IsType<TestBuilder.ViewModels.NodifyVM.ConnectionViewModel>(wire.DataContext);
                    var node = nodes.Single(item => ReferenceEquals(item.DataContext, connection.Target.Parent));
                    Assert.Equal(new Point(node.Location.X - 8, wire.Target.Y), wire.ArrowTip);
                }

                var serialWires = wires.Where(wire => wire.Target.X is > 3488 and < 3520).ToArray();
                Assert.Equal(2, serialWires.Length);
                var shared = Assert.Single(serialWires, wire => wire.SharedApproachJoin != null);
                var common = Assert.Single(serialWires, wire => wire.SharedApproachJoin == null);
                var tip = common.ArrowTip!.Value;
                var arrowBase = common.GetArrowBase(tip);
                Assert.InRange(arrowBase.X - shared.SharedApproachJoin!.Value.X, 8, double.MaxValue);
                var insideHead = arrowBase + new Vector(4, 3);
                Assert.Equal(common.Stroke, common.Fill);
                var createGeometry = typeof(BaseConnection).GetMethod("CreateDefiningGeometry",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
                var commonGeometry = Assert.IsAssignableFrom<Geometry>(createGeometry.Invoke(common, null));
                var sharedGeometry = Assert.IsAssignableFrom<Geometry>(createGeometry.Invoke(shared, null));
                Assert.True(commonGeometry.FillContains(insideHead));
                Assert.False(sharedGeometry.FillContains(insideHead));

                var macWire = Assert.Single(wires, wire => wire.Target.X is > 5648 and < 5680);
                var macTip = macWire.ArrowTip!.Value;
                var macBase = macWire.GetArrowBase(macTip);
                var macRoute = Assert.IsType<Point[]>(macWire.Route);
                Assert.Equal(4, macRoute.Length);
                var straight = macWire.GetStraightApproachStart(macRoute, 5648);
                Assert.NotNull(straight);
                Assert.InRange(macBase.X - straight.Value.X, 12, double.MaxValue);

                editor.ViewportZoom = 1;
                editor.ViewportLocation = new Point(2780, -40);
                Layout(window);
                foreach (var wire in serialWires)
                {
                    var branchY = wire.Target.Y + 60 * Math.Sign(wire.Source.Y - wire.Target.Y);
                    var route = Assert.IsType<Point[]>(wire.Route);
                    var (a, _) = route.Zip(route.Skip(1)).Last(segment => segment.First.X == segment.Second.X &&
                        Math.Min(segment.First.Y, segment.Second.Y) < branchY && branchY < Math.Max(segment.First.Y, segment.Second.Y));
                    var click = wire.TranslatePoint(new Point(a.X, branchY), window)!.Value;
                    window.MouseDown(click, MouseButton.Left);
                    window.MouseUp(click, MouseButton.Left);
                    Assert.Same(wire.DataContext, vm.SelectedConnection);
                }
                Assert.Equal(before, GraphSerializer.Serialize(vm, title));
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OpeningOldGraphRoutesAroundMeasuredCardsBeforeAnyEdit(bool nested)
    {
        const string graph = """
            {"name":"Сохранённый граф","nodes":[
                {"id":"start","type":"Start","x":40,"y":160},
                {"id":"end","type":"End","x":1250,"y":160},
                {"id":"label","type":"Label","x":480,"y":-440,"labelWidth":220,"labelHeight":1050}
            ],"connections":[{"sourceNodeId":"start","sourceConnector":"Выход","targetNodeId":"end","targetConnector":"Вход"}]}
            """;
        var json = nested ? """{"name":"Подтест","nodes":[{"id":"sub","type":"Subtest","bodyGraph":""" + graph + "}]}" : graph;
        using var session = HeadlessUnitTestSession.StartNew(typeof(GraphEditorViewTests));
        await session.Dispatch(() =>
        {
            var path = Path.Combine(Path.GetTempPath(), $"tf-route-{Guid.NewGuid():N}.json");
            File.WriteAllText(path, json);
            using var bus = new ModbusService();
            using var vm = new TestViewModel(bus, new SlaveManager(bus)) { IsOperatorView = false };
            using var view = new GraphEditorView { DataContext = vm };
            var window = new Window { Width = 1280, Height = 720, Content = view };
            try
            {
                window.Show(); Layout(window);
                vm.SelectedProfile = GraphSerializer.ReadProfile(path);
                if (nested) vm.OpenCompositeNodeBodyCommand.Execute(Assert.Single(vm.Nodes.OfType<SubtestNodeViewModel>()));
                Layout(window);
                var editor = view.FindControl<NodifyEditor>("Editor")!;
                var wire = Assert.Single(editor.GetVisualDescendants().OfType<RoutedGraphConnection>());
                var blocker = Assert.Single(vm.Nodes.OfType<LabelNodeViewModel>());
                var connection = Assert.Single(vm.Connections);
                var original = CheckRoute();
                editor.ViewportZoom = 0.43;
                Layout(window);
                Assert.Equal(original, CheckRoute());
                Assert.False(vm.CanUndo);
                Assert.Equal(json, File.ReadAllText(path));

                blocker.LabelHeight = 100;
                Layout(window);
                Assert.True(CheckRoute().Length < original.Length);
                Assert.Same(connection, Assert.Single(vm.Connections));

                Point[] CheckRoute()
                {
                    var items = editor.GetVisualDescendants().OfType<ItemContainer>().ToArray();
                    var boxes = new[] { connection.Source.Parent, connection.Target.Parent, blocker }
                        .Select(node => items.Single(item => item.DataContext == node))
                        .Select(item => new Rect(item.Location, item.Bounds.Size)).ToArray();
                    var points = Assert.IsType<Point[]>(wire.Route);
                    AssertClear(points, boxes);
                    return points;
                }
            }
            finally { window.Close(); File.Delete(path); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task OldProfileKeepsItsJsonAndWireReroutesWhenAnUnrelatedBlockMoves()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(GraphEditorViewTests));
        await session.Dispatch(() =>
        {
            using var bus = new ModbusService();
            using var vm = new TestViewModel(bus, new SlaveManager(bus)) { IsOperatorView = false };
            var title = GraphSerializer.Deserialize("""
                {"name":"Old graph","nodes":[
                    {"id":"0","type":"Start","x":80,"y":120},
                    {"id":"1","type":"End","x":1200,"y":120},
                    {"id":"2","type":"Delay","x":415,"y":380,"milliseconds":1000}
                ],"connections":[{"sourceNodeId":"0","sourceConnector":"Выход","targetNodeId":"1","targetConnector":"Вход"}]}
                """, vm);
            var before = GraphSerializer.Serialize(vm, title);
            var connection = Assert.Single(vm.Connections);
            using var view = new GraphEditorView { DataContext = vm };
            var window = new Window { Width = 1200, Height = 800, Content = view };
            try
            {
                window.Show(); Layout(window);
                var editor = view.FindControl<NodifyEditor>("Editor")!;
                var wire = Assert.Single(editor.GetVisualDescendants().OfType<RoutedGraphConnection>());
                var originalRoute = Assert.IsType<Point[]>(wire.Route);
                Assert.Equal(before, GraphSerializer.Serialize(vm, title));
                Assert.False(vm.CanUndo);

                var blocker = vm.Nodes.OfType<DelayNodeViewModel>().Single();
                blocker.Location = new Point(415, 110);
                Layout(window);
                var detour = Assert.IsType<Point[]>(wire.Route);
                Assert.True(detour.Length > originalRoute.Length);
                Assert.Equal(new Point(1192, wire.Target.Y), wire.ArrowTip);
                Assert.Same(connection, Assert.Single(vm.Connections));
                var nodes = editor.GetVisualDescendants().OfType<ItemContainer>().ToArray();
                var boxes = new[] { vm.Nodes[0], vm.Nodes[1], blocker }
                    .Select(node => nodes.Single(item => ReferenceEquals(item.DataContext, node)))
                    .Select(item => new Rect(item.Location, item.Bounds.Size)).ToArray();
                AssertClear(detour, boxes);
                var (a, b) = detour.Zip(detour.Skip(1)).MaxBy(pair =>
                    Math.Abs(pair.First.X - pair.Second.X) + Math.Abs(pair.First.Y - pair.Second.Y));
                var midpoint = new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2);
                var click = wire.TranslatePoint(midpoint, window)!.Value;
                window.MouseDown(click, MouseButton.Left);
                window.MouseUp(click, MouseButton.Left);
                Layout(window);
                Assert.Same(connection, vm.SelectedConnection);

                vm.UndoCommand.Execute(null);
                Layout(window);
                Assert.Equal(originalRoute, wire.Route);
                Assert.Equal(before, GraphSerializer.Serialize(vm, title));

                var blockerItem = nodes.Single(item => ReferenceEquals(item.DataContext, blocker));
                var dragStart = blockerItem.TranslatePoint(new Point(28, 11), window)!.Value;
                var dragEnd = blockerItem.TranslatePoint(new Point(28, -249), window)!.Value;
                window.MouseMove(dragStart);
                window.MouseDown(dragStart, MouseButton.Left);
                window.MouseMove(dragStart + new Vector(0, -8), RawInputModifiers.LeftMouseButton);
                window.MouseMove(dragEnd, RawInputModifiers.LeftMouseButton);
                Layout(window);
                var previewRoute = Assert.IsType<Point[]>(wire.Route);
                Assert.True(previewRoute.Length > originalRoute.Length,
                    $"Preview {blockerItem.IsPreviewingLocation}, stored {blocker.Location}, displayed {editor.GetLocationInsideEditor(default(Point), blockerItem)}, points {string.Join(" / ", previewRoute)}");
                window.MouseUp(dragEnd, MouseButton.Left);
                Layout(window);
                vm.UndoCommand.Execute(null);
                Assert.Equal(before, GraphSerializer.Serialize(vm, title));
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    private static void AssertClear(Point[] route, IReadOnlyList<Rect> boxes)
    {
        for (var i = 1; i < route.Length; i++)
        {
            var a = route[i - 1];
            var b = route[i];
            Assert.True(a.X == b.X || a.Y == b.Y);
            for (var j = 0; j < boxes.Count; j++)
            {
                if (i == 1 && j == 0 || i == route.Length - 1 && j == 1) continue;
                var box = boxes[j];
                var enters = a.Y == b.Y
                    ? a.Y > box.Top && a.Y < box.Bottom && Math.Min(a.X, b.X) < box.Right && Math.Max(a.X, b.X) > box.Left
                    : a.X > box.Left && a.X < box.Right && Math.Min(a.Y, b.Y) < box.Bottom && Math.Max(a.Y, b.Y) > box.Top;
                Assert.False(enters, $"Сегмент {a} → {b} проходит через {box}.");
            }
        }
    }

    private static void Layout(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    }
}
