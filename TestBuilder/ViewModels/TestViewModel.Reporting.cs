using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using TestBuilder.Domain.Execution;
using TestBuilder.Services;
using TestBuilder.Views;
using TestBuilder.ViewModels.NodifyVM;

namespace TestBuilder.ViewModels;

public partial class TestViewModel
{
    internal event Action<NodeViewModel>? ReportNodeRequested;
    private readonly ReportVariableHistory _reportVariableHistory = new();

    internal async Task ConfigureReportTemplateAsync(Window owner)
    {
        if (!CanEditQuickActions) return;
        var graph = RootGraph;
        var old = graph.ReportTemplate;
        var path = _currentProfilePath;
        var observedNames = _reportVariableHistory.Read(path);
        var sources = new ReportPreviewSources();
        var knownKeys = Enum.GetValues<ReportSourceKind>().ToDictionary(kind => kind,
            kind => ReportSourceCatalog.Collect(graph, kind, observedNames,
                kind == ReportSourceKind.Entry ? sources : null));
        var draft = new ReportTemplateEditorViewModel(old, kind => knownKeys[kind],
            old == null && ReportSourceCatalog.UsesAllVariables(graph), sources,
            graph.UseCatalogSerials ? SelectedEquipmentModel?.RtlReport : null);
        var result = await new ReportTemplateView(draft).ShowAsync<ReportTemplateEditResult?>(owner);
        if (result == null || !CanEditQuickActions || path != _currentProfilePath ||
            !ReferenceEquals(graph, RootGraph) || !ReferenceEquals(old, graph.ReportTemplate)) return;

        var next = result.Template;
        var sameTemplate = old == null ? next == null : next != null &&
            old.IncludeAutomaticEntries == next.IncludeAutomaticEntries && old.Fields.SequenceEqual(next.Fields);
        if (!sameTemplate || result.Exclusions.Length != 0)
        {
            void Apply(bool forward)
            {
                graph.ReportTemplate = forward ? next : old;
                foreach (var edit in result.Exclusions) edit.Owner.ExcludedReportEntries = forward ? edit.After : edit.Before;
            }
            _history.Execute(graph, new ProfileMetadataCommand(() => Apply(true), () => Apply(false)));
        }

        if (result.Location is not { } location || !location.Graph.Nodes.Contains(location.Node)) return;
        NavigateToGraph(location.Graph);
        if (!ReferenceEquals(CurrentGraph, location.Graph)) return;
        foreach (var previous in SelectedNodes.ToArray()) previous.IsSelected = false;
        SelectedNodes.Clear();
        SelectedConnection = null;
        location.Node.IsSelected = true;
        if (!SelectedNodes.Contains(location.Node)) SelectedNodes.Add(location.Node);
        ReportNodeRequested?.Invoke(location.Node);
    }
}
