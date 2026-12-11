using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using TestBuilder.Services;
using TestBuilder.ViewModels;
using TestBuilder.ViewModels.NodifyVM;

namespace TestBuilder.Views.TestViews;

public partial class NodePaletteView : UserControl
{
    private bool _leftButtonPressed;

    public NodePaletteView()
    {
        InitializeComponent();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is TestViewModel { IsTraining: false, IsSubtestLibraryOpen: true, SubtestFolders.Count: 0 } vm)
            vm.RefreshSubtests();
    }

    public void OnNodePressed(object? sender, PointerPressedEventArgs e)
    {
        _leftButtonPressed =
            e.GetCurrentPoint(this).Properties.PointerUpdateKind == PointerUpdateKind.LeftButtonPressed;
    }

    public void OnNodeDrag(object? sender, PointerEventArgs e)
    {
        if (!_leftButtonPressed)
            return;

        if (sender is not Control control)
            return;

        var data = new DataObject();
        if (control.DataContext is SubtestTemplate template)
            data.Set("SubtestTemplate", template.DragId);
        else if (control.DataContext is NodeViewModel vm)
            data.Set("NodeType", vm.Title);
        else return;

        DragDrop.DoDragDrop(e, data, DragDropEffects.Copy);

        _leftButtonPressed = false;
    }

    public void OnNodeExited(object? sender, PointerEventArgs e)
    {
        _leftButtonPressed = false;
    }

    private async void OnNewSubtest(object? sender, RoutedEventArgs e)
    {
        if (DataContext is TestViewModel vm) await SubtestEditorView.OpenAsync(this, vm);
    }

    private async void OnSaveNestedGraph(object? sender, RoutedEventArgs e)
    {
        if (DataContext is TestViewModel { ShowSaveNestedGraph: true } vm)
            await SubtestEditorView.OpenAsync(this, vm, vm.CurrentComposite, saveAction: vm.CurrentComposite == null);
    }

    internal Func<DirectoryInfo, Task<bool>>? OpenDirectoryAsync { get; set; }

    private async void OnOpenSubtestFolder(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: SubtestFolder folder } ||
            DataContext is not TestViewModel { CanEditGraph: true, IsTraining: false } vm ||
            TopLevel.GetTopLevel(this) is not { } host) return;
        try
        {
            var directory = Directory.CreateDirectory(folder.DirectoryPath);
            var opened = OpenDirectoryAsync != null ? await OpenDirectoryAsync(directory)
                : await host.Launcher.LaunchDirectoryInfoAsync(directory);
            if (!opened) vm.SubtestMessage = $"Откройте папку вручную — {folder.DirectoryPath}";
        }
        catch (Exception ex) { vm.SubtestMessage = ex.Message; }
    }

    private static readonly FilePickerFileType Json = new("Шаблон графа JSON") { Patterns = new[] { "*.json" } };

    private async void OnImport(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not TestViewModel { CanEditGraph: true, IsTraining: false } vm ||
            TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage) return;
        try
        {
            var file = (await storage.OpenFilePickerAsync(new FilePickerOpenOptions
                { Title = "Импорт шаблона графа", FileTypeFilter = new[] { Json } })).FirstOrDefault();
            if (file == null || !vm.CanEditGraph) return;
            await using var stream = await file.OpenReadAsync();
            using var reader = new StreamReader(stream);
            var json = await reader.ReadToEndAsync();
            if (!vm.CanEditGraph) return;
            await vm.Library.AddAsync(json);
            vm.RefreshSubtests();
        }
        catch (Exception ex) { vm.SubtestMessage = ex.Message; }
    }

    private async void OnRenameTemplate(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: SubtestTemplate template } && DataContext is TestViewModel vm)
            await SubtestEditorView.RenameAsync(this, vm, template);
    }

    private async void OnExport(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: SubtestTemplate template } ||
            DataContext is not TestViewModel { CanEditGraph: true, IsTraining: false } vm ||
            TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage) return;
        try
        {
            var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Экспорт шаблона графа", DefaultExtension = "json", FileTypeChoices = new[] { Json },
                SuggestedFileName = ProfileFileStorage.DisplayPath("", template.Name), ShowOverwritePrompt = true
            });
            if (file == null) return;
            await using var stream = await file.OpenWriteAsync();
            if (stream.CanSeek) stream.SetLength(0);
            await using var writer = new StreamWriter(stream);
            await writer.WriteAsync(template.Json);
        }
        catch (Exception ex) { vm.SubtestMessage = ex.Message; }
    }
}
