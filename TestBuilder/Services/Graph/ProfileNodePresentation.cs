using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using TestBuilder.ViewModels.Graphs;
using TestBuilder.ViewModels.NodifyVM;
using TestBuilder.ViewModels.StepVM;

namespace TestBuilder.Services.Graph;

/// <summary>Derived colors never rewrite legacy JSON colors or graph connections.</summary>
internal sealed class ProfileNodePresentation : IDisposable
{
    readonly GraphWorkspaceViewModel root;
    readonly HashSet<GraphWorkspaceViewModel> graphs = new();
    readonly HashSet<NodeViewModel> nodes = new();

    public ProfileNodePresentation(GraphWorkspaceViewModel root)
    {
        this.root = root;
        root.QuickActions.CollectionChanged += CollectionChanged;
        Refresh();
    }

    void CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => Refresh();

    void NodeChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SubtestNodeViewModel.RunOnFailure) or nameof(NodeViewModel.LoopFields) ||
            e.PropertyName == nameof(NodeViewModel.HasMissingMigrationSettings) && sender is NodeViewModel { RequiresMigrationSettings: true })
            Refresh();
    }

    private void Refresh()
    {
        var activeGraphs = new HashSet<GraphWorkspaceViewModel>();
        var activeNodes = new HashSet<NodeViewModel>();

        var loops = new Stack<List<LoopFieldGroup>>();
        bool Visit(GraphWorkspaceViewModel graph, bool failure, string path = "")
        {
            if (!activeGraphs.Add(graph)) return false;
            if (graphs.Add(graph))
            {
                graph.Nodes.CollectionChanged += CollectionChanged;
                graph.Connections.CollectionChanged += CollectionChanged;
            }
            var normal = Reach(graph, graph.Nodes.Where(n => n is StartNodeViewModel or BodyStartNodeViewModel), false);
            var errorStarts = graph.Connections.Where(c => ErrorOutput(c.Source.Title)).Select(c => c.Target.Parent!).ToArray();
            var errors = Reach(graph, errorStarts, true);
            errors.ExceptWith(normal); // A shared join/end belongs to normal execution.
            var needsMigration = false;
            var index = 0;
            foreach (var node in graph.Nodes)
            {
                activeNodes.Add(node);
                var boundary = node is StartNodeViewModel or EndNodeViewModel or BodyStartNodeViewModel or BodyEndNodeViewModel;
                if (!boundary) index++;
                node.IsInsideLoop = loops.Count > 0 && !boundary && node is not LegacyNodeViewModel;
                var position = path + index;
                if (node.IsInsideLoop && node.LoopFields.Length > 0)
                    foreach (var fields in loops)
                        fields.Add(new LoopFieldGroup(node, position, node.DisplayedLoopFields));
                if (nodes.Add(node)) node.PropertyChanged += NodeChanged;
                var isFailure = failure || errors.Contains(node) || node is SubtestNodeViewModel { RunOnFailure: true };
                if (node is ForEachSlaveNodeViewModel) loops.Push(new());
                node.HasMigrationInBody = node is ICompositeNodeViewModel composite &&
                    Visit(composite.BodyGraph, isFailure, node.IsInsideLoop ? position + "." : "");
                if (node is ForEachSlaveNodeViewModel loop)
                {
                    var groups = loops.Pop();
                    if (!loop.LoopGroups.SequenceEqual(groups)) loop.LoopGroups = groups.ToArray();
                }
                node.SetFailureHandling(isFailure);
                needsMigration |= node is LegacyNodeViewModel || node.HasMissingMigrationSettings || node.HasMigrationInBody;
            }
            return needsMigration;
        }

        Visit(root, false);
        foreach (var action in root.QuickActions)
        {
            Visit(action.Graph, false);
            Visit(action.OffGraph, false);
        }
        foreach (var graph in graphs.Where(g => !activeGraphs.Contains(g)).ToArray())
        {
            graph.Nodes.CollectionChanged -= CollectionChanged;
            graph.Connections.CollectionChanged -= CollectionChanged;
            graphs.Remove(graph);
        }
        foreach (var node in nodes.Where(n => !activeNodes.Contains(n)).ToArray())
        {
            node.PropertyChanged -= NodeChanged;
            nodes.Remove(node);
        }
    }

    static bool ErrorOutput(string title) => title is "False" or "Error" or "Отмена";
    static HashSet<NodeViewModel> Reach(GraphWorkspaceViewModel graph, IEnumerable<NodeViewModel> start, bool allOutputs)
    {
        var reached = new HashSet<NodeViewModel>();
        var queue = new Queue<NodeViewModel>(start.Where(n => n != null));
        while (queue.TryDequeue(out var node))
        {
            if (!reached.Add(node)) continue;
            foreach (var edge in graph.Connections.Where(c => ReferenceEquals(c.Source.Parent, node) && (allOutputs || !ErrorOutput(c.Source.Title))))
                if (edge.Target.Parent is { } target) queue.Enqueue(target);
        }
        return reached;
    }

    public void Dispose()
    {
        root.QuickActions.CollectionChanged -= CollectionChanged;
        foreach (var graph in graphs)
        {
            graph.Nodes.CollectionChanged -= CollectionChanged;
            graph.Connections.CollectionChanged -= CollectionChanged;
        }
        foreach (var node in nodes) node.PropertyChanged -= NodeChanged;
        graphs.Clear(); nodes.Clear();
    }
}
