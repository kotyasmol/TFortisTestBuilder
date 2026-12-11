using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using TestBuilder.Domain.Execution;
using TestBuilder.Domain.Steps;

namespace TestBuilder.Services;

internal sealed record ReportPayloadSnapshot(DateTime Time, string Text, string? Json)
{
    internal static ReportPayloadSnapshot Create(string report, RtlTestReport? rtl, string session)
    {
        string Mask(string text) => session.Length > 0 ? text.Replace(session, "<скрыто>", StringComparison.Ordinal) : text;
        var text = Mask(SendTestReportStep.RedactLocalReport(report));
        if (rtl == null) return new(DateTime.Now, text, null);
        var safe = rtl with
        {
            DeviceIdent = Mask(rtl.DeviceIdent), DeviceSerial = rtl.DeviceSerial == null ? null : Mask(rtl.DeviceSerial),
            StandName = Mask(rtl.StandName),
            SubTests = rtl.SubTests.Select(entry => entry with { Name = Mask(entry.Name),
                Value = string.Equals(entry.Name, "session", StringComparison.OrdinalIgnoreCase) ? "<скрыто>" : Mask(entry.Value) }).ToArray()
        };
        return new(DateTime.Now, text, ReportPayloadPreview.Format(JsonNode.Parse(safe.Serialize("<скрыто>"))!));
    }
}

internal static class ReportPayloadPreview
{
    private static readonly JsonSerializerOptions Display = new(JsonSerializerOptions.Default)
        { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    internal static string Format(JsonNode node) => node.ToJsonString(Display);

    internal static string Plan(ReportPreviewTarget target, RtlReportSettings? rtl, IReadOnlyList<TestReportEntry> rows,
        Func<TestReportEntry, string> plannedValue)
    {
        if (target.Builder == null) return target.Delivery;
        var stand = string.IsNullOrWhiteSpace(AppSettings.Instance.StandId) ? "‹укажите стенд в настройках›" : AppSettings.Instance.StandId;
        var serial = $"‹{target.SerialVariable}›";
        if (!target.Rtl)
        {
            var text = new StringBuilder().AppendLine("test_result=true=‹0 или 1›")
                .AppendLine("stand_id=true=" + ReportField.SanitizeWireText(stand)).AppendLine("serial_num=true=" + serial);
            if (!string.IsNullOrEmpty(App.StartupSessionId)) text.AppendLine("session=true=<скрыто>");
            foreach (var row in rows)
                text.AppendLine(row.Name == ReportField.TestTypeLabel
                    ? $"{row.Name}=true={ReportField.SanitizeWireText(target.TestType)}"
                    : $"{ReportField.SanitizeWireText(row.Name)}=‹результат›={ReportField.SanitizeWireText(plannedValue(row))}");
            return text.ToString();
        }
        if (rtl == null) return "Для JSON RTL укажите параметры отчёта в справочнике изделия.";
        var example = new RtlTestReport("", rtl.DeviceType, $"‹{rtl.DeviceIdentifierVariable}›", serial,
            stand, default, false, false, false, rows);
        var json = JsonNode.Parse(example.Serialize("<скрыто>"))!;
        var result = json["result"]!;
        if (rtl.AssignSerialOnReport) result["deviceSerial"] = $"‹{target.SerialVariable} или null при выдаче номера сервером›";
        if (target.Cleanup)
        {
            result["deviceSerial"] = $"‹{target.SerialVariable} или null при отказе до выдачи номера›";
            result["deviceIdent"] = $"‹{rtl.DeviceIdentifierVariable} или {rtl.FailureDeviceIdentifier ?? "идентификатор отказа"}›";
        }
        result["testTime"] = "‹время формирования, UTC›";
        if (!target.Cleanup) result["isFull"] = "‹полнота прогона›";
        result["isSuccess"] = "‹итог проверки›";
        foreach (var (row, field) in result["subTests"]!.AsArray().Zip(rows))
        {
            if (row!["name"]!.GetValue<string>() == ReportField.TestTypeLabel) continue;
            row["isSuccess"] = "‹результат›";
            row["additionalInfo"] = plannedValue(field);
        }
        return Format(json);
    }
}
