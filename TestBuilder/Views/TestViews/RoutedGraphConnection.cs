using System;
using System.Linq;
using Avalonia;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Nodify;

namespace TestBuilder.Views.TestViews;

public sealed class RoutedGraphConnection : CircuitConnection
{
    private const double ArrowGap = 8;
    private sealed record WireLayout(Point Source, Point Target, Point Tip, Point[]? Route, Point? Join);
    private static readonly StyledProperty<WireLayout?> LayoutProperty =
        AvaloniaProperty.Register<RoutedGraphConnection, WireLayout?>("WireLayout");

    static RoutedGraphConnection() => AffectsGeometry<RoutedGraphConnection>(LayoutProperty);

    protected override Type StyleKeyOverride => typeof(CircuitConnection);

    private WireLayout? CurrentLayout =>
        GetValue(LayoutProperty) is { } layout && layout.Source == Source && layout.Target == Target ? layout : null;

    internal Point[]? Route => CurrentLayout?.Route;
    internal Point? ArrowTip => CurrentLayout?.Tip;
    internal Point? SharedApproachJoin => CurrentLayout?.Join;

    internal Point GetArrowTip(double targetLeft, Point[]? route)
    {
        var gap = route is { Length: >= 2 } ? Math.Clamp((targetLeft - route[^2].X) / 2, 0, ArrowGap) : ArrowGap;
        return new Point(Math.Min(Target.X, targetLeft - gap), Target.Y);
    }

    internal Point? GetStraightApproachStart(Point[] points, double targetLeft)
    {
        var arrowBase = GetArrowBase(GetArrowTip(targetLeft, points), points);
        var lastTurn = points[^2];
        if (lastTurn.Y != arrowBase.Y || lastTurn.X >= arrowBase.X) return null;
        var cut = points.Length > 2 ? CornerCut(VectorBetween(points[^3], lastTurn), VectorBetween(lastTurn, arrowBase)) : 0;
        return new Point(lastTurn.X + cut, lastTurn.Y);
    }

    internal void ApplyRoute(Point[]? route, double? targetLeft, Point? join = null)
    {
        var old = GetValue(LayoutProperty);
        var next = targetLeft is { } left
            ? new WireLayout(Source, Target, GetArrowTip(left, route), route, join)
            : null;
        if (old == next || (old != null && next != null && old.Source == next.Source && old.Target == next.Target &&
                            old.Tip == next.Tip && old.Join == next.Join && old.Route != null && route != null &&
                            old.Route.SequenceEqual(route))) return;
        SetValue(LayoutProperty, next);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        this.FindAncestorOfType<GraphEditorView>()?.QueueConnectionRoutes();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SourceProperty || change.Property == TargetProperty || change.Property == DataContextProperty)
            this.FindAncestorOfType<GraphEditorView>()?.QueueConnectionRoutes();
    }

    protected override (Vector, Vector) GetOffset() => CurrentLayout != null ? (default, default) : base.GetOffset();

    protected override ((Point ArrowStartSource, Point ArrowStartTarget), (Point ArrowEndSource, Point ArrowEndTarget))
        DrawLineGeometry(StreamGeometryContext context, Point source, Point target)
    {
        if (ArrowTip is not { } tip) return base.DrawLineGeometry(context, source, target);
        var arrowBase = GetArrowBase(tip);
        if (Route is not { Length: >= 2 } points || points[^2].Y != arrowBase.Y || points[^2].X >= arrowBase.X)
            return base.DrawLineGeometry(context, source, tip);
        context.BeginFigure(source, false);
        for (var i = 1; i < points.Length - 1; i++)
        {
            var corner = points[i];
            var previous = points[i - 1];
            var next = i == points.Length - 2 ? arrowBase : points[i + 1];
            var incoming = VectorBetween(previous, corner);
            var outgoing = VectorBetween(corner, next);
            var cut = CornerCut(incoming, outgoing);
            if (cut <= 0)
            {
                context.LineTo(corner);
                continue;
            }
            context.LineTo(corner - incoming * (cut / incoming.Length));
            context.QuadraticBezierTo(corner, corner + outgoing * (cut / outgoing.Length));
        }
        context.LineTo(SharedApproachJoin ?? arrowBase);
        context.EndFigure(false);
        return ((points[1], source), (points[^2], tip));
    }

    protected override void DrawArrowGeometry(StreamGeometryContext context, Point source, Point target,
        ConnectionDirection direction, ArrowHeadShape shape, Orientation orientation)
    {
        if (SharedApproachJoin != null) return;
        if (ArrowTip is not { } tip)
        {
            base.DrawArrowGeometry(context, source, target, direction, shape, orientation);
            return;
        }
        var arrowBase = GetArrowBase(tip);
        var width = tip.X - arrowBase.X;
        var halfHeight = ArrowSize.Width > 0 ? ArrowSize.Height * width / ArrowSize.Width / 2 : 0;
        context.BeginFigure(new Point(arrowBase.X, arrowBase.Y - halfHeight), true);
        context.LineTo(tip);
        context.LineTo(new Point(arrowBase.X, arrowBase.Y + halfHeight));
        context.EndFigure(true);
    }

    internal Point GetArrowBase(Point tip, Point[]? route) => new(tip.X - ArrowWidth(tip, route), tip.Y);

    internal Point GetArrowBase(Point tip) => GetArrowBase(tip, Route);

    private double ArrowWidth(Point tip, Point[]? route) => route is { Length: >= 2 } &&
        route[^2].Y == tip.Y && route[^2].X < tip.X
            ? Math.Min(ArrowSize.Width, 0.55 * (tip.X - route[^2].X))
            : ArrowSize.Width;

    private static Vector VectorBetween(Point from, Point to) => new(to.X - from.X, to.Y - from.Y);

    private double CornerCut(Vector incoming, Vector outgoing)
    {
        if (incoming.X * outgoing.Y == incoming.Y * outgoing.X) return 0;
        // Keep both ends of a short segment from being rounded past one another.
        return Math.Min(CornerRadius, 0.45 * Math.Min(incoming.Length, outgoing.Length));
    }
}
