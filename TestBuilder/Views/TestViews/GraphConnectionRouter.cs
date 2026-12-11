using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;

namespace TestBuilder.Views.TestViews;

/// <summary>Routes permanent wires in graph coordinates, using measured node rectangles.</summary>
internal sealed class GraphConnectionRouter
{
    private const double PreferredClearance = 30;
    private const double CompactClearance = 13;
    private const double PortLead = 24;
    private const double PreferredApproach = 68;
    private const double CompactApproach = 44;
    private const double BendCost = 24;
    private const double LaneGap = 20;
    private const int MaxGridPoints = 6000;

    private readonly Rect[] _bounds;
    private GraphRoutingChannels? _channels;
    private readonly Rect[] _wideObstacles;
    private readonly Rect[] _compactObstacles;
    private readonly Dictionary<(bool Horizontal, double Axis), List<(double Start, double End)>> _lanes = new();
    // Limit expensive detours per refresh so dragging through a dense graph stays responsive.
    private int _remainingSearchSteps = 40_000;

    public GraphConnectionRouter(IEnumerable<Rect> nodes)
    {
        _bounds = nodes.ToArray();
        _wideObstacles = _bounds.Select(rect => rect.Inflate(PreferredClearance)).ToArray();
        _compactObstacles = _bounds.Select(rect => rect.Inflate(CompactClearance)).ToArray();
    }

    public Point[]? Route(Point source, Point target, int sourceNode, int targetNode) =>
        Route(source, target, sourceNode, targetNode, out _);

    public Point[]? Route(Point source, Point target, int sourceNode, int targetNode, out bool roundCorners)
    {
        var route = TryRoute(source, target, sourceNode, targetNode, _wideObstacles, PreferredApproach - PreferredClearance) ??
            TryRoute(source, target, sourceNode, targetNode, _compactObstacles, CompactApproach - CompactClearance) ??
            TryRoute(source, target, sourceNode, targetNode, _compactObstacles, PortLead - CompactClearance);
        roundCorners = route != null;
        if (route != null) return route;

        // A tight gap or tall obstacle can exhaust the local search. Use actual free space
        // across the graph; keep these corners square so a curve cannot cut into a card.
        var exit = new Point(_bounds[sourceNode].Right, source.Y);
        var entry = new Point(_bounds[targetNode].Left, target.Y);
        if (!IsClear(source, exit, _bounds, sourceNode) || !IsClear(entry, target, _bounds, targetNode)) return null;
        _channels ??= new GraphRoutingChannels(_bounds);
        var middle = _channels.Find(exit, entry);
        return middle == null ? null : Register(source, target, middle);
    }

    private Point[]? TryRoute(Point source, Point target, int sourceNode, int targetNode, Rect[] obstacles, double approachBeyondClearance)
    {
        var start = new Point(Math.Max(source.X + PortLead, obstacles[sourceNode].Right), source.Y);
        var end = new Point(obstacles[targetNode].Left - approachBeyondClearance, target.Y);
        if (source.X < target.X && start.X > end.X && start.Y == end.Y)
            return IsClear(source, target, obstacles, sourceNode, targetNode) ? Register(source, target, []) : null;
        // Align nearby approach columns to avoid a short sideways jog between two vertical segments.
        if (start.X > end.X && start.X - end.X <= LaneGap && start.X <= obstacles[targetNode].Left)
            end = new Point(start.X, end.Y);
        // Connection stubs may leave or enter their own node. The route between them may not.
        if (!IsClear(source, start, obstacles, sourceNode) || !IsClear(end, target, obstacles, targetNode))
            return null;

        var middleX = (start.X + end.X) / 2;
        var middleY = (start.Y + end.Y) / 2;
        Point[][] candidates =
        [
            [start, new(middleX, start.Y), new(middleX, end.Y), end],
            [start, new(start.X, middleY), new(end.X, middleY), end],
            [start, new(start.X, end.Y), end],
            [start, new(end.X, start.Y), end]
        ];
        Point[]? best = null;
        var bestCost = double.PositiveInfinity;
        foreach (var candidate in candidates)
        {
            var cost = 0d;
            var horizontal = true;
            var shared = false;
            foreach (var (from, to) in Segments(candidate))
            {
                if (ReversesAtPort((from, to), start, end) || !IsClear(from, to, obstacles))
                {
                    cost = double.PositiveInfinity;
                    break;
                }
                var nextHorizontal = from.Y == to.Y;
                var overlap = OverlapCost(from, to);
                shared |= overlap > 0;
                cost += Distance(from, to) + overlap + (horizontal == nextHorizontal ? 0 : BendCost);
                horizontal = nextHorizontal;
            }
            if (!horizontal) cost += BendCost;
            if (cost < bestCost)
            {
                best = candidate;
                bestCost = cost;
            }
            if (!shared && cost < double.PositiveInfinity &&
                cost <= Distance(start, end) + (start.Y == end.Y || start.X == end.X ? BendCost : 2 * BendCost))
                return Register(source, target, candidate);
        }

        var channel = new Rect(start, end).Normalize();
        foreach (var margin in new[] { 96d, 240d })
        {
            var path = Search(start, end, obstacles, channel.Inflate(margin), bestCost);
            if (path != null) return Register(source, target, path);
            if (best != null) break;
        }
        return best == null ? null : Register(source, target, best);
    }

    private Point[]? Search(Point start, Point end, Rect[] obstacles, Rect channel, double costLimit)
    {
        if (_remainingSearchSteps == 0) return null;
        var blockers = obstacles.Where(channel.Intersects).ToArray();
        var xs = new SortedSet<double> { channel.Left, channel.Right, start.X, end.X };
        var ys = new SortedSet<double> { channel.Top, channel.Bottom, start.Y, end.Y };
        foreach (var rect in blockers)
        {
            AddWithin(xs, rect.Left, rect.Right, channel.Left, channel.Right);
            AddWithin(ys, rect.Top, rect.Bottom, channel.Top, channel.Bottom);
        }
        // Add a parallel track near a used lane if another connection runs through this area.
        foreach (var (lane, spans) in _lanes)
        {
            if (lane.Horizontal && spans.Any(span => span.Start < channel.Right && span.End > channel.Left))
                AddWithin(ys, lane.Axis - LaneGap, lane.Axis + LaneGap, channel.Top, channel.Bottom);
            if (!lane.Horizontal && spans.Any(span => span.Start < channel.Bottom && span.End > channel.Top))
                AddWithin(xs, lane.Axis - LaneGap, lane.Axis + LaneGap, channel.Left, channel.Right);
            if ((long)xs.Count * ys.Count > MaxGridPoints) return null;
        }
        if ((long)xs.Count * ys.Count > MaxGridPoints) return null;

        var x = xs.ToArray();
        var y = ys.ToArray();
        var width = x.Length;
        var startIndex = Array.BinarySearch(y, start.Y) * width + Array.BinarySearch(x, start.X);
        var endIndex = Array.BinarySearch(y, end.Y) * width + Array.BinarySearch(x, end.X);
        var costs = new double[width * y.Length * 2];
        Array.Fill(costs, double.PositiveInfinity);
        var parents = new int[costs.Length];
        Array.Fill(parents, -1);
        var queue = new PriorityQueue<int, double>();
        costs[startIndex * 2] = 0;
        queue.Enqueue(startIndex * 2, Distance(start, end));

        while (_remainingSearchSteps > 0 && queue.TryDequeue(out var state, out var priority))
        {
            _remainingSearchSteps--;
            if (priority >= costLimit) return null;
            var pointIndex = state / 2;
            var column = pointIndex % width;
            var row = pointIndex / width;
            var point = new Point(x[column], y[row]);
            if (priority > costs[state] + Distance(point, end)) continue;
            if (pointIndex == endIndex)
            {
                var path = new List<Point>();
                for (var item = state; item != -1; item = parents[item])
                    path.Add(new Point(x[item / 2 % width], y[item / 2 / width]));
                path.Reverse();
                return path.ToArray();
            }

            if (column > 0) Visit(column - 1, row, 0);
            if (column + 1 < width) Visit(column + 1, row, 0);
            if (row > 0) Visit(column, row - 1, 1);
            if (row + 1 < y.Length) Visit(column, row + 1, 1);

            void Visit(int nextColumn, int nextRow, int direction)
            {
                var next = new Point(x[nextColumn], y[nextRow]);
                if (ReversesAtPort((point, next), start, end) || !IsClear(point, next, blockers)) return;
                var nextIndex = nextRow * width + nextColumn;
                var nextState = nextIndex * 2 + direction;
                var cost = costs[state] + Distance(point, next) + OverlapCost(point, next);
                if (state % 2 != direction) cost += BendCost;
                if (nextIndex == endIndex && direction != 0) cost += BendCost;
                if (cost >= costs[nextState]) return;
                costs[nextState] = cost;
                parents[nextState] = state;
                queue.Enqueue(nextState, cost + Distance(next, end));
            }
        }
        return null;
    }

    private Point[] Register(Point source, Point target, Point[] middle)
    {
        var points = new List<Point> { source };
        foreach (var point in middle.Append(target))
        {
            if (points[^1] == point) continue;
            if (points.Count >= 2 && IsStraight(points[^2], points[^1], point))
                points[^1] = point;
            else
                points.Add(point);
        }
        foreach (var (from, to) in Segments(points))
        {
            var (key, start, end) = SegmentLane(from, to);
            if (!_lanes.TryGetValue(key, out var spans)) _lanes.Add(key, spans = new());
            spans.Add((start, end));
        }
        return points.ToArray();
    }

    private double OverlapCost(Point from, Point to)
    {
        var (key, start, end) = SegmentLane(from, to);
        return _lanes.TryGetValue(key, out var spans)
            ? 3 * spans.Sum(span => Math.Max(0, Math.Min(end, span.End) - Math.Max(start, span.Start)))
            : 0;
    }

    private static ((bool Horizontal, double Axis) Key, double Start, double End) SegmentLane(Point from, Point to) =>
        from.Y == to.Y
            ? ((true, from.Y), Math.Min(from.X, to.X), Math.Max(from.X, to.X))
            : ((false, from.X), Math.Min(from.Y, to.Y), Math.Max(from.Y, to.Y));

    private static IEnumerable<(Point From, Point To)> Segments(IReadOnlyList<Point> path)
    {
        for (var i = 1; i < path.Count; i++)
            if (path[i - 1] != path[i]) yield return (path[i - 1], path[i]);
    }

    private static bool ReversesAtPort((Point From, Point To) segment, Point start, Point end) =>
        (segment.From == start || segment.To == end) && segment.From.Y == segment.To.Y && segment.From.X > segment.To.X;

    private static bool IsClear(Point from, Point to, Rect[] boxes, int except = -1, int otherExcept = -1)
    {
        var ((horizontal, axis), start, end) = SegmentLane(from, to);
        for (var i = 0; i < boxes.Length; i++)
        {
            if (i == except || i == otherExcept) continue;
            var box = boxes[i];
            if (horizontal
                    ? axis > box.Top && axis < box.Bottom && start < box.Right && end > box.Left
                    : axis > box.Left && axis < box.Right && start < box.Bottom && end > box.Top)
                return false;
        }
        return true;
    }

    private static void AddWithin(SortedSet<double> axis, double first, double second, double min, double max)
    {
        if (first > min && first < max) axis.Add(first);
        if (second > min && second < max) axis.Add(second);
    }

    private static double Distance(Point a, Point b) => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y);

    private static bool IsStraight(Point a, Point b, Point c) =>
        (a.X == b.X && b.X == c.X || a.Y == b.Y && b.Y == c.Y) && Distance(a, c) == Distance(a, b) + Distance(b, c);
}
