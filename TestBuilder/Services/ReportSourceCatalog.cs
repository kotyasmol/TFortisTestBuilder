using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TestBuilder.Domain.Execution;
using TestBuilder.Domain.Steps;
using TestBuilder.ViewModels.Graphs;
using TestBuilder.ViewModels.NodifyVM;
using TestBuilder.ViewModels.StepVM;

namespace TestBuilder.Services;

internal static class ReportSourceCatalog
{
    internal static bool UsesAllVariables(GraphWorkspaceViewModel root)
    {
        var visited = new HashSet<GraphWorkspaceViewModel>();
        var foundReport = false;
        return Visit(root) && foundReport;

        bool Visit(GraphWorkspaceViewModel graph)
        {
            if (!visited.Add(graph)) return true;
            foreach (var node in graph.Nodes)
            {
                if (node is BuildTestReportNodeViewModel report)
                {
                    foundReport = true;
                    if (!report.IncludeAllVariables) return false;
                }
                if (node is ICompositeNodeViewModel composite && !Visit(composite.BodyGraph))
                    return false;
            }
            return true;
        }
    }

    public static IReadOnlyList<string> Collect(GraphWorkspaceViewModel root, ReportSourceKind source,
        IEnumerable<string>? observedNames = null, ReportPreviewSources? preview = null)
    {
        if (source == ReportSourceKind.TestType) return Array.Empty<string>();

        var entries = new HashSet<string>(StringComparer.Ordinal);
        var variables = new HashSet<string>(StringComparer.Ordinal);
        var statuses = new HashSet<string>(StringComparer.Ordinal);
        var reportOutputs = new HashSet<string>(StringComparer.Ordinal);
        var path = new HashSet<GraphWorkspaceViewModel>();
        var dataTestAddresses = new HashSet<string>(StringComparer.Ordinal);
        var hasSelftest = false;

        void Visit(GraphWorkspaceViewModel graph, IReadOnlyList<byte> slaves, string graphPath)
        {
            if (!path.Add(graph)) return;
            foreach (var node in graph.Nodes)
            {
                if (preview != null && node is SubtestNodeViewModel { IsEnabled: false }) continue;
                switch (node)
                {
                    case SubtestNodeViewModel subtest:
                        AddEntry(subtest.Name, $"Итог подтеста · {graphPath}");
                        break;
                    case CheckRegisterRangeNodeViewModel register:
                        AddEntry(register.ReportName, $"{graphPath} · регистр {register.Address}, допуск {register.Min}…{register.Max}");
                        if (register.UseCurrentSlaveId && register.Address is 1402 or 1403)
                            foreach (var slave in slaves)
                                AddEntry($"напряжение PoE {(register.Address == 1402 ? "A" : "B")}, устройство {slave}", graphPath);
                        Capture(register.ResultVariableName, register.UseCurrentSlaveId ? slaves : new[] { register.SlaveId });
                        break;
                    case CheckVariableEqualityNodeViewModel equality:
                        Capture(equality.ResultVariableName, slaves);
                        break;
                    case CompareVariablesNodeViewModel comparison:
                        Capture(comparison.ResultVariableName, slaves);
                        break;
                    case CheckLedColorNodeViewModel led:
                        AddEntry("Цвет " + led.OutputPrefix, graphPath);
                        AddStatus(led.OutputPrefix + ".Passed");
                        variables.Add(led.OutputPrefix + ".Values");
                        break;
                    case WaitVariableUntilNodeViewModel wait:
                        hasSelftest |= string.Equals(wait.PollAction, "SelftestSnapshot", StringComparison.OrdinalIgnoreCase);
                        AddEntry(wait.ReportName, $"Ожидание значения · {graphPath}");
                        Capture(wait.ResultVariableName, slaves);
                        break;
                    case RunDataTestNodeViewModel dataTest:
                        AddDataTest(dataTest, graphPath);
                        break;
                    case SendTestReportNodeViewModel send:
                        preview?.Senders.Add(send);
                        break;
                    case BuildTestReportNodeViewModel build:
                        preview?.Builders.Add(($"{graphPath} / {build.DisplayTitle}", build));
                        reportOutputs.Add(string.IsNullOrWhiteSpace(build.ReportVariableName)
                            ? "TestReportText" : build.ReportVariableName.Trim());
                        break;
                    case SelfTestCheckNodeViewModel { IsReadingField: false }:
                        hasSelftest = true;
                        break;
                    case ReadHttpVariableNodeViewModel read:
                        variables.Add(read.OutputVariableName);
                        if (read.ResponseType == HttpResponseValueType.Boolean)
                            statuses.Add(read.OutputVariableName);
                        break;
                    case PrintLabelNodeViewModel:
                        AddEntry("Печать этикеток", graphPath);
                        AddStatus("PrintLabel.Success");
                        break;
                    case SetProMacNodeViewModel or SetPswMacNodeViewModel:
                        AddStatus("SetMac.Success");
                        break;
                }

                if (node is ForEachSlaveNodeViewModel { RepeatOnSameSlave: false } loop)
                {
                    Visit(loop.BodyGraph, loop.DeviceIds, $"{graphPath} / {loop.DisplayTitle}");
                }
                else if (node is ICompositeNodeViewModel composite)
                    Visit(composite.BodyGraph, slaves, $"{graphPath} / {node.DisplayTitle}");
            }
            path.Remove(graph);
        }

        void AddEntry(string? name, string detail)
        {
            if (string.IsNullOrWhiteSpace(name)) return;
            name = name.Trim();
            entries.Add(name);
            preview?.Entries.Add(new TestReportEntry(name, true, detail));
        }

        void Capture(string prefix, IReadOnlyList<byte> slaves)
        {
            if (string.IsNullOrWhiteSpace(prefix)) return;
            prefix = prefix.Trim();
            if (!prefix.Contains("{slaveId}", StringComparison.Ordinal))
            {
                AddMeasurement(prefix);
                return;
            }
            foreach (var slave in slaves)
                AddMeasurement(prefix.Replace("{slaveId}", slave.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal));
        }

        void AddMeasurement(string prefix)
        {
            variables.Add(prefix + ".Value");
            AddStatus(prefix + ".Passed");
        }

        void AddStatus(string key)
        {
            variables.Add(key);
            statuses.Add(key);
        }

        void AddDataTest(RunDataTestNodeViewModel node, string graphPath)
        {
            var prefix = string.IsNullOrWhiteSpace(node.OutputVariableName) ? "DataTest" : node.OutputVariableName.Trim();
            AddStatus(prefix + ".Passed");
            if (string.IsNullOrWhiteSpace(node.PortsText)) return; // A newly added draft may not have its pairs yet.
            DataTestPortConfig[] ports;
            try { ports = node.ParsePorts().ToArray(); }
            catch (InvalidOperationException) { return; } // A profile may be open for repair.

            foreach (var port in ports) { dataTestAddresses.Add(port.InIp); dataTestAddresses.Add(port.OutIp); }
            for (var i = 0; i < ports.Length; i++)
            {
                AddEntry("Передача данных " + ports[i].Name, graphPath);
                var port = prefix + ".Port" + i.ToString(CultureInfo.InvariantCulture);
                AddStatus(port + ".Passed");
                variables.Add(port + ".ActualTxMbps");
                variables.Add(port + ".ActualRxMbps");
                variables.Add(port + ".LossPercent");
            }
        }

        Visit(root, Array.Empty<byte>(), root.Title);
        if (hasSelftest)
        {
            const string selftest = "При наличии на тестовой странице";
            foreach (var name in ProductionReportFields.SourceNames) AddEntry(name, selftest);
            // Retain the legacy suggestions when no port plan is present,
            // and expose all ports represented by the profile's DataTest pairs.
            for (var i = 0; i < Math.Max(10, dataTestAddresses.Count); i++)
            {
                AddEntry($"link_{i}", selftest);
                AddEntry($"poe_a_st_{i}", selftest);
                AddEntry($"poe_a_v_{i}", selftest);
                AddEntry($"poe_a_c_{i}", selftest);
                AddEntry($"присутствие SFP{i + 1}", selftest);
            }
        }

        if (observedNames != null && source == ReportSourceKind.Variable)
            variables.UnionWith(observedNames);
        foreach (var field in root.ReportTemplate?.Fields ?? Array.Empty<ReportField>())
        {
            if (field.Source == ReportSourceKind.Entry) entries.Add(field.Key);
            if (field.Source == ReportSourceKind.Variable)
            {
                variables.Add(field.Key);
                if (field.Format is ReportValueFormat.BooleanText or ReportValueFormat.BooleanNumber)
                    statuses.Add(field.Key);
            }
            if (field.Source == ReportSourceKind.AllPassed)
                statuses.UnionWith(field.Key.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
            statuses.Add(field.StatusKey);
        }

        var options = source switch
        {
            ReportSourceKind.Entry => entries,
            ReportSourceKind.AllPassed => statuses,
            _ => variables
        };
        return options.Where(key => source == ReportSourceKind.Entry
                ? !string.IsNullOrWhiteSpace(key)
                : ReportTemplate.CanSelectVariable(key) && !reportOutputs.Contains(key))
            .OrderBy(key => key, StringComparer.CurrentCulture).ToArray();
    }
}
