using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using TestBuilder.Domain.Modbus;
using TestBuilder.Services;
using TestBuilder.Services.Modbus;
using TestBuilder.ViewModels;
using TestBuilder.ViewModels.StepVM;
using TestBuilder.ViewModels.NodifyVM;
using TestBuilder.Views.TestViews;

namespace TestBuilder.Views;

public partial class SubtestEditorView : WorkspacePage
{
    private readonly Func<string, Task<string>> _save;
    private readonly TestViewModel _owner;

    private SubtestEditorView(TestViewModel owner, string title, string suggestedName, string hint,
        Func<string, Task<string>> save) : this(owner, save)
    {
        Title = title;
        MaxWidth = 850;
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        NameInput.Text = suggestedName;
        DescriptionInput.IsVisible = DescriptionLabel.IsVisible = false;
        Grid.SetColumnSpan(NameInput, 2);
        Body.Content = new TextBlock { Text = hint, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    }

    private SubtestEditorView(TestViewModel owner, Func<string, Task<string>>? save = null)
    {
        InitializeComponent();
        _owner = owner;
        Opened += (_, _) => { NameInput.Focus(); NameInput.SelectAll(); };
        Closing += (_, args) => args.Cancel = !SaveButton.IsEnabled;
        if (save != null) { _save = save; return; }

        var bus = new ModbusService();
        var draft = new TestViewModel(bus, new SlaveManager(bus))
        {
            IsActionGraphEditor = true, IsSubtestDraft = true, Library = owner.Library,
            ConfirmClearGraphAsync = () => new ClearGraphConfirmationView().ShowAsync<bool>(this)
        };
        draft.RootGraph.Hardware = owner.RootGraph.Hardware;
        draft.RootGraph.Title = "Новый шаблон";
        draft.RootGraph.IsBodyGraph = true;
        draft.Nodes.Add(new StartNodeViewModel { Location = new Point(80, 100) });
        draft.Nodes.Add(new EndNodeViewModel { Location = new Point(920, 100) });
        draft.ResetToRootGraph();
        var editor = new GraphEditorView { DataContext = draft };
        Body.Content = editor;
        _save = name =>
        {
            if (!draft.CheckEditorInputs()) throw new InvalidOperationException(draft.StatusMessage);
            var starts = draft.RootGraph.Nodes.OfType<StartNodeViewModel>().ToArray();
            if (starts.Length != 1) throw new InvalidOperationException("В графе нужен один старт.");
            var start = starts[0];
            if (!GraphCompiler.GetRunNodes(draft.RootGraph, start, false).OfType<EndNodeViewModel>().Any())
                throw new InvalidOperationException("Соедините шаги от старта до конца.");
            return owner.Library.AddAsync(GraphSerializer.SerializeSubtest(name, draft.RootGraph, DescriptionInput.Text?.Trim() ?? ""));
        };
        Closed += (_, _) => { editor.Dispose(); draft.Dispose(); bus.Dispose(); };
    }

    internal static Task OpenAsync(Control host, TestViewModel owner, CompositeNodeViewModel? source = null, bool saveAction = false)
    {
        if (!owner.CanEditGraph || owner.IsTraining || !owner.CheckEditorInputs()) return Task.CompletedTask;
        if (source == null && !(saveAction ? owner.ShowSaveNestedGraph : owner.ShowSubtestCreation)) return Task.CompletedTask;
        var page = source == null && !saveAction ? new SubtestEditorView(owner) :
            new SubtestEditorView(owner, "Сохранить как шаблон", source?.DisplayTitle ?? owner.RootGraph.Title,
                "В библиотеку попадёт копия со всеми вложенными нодами и связями.",
                name => owner.Library.AddAsync(source != null ? GraphSerializer.SerializeSubtest(name, source)
                    : GraphSerializer.SerializeSubtest(name, owner.RootGraph, "")));
        return page.ShowTemplateAsync(host);
    }

    internal static Task SaveSelectionAsync(Control host, TestViewModel owner, NodeViewModel[] selection)
    {
        if (!owner.CanEditGraph || owner.IsTraining || selection.Length == 0 || !owner.CheckEditorInputs())
            return Task.CompletedTask;
        var graph = owner.CurrentGraph;
        var page = new SubtestEditorView(owner, "Создать шаблон из выделения",
            selection.Length == 1 ? selection[0].DisplayTitle : "",
            $"Выбрано нод — {selection.Length}. Сохранятся связи между ними, расположение и вложенные графы.",
            name => owner.Library.AddAsync(GraphSerializer.SerializeSelection(name, graph, selection)));
        return page.ShowTemplateAsync(host);
    }

    internal static Task RenameAsync(Control host, TestViewModel owner, SubtestTemplate template)
    {
        if (!owner.CanEditGraph || owner.IsTraining || !owner.ReadySubtests.Contains(template)) return Task.CompletedTask;
        var page = new SubtestEditorView(owner, "Переименовать шаблон", template.Name,
            template.AliasPath == null ? "Изменятся название в библиотеке и имя файла. Ноды в профилях останутся прежними."
                : "Новое название сохранится для вас и попадёт в экспортируемый JSON. Исходный файл останется прежним.",
            async name => { await owner.Library.RenameAsync(template, name); return name; });
        page.SaveButton.Content = "Переименовать";
        return page.ShowTemplateAsync(host, rename: true);
    }

    private async Task ShowTemplateAsync(Control host, bool rename = false)
    {
        var result = await ShowAsync<string?>(host);
        if (result == null) return;
        _owner.IsPaletteCollapsed = false;
        _owner.IsSubtestLibraryOpen = true;
        _owner.RefreshSubtests();
        _owner.StatusMessage = rename ? $"Название шаблона — «{result}»." : $"Шаблон сохранён в «Мои шаблоны». Файл — {result}";
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close();

    private async void OnSave(object? sender, RoutedEventArgs e)
    {
        if (!SaveButton.IsEnabled || !_owner.CanEditGraph) return;
        SaveButton.IsEnabled = CancelButton.IsEnabled = false;
        string result;
        try
        {
            var name = NameInput.Text?.Trim() ?? "";
            if (name.Length == 0) throw new InvalidOperationException("Введите название шаблона.");
            result = await _save(name);
        }
        catch (Exception ex) { ErrorText.Text = ex.Message; return; }
        finally { SaveButton.IsEnabled = CancelButton.IsEnabled = true; }
        Close(result);
    }
}
