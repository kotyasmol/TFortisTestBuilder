using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;

namespace TestBuilder.Views.TestViews;

/// <summary>Free vertical intervals between consecutive node edges, shared by wires that need a wider detour.</summary>
internal sealed class GraphRoutingChannels
{
    private readonly record struct Cell(int Column, double Top, double Bottom);

    private readonly double[] _edges;
    private readonly Cell[][] _columns;

    public GraphRoutingChannels(Rect[] nodes)
    {
        const double outside = 30;
        var top = nodes.Min(node => node.Top) - outside;
        var bottom = nodes.Max(node => node.Bottom) + outside;
        _edges = nodes.SelectMany(node => new[] { node.Left, node.Right })
            .Append(nodes.Min(node => node.Left) - outside).Append(nodes.Max(node => node.Right) + outside)
            .Distinct().Order().ToArray();
        _columns = new Cell[_edges.Length - 1][];
        var byTop = nodes.OrderBy(node => node.Top).ToArray();
        for (var i = 0; i < _columns.Length; i++)
        {
            var cells = new List<Cell>();
            var y = top;
            foreach (var node in byTop)
            {
                if (node.Right <= _edges[i] || node.Left >= _edges[i + 1]) continue;
                if (y < node.Top) cells.Add(new(i, y, node.Top));
                y = Math.Max(y, node.Bottom);
            }
            if (y < bottom) cells.Add(new(i, y, bottom));
            _columns[i] = cells.ToArray();
        }
    }

    public Point[]? Find(Point exit, Point entry)
    {
        // Leave an output to the right of its card and approach an input from the left.
        var startColumn = Array.BinarySearch(_edges, exit.X);
        var endColumn = Array.BinarySearch(_edges, entry.X) - 1;
        var start = AtHeight(startColumn, exit.Y);
        var end = AtHeight(endColumn, entry.Y);
        if (start is not { } first || end is not { } last) return null;

        var parents = new Dictionary<Cell, Cell> { [first] = first };
        var queue = new Queue<Cell>();
        queue.Enqueue(first);
        while (queue.TryDequeue(out var cell))
        {
            if (cell == last) return Trace(parents, first, last, exit.Y, entry.Y);
            Visit(cell.Column - 1);
            Visit(cell.Column + 1);

            void Visit(int column)
            {
                if (column < 0 || column >= _columns.Length) return;
                foreach (var next in _columns[column])
                {
                    if (next.Top >= cell.Bottom) break;
                    if (next.Bottom > cell.Top && parents.TryAdd(next, cell)) queue.Enqueue(next);
                }
            }
        }
        return null;
    }

    private Cell? AtHeight(int column, double y)
    {
        foreach (var cell in _columns[column])
            if (y >= cell.Top && y <= cell.Bottom) return cell;
        return null;
    }

    private Point[] Trace(Dictionary<Cell, Cell> parents, Cell first, Cell last, double startY, double endY)
    {
        var path = new Stack<Cell>();
        for (var cell = last; cell != first; cell = parents[cell]) path.Push(cell);
        path.Push(first);

        var points = new List<Point>();
        var y = startY;
        while (path.TryPop(out var cell))
        {
            var x = (_edges[cell.Column] + _edges[cell.Column + 1]) / 2;
            points.Add(new Point(x, y));
            if (path.TryPeek(out var next))
            {
                var top = Math.Max(cell.Top, next.Top);
                var bottom = Math.Min(cell.Bottom, next.Bottom);
                var inset = Math.Min(12, (bottom - top) / 2);
                y = Math.Clamp(endY, top + inset, Math.Max(top + inset, bottom - inset));
            }
            else y = endY;
            points.Add(new Point(x, y));
        }
        return points.ToArray();
    }
}
