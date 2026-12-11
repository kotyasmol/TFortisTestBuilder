using System;
using System.Collections.Generic;
using System.Linq;
using TestBuilder.Domain.Execution;
using TestBuilder.Domain.Steps;
using TestBuilder.ViewModels.StepVM;
using TestBuilder.ViewModels.Graphs;
using TestBuilder.ViewModels.NodifyVM;

namespace TestBuilder.Services;

public sealed record ReportPreviewTarget(string Title, string TestType, bool IncludeVariables,
    string Delivery, bool Rtl, string SerialVariable)
{
    internal bool Cleanup { get; init; }
    internal SendTestReportNodeViewModel[] Senders { get; init; } = [];
    internal BuildTestReportNodeViewModel? Builder { get; init; }
    public override string ToString() => Title;
}

internal sealed record ReportLocation(GraphWorkspaceViewModel Graph, NodeViewModel Node, string Path);

// A read-only inventory of possible sources. Only execution determines which branches contribute.
internal sealed class ReportPreviewSources
{
    internal Dictionary<NodeViewModel, ReportLocation> Locations { get; } = [];
    internal Dictionary<TestReportEntry, NodeViewModel> EntryOwners { get; } = new(ReferenceEqualityComparer.Instance);
    internal Dictionary<string, List<NodeViewModel>> VariableOwners { get; } = new(StringComparer.Ordinal);
    internal HashSet<BuildTestReportNodeViewModel> CleanupBuilders { get; } = [];
    internal List<NodeViewModel> SelftestOwners { get; } = [];
    internal List<TestReportEntry> Entries { get; } = [];
    internal List<(string Path, BuildTestReportNodeViewModel Node)> Builders { get; } = [];
    internal List<SendTestReportNodeViewModel> Senders { get; } = [];

    internal ReportPreviewTarget[] Targets(RtlReportSettings? rtl)
    {
        var targets = new List<ReportPreviewTarget>();
        SendTestReportNodeViewModel[] Matching(string key, bool rtlFormat) => Senders.Where(sender =>
            ReportKey(sender.ReportVariableName) == key && RtlTestReport.IsEndpoint(sender.Endpoint) == rtlFormat).ToArray();
        foreach (var (path, build) in Builders)
        {
            var key = ReportKey(build.ReportVariableName);
            var formats = Senders.Where(send => ReportKey(send.ReportVariableName) == key)
                .Select(send => RtlTestReport.IsEndpoint(send.Endpoint)).Distinct().ToArray();
            foreach (var isRtl in formats.DefaultIfEmpty(rtl != null))
            {
                var delivery = formats.Length == 0 ? $"В профиле нет ноды отправки для переменной «{key}»."
                    : isRtl && rtl == null ? "Для отправки JSON RTL требуется настройка отчёта в справочнике изделия."
                    : $"Отправка из переменной «{key}» при выполнении соответствующей ветви.";
                if (CleanupBuilders.Contains(build))
                    delivery = (Builders.All(item => CleanupBuilders.Contains(item.Node))
                        ? "Включено только формирование отчёта при отказе. " : "Аварийная ветвь. ") + delivery;
                if (formats.Length != 0)
                    delivery += " POST " + string.Join(", ", Matching(key, isRtl)
                        .Select(sender => string.IsNullOrWhiteSpace(sender.Endpoint) ? "/api/Api.svc/result.json" : sender.Endpoint.Trim()).Distinct());
                var title = $"{path} · {key}";
                if (formats.Length > 1) title += isRtl ? " · RTL" : " · текст";
                targets.Add(new ReportPreviewTarget(title,
                    string.IsNullOrWhiteSpace(build.TestType) ? "production" : build.TestType.Trim(),
                    build.IncludeAllVariables, delivery, isRtl,
                    string.IsNullOrWhiteSpace(build.SerialVariableName) ? "SerialNumber" : build.SerialVariableName.Trim()) { Builder = build, Cleanup = CleanupBuilders.Contains(build), Senders = Matching(key, isRtl) });
            }
        }
        var buildKeys = Builders.Select(build => ReportKey(build.Node.ReportVariableName)).ToHashSet(StringComparer.Ordinal);
        foreach (var (key, isRtl) in Senders.Select(send =>
            (ReportKey(send.ReportVariableName), RtlTestReport.IsEndpoint(send.Endpoint))).Distinct())
        {
            if (buildKeys.Contains(key)) continue;
            targets.Add(new ReportPreviewTarget($"Отправка · {key}", "Источник отчёта не определён", false,
                $"В профиле нет ноды формирования отчёта для переменной «{key}». Содержимое этой переменной определяется при выполнении.",
                isRtl, "SerialNumber") { Senders = Matching(key, isRtl) });
        }
        if (targets.Count == 0)
            targets.Add(new ReportPreviewTarget("Поля профиля", "Задаётся в ноде формирования", false,
                "В профиле нет нод формирования и отправки отчёта.", rtl != null, "SerialNumber"));
        return targets.ToArray();
    }

    private static string ReportKey(string? value) => string.IsNullOrWhiteSpace(value) ? "TestReportText" : value.Trim();
}
