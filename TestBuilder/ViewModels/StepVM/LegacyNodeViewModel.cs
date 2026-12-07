using System.Linq;
using Avalonia.Media;
using TestBuilder.Serialization;
using TestBuilder.Services;
using TestBuilder.Services.Graph;
using TestBuilder.ViewModels.NodifyVM;

namespace TestBuilder.ViewModels.StepVM;

public sealed class LegacyNodeViewModel : NodeViewModel
{
    internal LegacyNodeViewModel(NodeDto source, string type, NodeMigration migration)
    {
        Source = source;
        Migration = migration;
        Title = type;
    }

    internal NodeDto Source { get; }
    internal NodeMigration Migration { get; }
    public string Changes => Migration.Changes;
    public string OriginalParameters => GraphSerializer.DescribeLegacyParameters(Source);
    public bool CanMigrate => Migration.CreateReplacement != null;
    public string ReplacementCaption => $"Перенести в «{Migration.ReplacementName}»";
    public IBrush MigrationBrush { get; } = new SolidColorBrush(Color.Parse("#F59E0B"));
    public IBrush MigrationHeaderTextBrush { get; } = new SolidColorBrush(Color.Parse("#301B00"));

    internal ConnectorViewModel EnsureConnector(string title, bool input)
    {
        var ports = input ? Input : Output;
        var existing = ports.FirstOrDefault(port => port.Title == title);
        if (existing != null) return existing;
        var connector = new ConnectorViewModel { Title = title };
        if (input) AddInput(connector);
        else AddOutput(connector);
        return connector;
    }

    public override NodeViewModel Clone()
    {
        var result = new LegacyNodeViewModel(Source, Title, Migration);
        foreach (var port in Input) result.EnsureConnector(port.Title, true);
        foreach (var port in Output) result.EnsureConnector(port.Title, false);
        return result;
    }
}
