using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.Input;
using TestBuilder.Services;
using TestBuilder.Services.Graph;
using TestBuilder.ViewModels.NodifyVM;
using TestBuilder.ViewModels.StepVM;

namespace TestBuilder.ViewModels;

public partial class TestViewModel
{
    [RelayCommand]
    private void MigrateLegacyNode(LegacyNodeViewModel? legacy)
    {
        if (!CanEditGraph || legacy?.Migration.CreateReplacement is not { } create) return;
        var graph = CurrentGraph;
        var index = graph.Nodes.IndexOf(legacy);
        if (index < 0) return;

        var replacement = create(legacy.Source);
        replacement.Location = legacy.Location;
        replacement.CustomName = legacy.CustomName;
        replacement.OperatorName = legacy.OperatorName;
        replacement.BoardElements = legacy.BoardElements;
        replacement.ExcludedReportEntries = legacy.ExcludedReportEntries.ToArray();
        replacement.LoopFields = legacy.LoopFields.ToArray();
        replacement.ColorSelection = legacy.ColorSelection;
        replacement.RunOnlyOnFirstRun = legacy.RunOnlyOnFirstRun;

        var edges = new List<(int Index, ConnectionViewModel Before, ConnectorViewModel Source, ConnectorViewModel Target)>();
        for (var edgeIndex = 0; edgeIndex < graph.Connections.Count; edgeIndex++)
        {
            var edge = graph.Connections[edgeIndex];
            var changesSource = ReferenceEquals(edge.Source.Parent, legacy);
            var changesTarget = ReferenceEquals(edge.Target.Parent, legacy);
            if (!changesSource && !changesTarget && !ReferenceEquals(edge.RecoversFailureOf, legacy)) continue;

            var source = changesSource ? FindMigrationPort(replacement.Output, edge.Source.Title) : edge.Source;
            var target = changesTarget ? FindMigrationPort(replacement.Input, edge.Target.Title) : edge.Target;
            if (source == null || target == null)
            {
                var name = source == null ? edge.Source.Title : edge.Target.Title;
                StatusMessage = $"Перенос остановлен. У новой ноды нет соответствия для соединения «{name}».";
                replacement.Dispose();
                return;
            }
            edges.Add((edgeIndex, edge, source, target));
        }

        if (edges.GroupBy(edge => (edge.Source, edge.Target)).Any(group => group.Count() > 1))
        {
            StatusMessage = "После переноса возникнут повторяющиеся связи. Проверьте подключения старой ноды.";
            replacement.Dispose();
            return;
        }

        GraphSerializer.PreserveNodeIdentity(legacy, replacement);
        var replacements = edges.Select(edge =>
        {
            var connection = new ConnectionViewModel(edge.Source, edge.Target)
            {
                RecoversFailureOf = ReferenceEquals(edge.Before.RecoversFailureOf, legacy) ? replacement : edge.Before.RecoversFailureOf
            };
            GraphSerializer.PreserveConnectionMetadata(edge.Before, connection);
            return (edge.Index, edge.Before, After: connection);
        }).ToArray();
        try
        {
            var resultingNodes = graph.Nodes.Select(node => ReferenceEquals(node, legacy) ? replacement : node).ToArray();
            var resultingConnections = graph.Connections.Except(replacements.Select(edge => edge.Before))
                .Concat(replacements.Select(edge => edge.After)).ToArray();
            BranchRecoveryValidation.Validate(resultingNodes, resultingConnections);
        }
        catch (InvalidOperationException ex)
        {
            ResetConnectorsState(graph);
            replacement.Dispose();
            StatusMessage = $"Перенос остановлен. {ex.Message}";
            return;
        }

        void SetNode(NodeViewModel from, NodeViewModel to, bool forward)
        {
            PendingConnection.Reset();
            SelectedConnection = null;
            graph.Nodes[index] = to;
            foreach (var edge in replacements)
                graph.Connections[edge.Index] = forward ? edge.After : edge.Before;
            if (graph.SelectedNodes.Remove(from)) graph.SelectedNodes.Add(to);
            ResetConnectorsState(graph);
        }

        _history.Execute(graph, new ProfileMetadataCommand(
            () => SetNode(legacy, replacement, true),
            () => SetNode(replacement, legacy, false)));
        StatusMessage = replacement.HasMissingMigrationSettings
            ? replacement.MigrationSettingsMessage
            : $"Параметры перенесены в «{replacement.DisplayTitle}».";
    }

    private static ConnectorViewModel? FindMigrationPort(IEnumerable<ConnectorViewModel> ports, string title)
    {
        static string Normalize(string name) => name switch
        {
            "In" or "Input" or "Вход" => "In",
            "True" or "Success" or "Да" or "Успех" => "True",
            "False" or "Error" or "Нет" or "Ошибка" => "False",
            _ => name
        };
        var normalized = Normalize(title);
        return ports.FirstOrDefault(port => Normalize(port.Title) == normalized);
    }
}
