using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nodify;
using TestBuilder.ViewModels.NodifyVM;

namespace TestBuilder.Views.TestViews;

public partial class GraphEditorView
{
    private readonly record struct NodeBounds(NodeViewModel Node, Rect Bounds);
    private readonly record struct ConnectionAnchors(RoutedGraphConnection View, ConnectionViewModel Connection, Point Source, Point Target);
    private readonly record struct MeasuredRoute(ConnectionAnchors Anchors, double TargetLeft, Point[]? Points);

    private NodeBounds[] _lastNodeBounds = [];
    private ConnectionAnchors[] _lastConnectionAnchors = [];
    private bool _routeUpdateScheduled;

    internal void QueueConnectionRoutes()
    {
        if (_isDisposed || _routeUpdateScheduled || !Editor.IsEffectivelyVisible) return;
        _routeUpdateScheduled = true;
        Dispatcher.UIThread.Post(() =>
        {
            _routeUpdateScheduled = false;
            if (!_isDisposed && Editor.IsEffectivelyVisible && Editor.GetVisualRoot() != null)
                UpdateConnectionRoutes();
        }, DispatcherPriority.Loaded);
    }

    private void UpdateConnectionRoutes()
    {
        var nodes = new List<NodeBounds>();
        var anchors = new List<ConnectionAnchors>();
        foreach (var visual in RoutingVisuals(Editor))
        {
            if (visual is ItemContainer { DataContext: NodeViewModel node } item && item.Bounds.Width > 0 && item.Bounds.Height > 0)
            {
                var location = item.IsPreviewingLocation ? Editor.GetLocationInsideEditor(default(Point), item) : item.Location;
                nodes.Add(new(node, new Rect(location, item.Bounds.Size)));
            }
            else if (visual is RoutedGraphConnection { DataContext: ConnectionViewModel connection } wire)
                anchors.Add(new(wire, connection, wire.Source, wire.Target));
        }

        if (nodes.SequenceEqual(_lastNodeBounds) && anchors.SequenceEqual(_lastConnectionAnchors)) return;
        _lastNodeBounds = nodes.ToArray();
        _lastConnectionAnchors = anchors.ToArray();

        var indices = new Dictionary<NodeViewModel, int>();
        for (var i = 0; i < nodes.Count; i++) indices.TryAdd(nodes[i].Node, i);
        var router = new GraphConnectionRouter(nodes.Select(node => node.Bounds));
        var routes = new List<MeasuredRoute>();
        // Keep short connections in their local lanes before planning longer routes across the graph.
        foreach (var item in anchors.OrderBy(wire => Math.Abs(wire.Target.X - wire.Source.X) + Math.Abs(wire.Target.Y - wire.Source.Y)))
        {
            var source = item.Connection.Source.Parent;
            var target = item.Connection.Target.Parent;
            if (source != null && target != null && indices.TryGetValue(source, out var start) &&
                indices.TryGetValue(target, out var end) && IsMeasured(item.Source, nodes[start].Bounds) &&
                IsMeasured(item.Target, nodes[end].Bounds))
            {
                var path = router.Route(item.Source, item.Target, start, end, out var roundCorners);
                item.View.CornerRadius = roundCorners ? 22 : 0;
                routes.Add(new(item, nodes[end].Bounds.Left, path));
            }
            else item.View.ApplyRoute(null, null);
        }

        foreach (var target in routes.GroupBy(item => item.Anchors.Connection.Target))
        {
            var branches = target.ToArray();
            var join = FindSharedApproach(branches);
            for (var i = 0; i < branches.Length; i++)
            {
                var branch = branches[i];
                branch.Anchors.View.ApplyRoute(branch.Points, branch.TargetLeft, i == 0 ? null : join);
            }
        }
    }

    private static Point? FindSharedApproach(MeasuredRoute[] branches)
    {
        if (branches.Length < 2) return null;
        var first = branches[0];
        var tip = first.Anchors.View.GetArrowTip(first.TargetLeft, first.Points);
        var arrowBase = first.Anchors.View.GetArrowBase(tip, first.Points);
        var joinX = double.NegativeInfinity;
        foreach (var branch in branches)
        {
            var view = branch.Anchors.View;
            if (branch.Points is not { Length: >= 2 } points || view.GetArrowTip(branch.TargetLeft, points) != tip ||
                view.GetStraightApproachStart(points, branch.TargetLeft) is not { } straightStart) return null;
            joinX = Math.Max(joinX, straightStart.X);
        }
        // Draw the common tail once. Leave both branches selectable past the end of the last turn.
        const double mergeOverlap = 4;
        return joinX + mergeOverlap < arrowBase.X ? new Point(joinX + mergeOverlap, tip.Y) : null;
    }

    private static bool IsMeasured(Point anchor, Rect node) =>
        double.IsFinite(anchor.X) && double.IsFinite(anchor.Y) && node.Inflate(2).Contains(anchor);

    private static IEnumerable<Visual> RoutingVisuals(Visual parent)
    {
        foreach (var child in parent.GetVisualChildren())
        {
            if (child is ItemContainer or RoutedGraphConnection)
                yield return child;
            else
                foreach (var visual in RoutingVisuals(child))
                    yield return visual;
        }
    }
}
