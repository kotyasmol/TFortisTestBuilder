using System;
using System.Collections.Generic;
using System.Linq;
using TestBuilder.Domain.Execution;
using TestBuilder.Services;
using TestBuilder.ViewModels.NodifyVM;
using TestBuilder.ViewModels.StepVM;

namespace TestBuilder.ViewModels;

public sealed class ReportPreviewLine
{
    internal ReportPreviewLine(TestReportEntry entry, IReadOnlyList<ReportLocation> locations,
        bool included, Action<bool>? toggle)
    {
        Name = entry.Name;
        Value = entry.Value;
        Locations = locations;
        _included = included;
        _toggle = toggle;
    }

    private readonly Action<bool>? _toggle;
    private readonly bool _included;
    public string Name { get; }
    public string Value { get; }
    internal IReadOnlyList<ReportLocation> Locations { get; }
    public bool CanToggle => _toggle != null;
    public bool Included
    {
        get => _included;
        set { if (value != _included) _toggle?.Invoke(value); }
    }
}

internal sealed record ReportExclusionEdit(NodeViewModel Owner, string[] Before, string[] After);

public partial class ReportTemplateEditorViewModel
{
    private readonly ReportPreviewSources _sources;
    private readonly RtlReportSettings? _rtl;
    private readonly Dictionary<NodeViewModel, HashSet<string>> _exclusions = [];
    private IReadOnlyList<ReportPreviewLine> _lines = [];
    public IReadOnlyList<ReportPreviewLine> VisibleLines => string.IsNullOrWhiteSpace(PreviewSearch) ? _lines :
        _lines.Where(row => row.Name.Contains(PreviewSearch.Trim(), StringComparison.OrdinalIgnoreCase) ||
                            row.Value.Contains(PreviewSearch.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();
    public string PlanText => ReportPayloadPreview.Plan(PreviewTarget, _rtl, Preview, PlannedValue);

    private string PlannedValue(TestReportEntry row)
    {
        if (row.Name == ReportField.TestTypeLabel) return PreviewTarget.TestType;
        if (_sources.EntryOwners.TryGetValue(row, out var owner))
            return owner switch
            {
                SubtestNodeViewModel => "‹true при успехе, состояние или причина при отказе›",
                CheckRegisterRangeNodeViewModel register when row.Name == register.ReportName.Trim() =>
                    $"‹измерение регистра {register.Address}, диапазон {register.Min}..{register.Max}, или ошибка чтения›",
                WaitVariableUntilNodeViewModel wait => $"‹значение {wait.VariableName} или причина отказа›",
                _ => $"‹результат ноды {owner.DisplayTitle}›"
            };
        return _deviceEntries.Contains(row) ? $"‹поле тестовой страницы: {row.Name}›" : $"‹{row.Value}›";
    }
    private ReportPayloadSnapshot? Snapshot => PreviewTarget.Builder?.LastBuiltReport;
    private ReportPayloadSnapshot? LastRequest => PreviewTarget.Senders.Select(sender => sender.LastRequest)
        .Where(snapshot => snapshot != null).MaxBy(snapshot => snapshot!.Time);
    public string? SentPayload => PreviewTarget.Rtl ? LastRequest?.Json : LastRequest?.Text;
    public string RequestTitle => LastRequest == null ? "Для этой переменной ещё не было попытки отправки" :
        $"Последняя попытка отправки из этой переменной · {LastRequest.Time:g}";
    public string? LastPayload => PreviewTarget.Rtl ? Snapshot?.Json : Snapshot?.Text;
    public string LastPayloadTitle => LastPayload == null ? "Для этой ноды пока нет сформированного отчёта" :
        $"Последний сформированный отчёт · {Snapshot!.Time:g}";

    internal ReportExclusionEdit[] ExclusionEdits => _exclusions
        .Where(pair => !pair.Value.SetEquals(pair.Key.ExcludedReportEntries))
        .Select(pair => new ReportExclusionEdit(pair.Key, pair.Key.ExcludedReportEntries, pair.Value.Order(StringComparer.Ordinal).ToArray()))
        .ToArray();

    private bool Included(NodeViewModel owner, string key) => _exclusions.TryGetValue(owner, out var draft)
        ? !draft.Contains(key) : !owner.ExcludedReportEntries.Contains(key, StringComparer.Ordinal);

    private void SetIncluded(NodeViewModel owner, string key, bool include)
    {
        if (!_exclusions.TryGetValue(owner, out var draft))
            _exclusions[owner] = draft = new(owner.ExcludedReportEntries, StringComparer.Ordinal);
        if (include) draft.Remove(key);
        else draft.Add(key);
        RefreshPreview();
    }

    private IReadOnlyList<ReportLocation> Locations(IEnumerable<NodeViewModel> nodes) => nodes
        .Where(_sources.Locations.ContainsKey).Select(node => _sources.Locations[node]).Distinct().ToArray();

    private IEnumerable<NodeViewModel> VariableOwners(string key) =>
        _sources.VariableOwners.TryGetValue(key, out var owners) ? owners : [];

    private void RefreshPreview()
    {
        var builder = PreviewTarget.Builder;
        var explicitFields = new Dictionary<TestReportEntry, ReportFieldEditorViewModel>(ReferenceEqualityComparer.Instance);
        IReadOnlyList<TestReportEntry> candidates;
        if (UseTemplate)
        {
            var fields = Rows.Select(row => row.ToField()).ToArray();
            var editors = new Dictionary<ReportField, ReportFieldEditorViewModel>(ReferenceEqualityComparer.Instance);
            for (var i = 0; i < fields.Length; i++) editors[fields[i]] = Rows[i];
            var template = new ReportTemplate { Fields = fields, IncludeAutomaticEntries = IncludeAutomaticEntries };
            candidates = template.ProjectRows(_automaticEntries, PreviewTarget.TestType, field =>
            {
                var preview = field.GetPreview();
                explicitFields[preview] = editors[field];
                return preview;
            });
        }
        else
        {
            var rows = new List<TestReportEntry> { new(ReportField.TestTypeLabel, true, PreviewTarget.TestType) };
            rows.AddRange(_automaticEntries);
            if (PreviewTarget.IncludeVariables)
                rows.AddRange(_knownVariableKeys.Select(key => new TestReportEntry(key, true, $"Переменная {key}")));
            candidates = rows;
        }

        var lines = new List<ReportPreviewLine>();
        var output = new List<TestReportEntry>();
        foreach (var entry in candidates)
        {
            var key = entry.Name;
            NodeViewModel? owner = null;
            IEnumerable<NodeViewModel> origins = [];
            Action<bool>? toggle = null;
            if (entry.Name == ReportField.TestTypeLabel)
            {
                if (builder != null) origins = [builder];
            }
            else if (explicitFields.TryGetValue(entry, out var editor))
            {
                origins = editor.Source switch
                {
                    ReportSourceKind.Entry => _automaticEntries.Where(row => row.Name == editor.Key.Trim())
                        .SelectMany(row => _sources.EntryOwners.TryGetValue(row, out var node) ? new[] { node } : _sources.SelftestOwners.ToArray()),
                    ReportSourceKind.AllPassed => editor.Key.Split(';', StringSplitOptions.TrimEntries).SelectMany(VariableOwners),
                    _ => VariableOwners(editor.Key.Trim()).Concat(VariableOwners(editor.StatusKey.Trim()))
                };
                toggle = include => editor.Enabled = include;
            }
            else if (_sources.EntryOwners.TryGetValue(entry, out owner))
            {
                origins = [owner];
            }
            else
            {
                var deviceField = _deviceEntries.Contains(entry);
                origins = deviceField ? _sources.SelftestOwners : VariableOwners(key);
                owner = builder;
                key = deviceField ? ReportTemplate.DeviceFieldKey(key) : ReportTemplate.VariableFieldKey(key);
            }
            var included = owner == null || Included(owner, key);
            if (owner != null) toggle = include => SetIncluded(owner, key, include);
            if (included) output.Add(entry);
            var display = entry.Name == ReportField.TestTypeLabel && builder != null
                ? entry with { Value = $"{entry.Value} · {PreviewTarget.Title} · поле «Тип проверки»" } : entry;
            lines.Add(new ReportPreviewLine(display, Locations(origins), included, toggle));
        }
        _lines = lines;
        Preview = output;
        OnPropertyChanged(nameof(VisibleLines));
        OnPropertyChanged(nameof(PlanText));
        OnPropertyChanged(nameof(LastPayloadTitle));
        OnPropertyChanged(nameof(LastPayload));
        OnPropertyChanged(nameof(SentPayload));
        OnPropertyChanged(nameof(RequestTitle));
    }

    private readonly HashSet<TestReportEntry> _deviceEntries;
    partial void OnPreviewSearchChanged(string value) => OnPropertyChanged(nameof(VisibleLines));
}
