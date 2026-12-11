using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TestBuilder.Services;
using TestBuilder.ViewModels.StepVM;
using TestBuilder.ViewModels.NodifyVM;

namespace TestBuilder.ViewModels;

public partial class TestViewModel
{
    internal SubtestLibrary Library { get; set; } = SubtestLibrary.Default;
    internal bool IsSubtestDraft { get; init; }
    public bool ShowSubtestCreation => !IsSubtestDraft && !IsTraining;
    public bool ShowSaveNestedGraph => !IsTraining && (CurrentComposite != null || IsActionGraphEditor && !IsSubtestDraft);
    [ObservableProperty] private bool isSubtestLibraryOpen = true;
    [ObservableProperty] private IReadOnlyList<SubtestFolder> subtestFolders = Array.Empty<SubtestFolder>();
    internal IEnumerable<SubtestTemplate> ReadySubtests => SubtestFolders.SelectMany(folder => folder.Templates);
    [ObservableProperty] private string subtestMessage = "";

    [RelayCommand]
    private void ToggleSubtests()
    {
        IsSubtestLibraryOpen = !IsSubtestLibraryOpen;
        if (IsSubtestLibraryOpen) RefreshSubtests();
    }

    [RelayCommand]
    internal void RefreshSubtests()
    {
        if (IsTraining) return;
        SubtestFolders = Library.Load(out var message);
        SubtestMessage = message;
    }

    internal CompositeNodeViewModel? CurrentComposite =>
        _graphStack.TryPeek(out var parent)
            ? parent.Nodes.OfType<CompositeNodeViewModel>().FirstOrDefault(n => n.BodyGraph == CurrentGraph)
            : null;

    internal NodeViewModel[] TemplateSelection(NodeViewModel? clicked)
    {
        if (clicked != null && !SelectedNodes.Contains(clicked))
            return Nodes.Contains(clicked) && !IsProtectedBoundaryNode(clicked) ? new[] { clicked } : Array.Empty<NodeViewModel>();
        return Nodes.Where(n => SelectedNodes.Contains(n) && !IsProtectedBoundaryNode(n)).ToArray();
    }

    internal void InsertSubtest(string dragId, Point location)
    {
        if (!CanEditGraph || IsTraining) return;
        var template = ReadySubtests.FirstOrDefault(t => t.DragId == dragId);
        if (template == null) return;
        try
        {
            var graph = GraphSerializer.ReadTemplate(template.Json);
            try
            {
                GraphCompiler.ValidateConnections(graph, RootGraph.Hardware);
                if (CurrentGraph.UsesBodyBoundaryNodes && graph.Nodes.Any(n => n is StartNodeViewModel or EndNodeViewModel))
                    throw new InvalidOperationException("В тело цикла нельзя вставить обычные старт и конец.");
                if (graph.Nodes.OfType<StartNodeViewModel>().Any() && Nodes.OfType<StartNodeViewModel>().Any())
                    throw new InvalidOperationException("В графе уже есть старт. Выберите шаблон без стартовой ноды.");
                var offset = new Vector(location.X - graph.Nodes.Min(n => n.Location.X),
                    location.Y - graph.Nodes.Min(n => n.Location.Y));
                foreach (var node in graph.Nodes) node.Location += offset;
            }
            catch { graph.DisposeNodes(); throw; }
            InsertGraphFragment(graph.Nodes.ToList(), graph.Connections.ToList());
            StatusMessage = $"Добавлен шаблон «{template.Name}».";
        }
        catch (Exception ex) { SubtestMessage = StatusMessage = ex.Message; }
    }
}
