using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using TestBuilder.Domain.Execution;
using TestBuilder.Services;
using TestBuilder.Views;

namespace TestBuilder.ViewModels;

public partial class TestViewModel
{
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
            !ReferenceEquals(old, graph.ReportTemplate)) return;

        var next = result.Template;
        if (old == null ? next == null : next != null &&
            old.IncludeAutomaticEntries == next.IncludeAutomaticEntries && old.Fields.SequenceEqual(next.Fields)) return;

        _history.Execute(graph, new ProfileMetadataCommand(
            () => graph.ReportTemplate = next,
            () => graph.ReportTemplate = old));
    }
}
