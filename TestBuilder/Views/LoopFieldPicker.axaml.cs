using System;
using System.Linq;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Interactivity;
using Avalonia.Media;
using TestBuilder.ViewModels.NodifyVM;
using TestBuilder.ViewModels.StepVM;

namespace TestBuilder.Views;

public partial class LoopFieldPicker : UserControl
{
    public LoopFieldPicker()
    {
        InitializeComponent();
        ((Flyout)Trigger.Flyout!).Opening += (_, _) =>
        {
            if (DataContext is not NodeViewModel node || Parent is not Panel body) return;
            Fields.Children.Clear();
            Options.Children.Clear();
            if (node is LabelNodeViewModel) Add(Fields, "Text", "Текст заметки");
            else Collect(body);
            foreach (var (key, caption) in LoopField.Options)
                if (key != nameof(NodeViewModel.OperatorName) || node.CanSetOperatorName)
                    Add(Options, key, caption);
            FieldScroll.Offset = default;
        };
    }

    // Read the editors once their labels and conditional sections have resolved.
    // Stop at each marked row so a register picker counts only once.
    private void Collect(Panel panel, bool visible = true)
    {
        TextBlock? previous = null;
        foreach (var row in panel.Children)
        {
            var active = visible && row.IsVisible;
            if (LoopField.GetKey(row) is { } key)
            {
                var caption = key switch
                {
                    "Address" => "Адрес регистра",
                    "Milliseconds" => "Задержка, мс",
                    "SelectedSlaveIds" => "Устройства цикла",
                    "RegisterRows" => "Регистры",
                    "SelectedPrintFormat" => "Формат печати старого профиля",
                    "ReadAttempts" => "Число попыток",
                    "ReadIntervalMs" => "Пауза между чтениями, мс",
                    "ReportName" when row is TextBox => "Название измерения в отчёте",
                    _ => LoopField.StandaloneCaption(key) ?? (row switch
                    {
                        Grid grid => grid.Children.OfType<TextBlock>().FirstOrDefault()?.Text,
                        ContentControl { Content: TextBlock label } => label.Text,
                        ContentControl { Content: string label } => label,
                        _ => previous != null && LoopField.GetFor(previous) == key ? previous.Text : null
                    })
                };
                Add(key == "RunOnlyOnFirstRun" ? Options : Fields, key, caption?.TrimEnd(':') ?? "Параметр", active);
            }
            else if (row is Expander { Content: StackPanel settings }) Collect(settings, active);
            else if (row is Grid or StackPanel) Collect((Panel)row, active);
            previous = row as TextBlock;
        }
    }

    private void Add(StackPanel section, string key, string caption, bool active = true)
    {
        var label = new TextBlock { Text = caption, TextWrapping = TextWrapping.Wrap, FontSize = 13 };
        var toggle = new CheckBox { Classes = { "loopFieldToggle" }, Tag = key, Content = label };
        AutomationProperties.SetName(toggle, caption);
        var selected = new FuncValueConverter<string[], bool>(keys => keys?.Contains(key) == true);
        Binding Selection() => new(nameof(NodeViewModel.DisplayedLoopFields), BindingMode.OneWay) { Converter = selected };
        toggle.Bind(ToggleButton.IsCheckedProperty, Selection());
        if (!active)
        {
            // A selected field must still be removable after a mode switch.
            toggle.Bind(IsVisibleProperty, Selection());
            label.Text += " (скрыто в этом режиме)";
        }
        toggle.Click += (_, _) =>
        {
            if (IsEffectivelyEnabled && DataContext is NodeViewModel node)
                node.SetLoopField(key, toggle.IsChecked == true);
        };
        section.Children.Add(toggle);
    }

    private void Clear(object? sender, RoutedEventArgs e)
    {
        if (IsEffectivelyEnabled && DataContext is NodeViewModel node) node.LoopFields = Array.Empty<string>();
    }

    private void Close(object? sender, RoutedEventArgs e) => Trigger.Flyout?.Hide();
}
