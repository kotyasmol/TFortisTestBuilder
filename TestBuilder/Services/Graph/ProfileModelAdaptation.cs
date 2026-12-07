using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using TestBuilder.Domain.Steps;
using TestBuilder.Models;
using TestBuilder.Services.Logging;
using TestBuilder.ViewModels.Graphs;
using TestBuilder.ViewModels.NodifyVM;
using TestBuilder.ViewModels.StepVM;

namespace TestBuilder.Services.Graph;

/// <summary>A reversible edit of known identity fields; hardware methodology is never inferred from a name.</summary>
internal sealed class ProfileModelAdaptation
{
    readonly List<(Action Apply, Action Undo)> edits = new();
    public void Apply() { foreach (var edit in edits) edit.Apply(); }
    public void Undo() { foreach (var edit in edits.AsEnumerable().Reverse()) edit.Undo(); }
    void Edit<T>(Func<T> get, Action<T> set, T value)
    {
        var before = get();
        if (!Equals(before, value)) edits.Add((() => set(value), () => set(before)));
    }

    public static IEnumerable<NodeViewModel> All(GraphWorkspaceViewModel root)
    {
        var seen = new HashSet<GraphWorkspaceViewModel>();
        IEnumerable<NodeViewModel> Visit(GraphWorkspaceViewModel graph)
        {
            if (!seen.Add(graph)) yield break;
            foreach (var node in graph.Nodes)
            {
                yield return node;
                if (node is ICompositeNodeViewModel composite)
                    foreach (var child in Visit(composite.BodyGraph)) yield return child;
            }
        }
        foreach (var node in Visit(root)) yield return node;
        foreach (var action in root.QuickActions)
            foreach (var graph in new[] { action.Graph, action.OffGraph })
                foreach (var node in Visit(graph)) yield return node;
    }

    public static ProfileModelAdaptation Create(GraphWorkspaceViewModel root, EquipmentModel? source, EquipmentModel target)
    {
        var plan = new ProfileModelAdaptation();
        var nodes = All(root).ToArray();
        var serialNames = nodes.OfType<GetSerialNumberFromServerNodeViewModel>().Select(n => n.OutputVariableName)
            .Append("SerialNumber").Append("NetTest.SerialNumber").ToHashSet(StringComparer.Ordinal);
        var series = target.SerialSeries;
        foreach (var node in nodes)
        {
            switch (node)
            {
                case GetSerialNumberFromServerNodeViewModel serial:
                    plan.Edit(() => serial.DeviceType, v => serial.DeviceType = v, target.EffectiveServerDeviceType ?? "");
                    plan.Edit(() => serial.ExpectedSerialPrefix, v => serial.ExpectedSerialPrefix = v, "");
                    plan.Edit(() => serial.UseFixedSerialNumber, v => serial.UseFixedSerialNumber = v, false);
                    plan.Edit(() => serial.FixedSerialNumber, v => serial.FixedSerialNumber = v, 0);
                    break;
                case BuildMacFromSerialNodeViewModel mac:
                    plan.Edit(() => mac.SerialOffset, v => mac.SerialOffset = v, series?.SerialOffset ?? 0);
                    plan.Edit(() => mac.MacPrefix, v => mac.MacPrefix = v, series?.MacPrefix ?? "");
                    break;
                case CheckVariableRangeNodeViewModel range when serialNames.Contains(range.VariableName) && series != null:
                    plan.Edit(() => range.Min, v => range.Min = v, (double)series.FirstSerialNumber);
                    plan.Edit(() => range.Max, v => range.Max = v, (double)series.LastSerialNumber);
                    plan.Edit(() => range.Inclusive, v => range.Inclusive = v, true);
                    plan.Edit(() => range.FailMessage, v => range.FailMessage = v,
                        $"Серийный номер для «{target.Name}» должен быть {series.FirstSerialNumber}–{series.LastSerialNumber}.");
                    break;
                case BuildTestReportNodeViewModel report:
                    plan.Edit(() => report.ExpectedSerialPrefix, v => report.ExpectedSerialPrefix = v, "");
                    break;
                case SendTestReportNodeViewModel send:
                    if (string.IsNullOrWhiteSpace(send.Endpoint) || IsLegacyEndpoint(send.Endpoint) || RtlTestReport.IsEndpoint(send.Endpoint))
                        plan.Edit(() => send.Endpoint, v => send.Endpoint = v,
                            target.RtlReport == null ? "/api/Api.svc/result.json" : RtlTestReport.Endpoint);
                    break;
                case PrintLabelNodeViewModel print:
                    plan.RetargetLabel(print, source, target, 0);
                    break;
                case SetProMacNodeViewModel pro:
                    plan.Edit(() => pro.BoardVersion, v => pro.BoardVersion = v, series?.BoardVersion ?? "");
                    break;
                case SelfTestCheckNodeViewModel { Psw2G6FHardwareChecks: true } selftest:
                    plan.Edit(() => selftest.Psw2G6FHardwareChecks, v => selftest.Psw2G6FHardwareChecks = v, false);
                    break;
            }
        }
        return plan;
    }

    static bool IsLegacyEndpoint(string endpoint) => endpoint.Trim().TrimStart('/').Equals("api/Api.svc/result.json", StringComparison.OrdinalIgnoreCase);

    void RetargetLabel(PrintLabelNodeViewModel print, EquipmentModel? source, EquipmentModel target, int variant)
    {
        var oldTemplate = print.LabelTemplate;
        var oldFormat = print.UseQtProZplFormat;
        var oldFlags = print.DataSourceFlags;
        var oldSerial = print.ManualSerialNumber;
        var oldMac = print.ManualMacAddress;
        var board = target.RtlReport != null;
        var template = oldTemplate?.Copy();
        if (template != null && template.UseShortSerial == board)
        {
            IEnumerable<LabelTemplateDefinition> templates = LabelTemplateCatalog.Defaults();
            try { templates = LabelTemplateCatalog.ConfiguredTemplates().Concat(templates).ToArray(); }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException)
            {
                DiagnosticLog.WriteException("Каталог макетов при смене изделия", ex);
            }
            template = templates.First(t => board ? !t.UseShortSerial && t.Language == "EPL" : t.UseShortSerial && t.RequiresMac && t.Language == "ZPL").Copy();
        }
        if (template != null)
        {
            var names = new[] { source?.Name, oldTemplate?.Name }.OfType<string>().Where(n => n.Length > 0 && !n.Equals(target.Name, StringComparison.OrdinalIgnoreCase)).Distinct().ToArray();
            template.Command = ParameterizeNames(template.Command, names);
            if (template.Layout is { } layout)
            {
                foreach (var element in layout.Elements.Where(e => e.Kind == "Text"))
                {
                    element.Value = ParameterizeText(element.Value, names);
                    if (names.Contains(element.Name, StringComparer.OrdinalIgnoreCase)) element.Name = target.Name;
                }
                if (layout.OriginalCommand != null)
                    layout.OriginalCommand = ParameterizeNames(layout.OriginalCommand, names);
            }
            template.Name = target.Name;
            if (target.SerialSeries != null && target.LabelCode.HasValue)
                template = LabelPrintContent.ForModel(template, target, variant);
        }
        var updated = template;
        edits.Add((() =>
        {
            print.LabelTemplate = updated; print.UseQtProZplFormat = updated?.UseShortSerial ?? !board;
            print.DataSourceFlags = (false, false); print.ManualSerialNumber = ""; print.ManualMacAddress = "";
        }, () =>
        {
            print.LabelTemplate = oldTemplate; print.UseQtProZplFormat = oldFormat;
            print.DataSourceFlags = oldFlags; print.ManualSerialNumber = oldSerial; print.ManualMacAddress = oldMac;
        }));
    }

    internal static string ParameterizeNames(string command, IEnumerable<string> names)
    {
        // Replace only printable text, never paths, JSON selectors, IDs, scripts or graph labels.
        command = Regex.Replace(command, @"(\^FD)([^\^]*)(\^FS)", m => m.Groups[1].Value + ParameterizeText(m.Groups[2].Value, names) + m.Groups[3].Value);
        return Regex.Replace(command, "(?m)^(A[^\\r\\n]*,\")([^\"]*)(\")$", m => m.Groups[1].Value + ParameterizeText(m.Groups[2].Value, names) + m.Groups[3].Value);
    }

    internal static string ParameterizeText(string text, IEnumerable<string> names)
    {
        var literals = names.Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(n => n.Length).Select(Regex.Escape).ToArray();
        if (literals.Length == 0) return text;
        // One pass preserves existing placeholders and never replaces text inside a newly inserted placeholder.
        return Regex.Replace(text, @"\{\{[^{}]*\}\}|(?:" + string.Join("|", literals) + ")",
            m => m.Value.StartsWith("{{", StringComparison.Ordinal) ? m.Value : "{{Name}}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }
}
