using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using TestBuilder.Domain.Execution;
using TestBuilder.Services;
using Avalonia.Input;
using TestBuilder.ViewModels;

namespace TestBuilder.Views;

internal sealed record ReportTemplateEditResult(ReportTemplate? Template, ReportExclusionEdit[] Exclusions, ReportLocation? Location);

public partial class ReportTemplateView : WorkspacePage
{
    public ReportTemplateView() : this(new ReportTemplateEditorViewModel(null)) { }

    public ReportTemplateView(ReportTemplateEditorViewModel draft)
    {
        InitializeComponent();
        DataContext = draft;
        if (draft.UseTemplate) DetailsTabs.SelectedItem = ServerPreviewTab;
    }

    private ReportTemplateEditorViewModel Draft => (ReportTemplateEditorViewModel)DataContext!;

    private void OnSelectField(object? sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded && Draft.SelectedRow != null) DetailsTabs.SelectedItem = FieldSettingsTab;
    }

    private void OnTapField(object? sender, Avalonia.Input.TappedEventArgs e)
    {
        if (Draft.SelectedRow != null) DetailsTabs.SelectedItem = FieldSettingsTab;
    }

    private void OnToggleTemplate(object? sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { IsChecked: true }) DetailsTabs.SelectedItem = VariablesTab;
    }

    private void OnIncludeVisibleVariables(object? sender, RoutedEventArgs e) => Draft.SetVisibleVariablesIncluded(true);
    private void OnExcludeVisibleVariables(object? sender, RoutedEventArgs e) => Draft.SetVisibleVariablesIncluded(false);

    private void OnAddRow(object? sender, RoutedEventArgs e)
    {
        Draft.AddRow();
        ScrollToSelection();
    }

    private void OnAddTestType(object? sender, RoutedEventArgs e)
    {
        Draft.AddTestType();
        ScrollToSelection();
    }

    private void OnDeleteRow(object? sender, RoutedEventArgs e) => Draft.DeleteSelected();

    private void OnMoveUp(object? sender, RoutedEventArgs e)
    {
        Draft.MoveSelected(-1);
        ScrollToSelection();
    }

    private void OnMoveDown(object? sender, RoutedEventArgs e)
    {
        Draft.MoveSelected(1);
        ScrollToSelection();
    }

    private void ScrollToSelection()
    {
        if (Draft.SelectedRow is { } row) FieldList.ScrollIntoView(row);
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close();

    private void OnPreviewContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not Control { DataContext: ReportPreviewLine line } control) return;
        var menu = new ContextMenu();
        foreach (var location in line.Locations)
        {
            var item = new MenuItem { Header = line.Locations.Count == 1
                ? "Применить и перейти к ноде" : $"Применить и перейти · {location.Path}" };
            item.Click += (_, _) => Apply(location);
            menu.Items.Add(item);
        }
        if (line.Locations.Count == 0) menu.Items.Add(new MenuItem { Header = "Источник определяется при выполнении", IsEnabled = false });
        control.ContextMenu = menu;
        menu.Closed += (_, _) => { if (control.ContextMenu == menu) control.ContextMenu = null; };
        menu.Open(control);
        e.Handled = true;
    }

    private void OnApply(object? sender, RoutedEventArgs e) => Apply(null);

    private void Apply(ReportLocation? location)
    {
        try { Close(new ReportTemplateEditResult(Draft.BuildResult(), Draft.ExclusionEdits, location)); }
        catch (InvalidOperationException error) { Draft.Error = error.Message; }
    }
}
