using System;
using System.Collections.Generic;
using System.Linq;
using TestBuilder.Domain.Execution;
using TestBuilder.Domain.Steps;
using TestBuilder.ViewModels.StepVM;

namespace TestBuilder.Services;

public sealed record ReportPreviewTarget(string Title, string TestType, bool IncludeVariables,
    string Delivery, bool Rtl, string SerialVariable)
{
    public override string ToString() => Title;
}

// A read-only inventory of possible sources. Only execution determines which branches contribute.
internal sealed class ReportPreviewSources
{
    internal List<TestReportEntry> Entries { get; } = [];
    internal List<(string Path, BuildTestReportNodeViewModel Node)> Builders { get; } = [];
    internal List<SendTestReportNodeViewModel> Senders { get; } = [];

    internal ReportPreviewTarget[] Targets(RtlReportSettings? rtl)
    {
        var targets = new List<ReportPreviewTarget>();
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
                var title = $"{path} · {key}";
                if (formats.Length > 1) title += isRtl ? " · RTL" : " · текст";
                targets.Add(new ReportPreviewTarget(title,
                    string.IsNullOrWhiteSpace(build.TestType) ? "production" : build.TestType.Trim(),
                    build.IncludeAllVariables, delivery, isRtl,
                    string.IsNullOrWhiteSpace(build.SerialVariableName) ? "SerialNumber" : build.SerialVariableName.Trim()));
            }
        }
        var buildKeys = Builders.Select(build => ReportKey(build.Node.ReportVariableName)).ToHashSet(StringComparer.Ordinal);
        foreach (var (key, isRtl) in Senders.Select(send =>
            (ReportKey(send.ReportVariableName), RtlTestReport.IsEndpoint(send.Endpoint))).Distinct())
        {
            if (buildKeys.Contains(key)) continue;
            targets.Add(new ReportPreviewTarget($"Отправка · {key}", "Источник отчёта не определён", false,
                $"В профиле нет ноды формирования отчёта для переменной «{key}». Содержимое этой переменной определяется при выполнении.",
                isRtl, "SerialNumber"));
        }
        if (targets.Count == 0)
            targets.Add(new ReportPreviewTarget("Поля профиля", "Задаётся в ноде формирования", false,
                "В профиле нет нод формирования и отправки отчёта.", rtl != null, "SerialNumber"));
        return targets.ToArray();
    }

    private static string ReportKey(string? value) => string.IsNullOrWhiteSpace(value) ? "TestReportText" : value.Trim();
}
