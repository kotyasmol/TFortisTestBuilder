using System;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Layout;
using Avalonia.Media;
using Nodify;
using TestBuilder.ViewModels.NodifyVM;
using TestBuilder.ViewModels.StepVM;

namespace TestBuilder.Views;

/// <summary>Key marks one editable row. For keeps its caption or feedback with that row.</summary>
public sealed class LoopField : AvaloniaObject
{
    public static readonly AttachedProperty<string?> KeyProperty =
        AvaloniaProperty.RegisterAttached<LoopField, Control, string?>("Key");
    public static readonly AttachedProperty<string?> ForProperty =
        AvaloniaProperty.RegisterAttached<LoopField, Control, string?>("For");
    public static string? GetKey(Control c) => c.GetValue(KeyProperty);
    public static void SetKey(Control c, string? value) => c.SetValue(KeyProperty, value);
    public static string? GetFor(Control c) => c.GetValue(ForProperty);
    public static void SetFor(Control c, string? value) => c.SetValue(ForProperty, value);

    internal static void Configure(Node card, NodeViewModel node, Func<object?, Control?> build)
    {
        if (node is LegacyNodeViewModel or StartNodeViewModel or EndNodeViewModel or BodyStartNodeViewModel or BodyEndNodeViewModel)
            return;
        if (node is LabelNodeViewModel && node.IsInsideLoop && card.Content is Grid note)
        {
            card.Content = null;
            card.Content = WithToggle(note, "Text", "Текст заметки");
            return;
        }
        if (card.Content is not StackPanel body) return;
        if (node.IsInsideLoop)
        {
            Prepare(body, null);
            body.Children.Insert(0, new TextBlock
            {
                Text = "Показать на цикле ↓", HorizontalAlignment = HorizontalAlignment.Right,
                FontSize = 12, FontWeight = FontWeight.SemiBold
            });
        }
        if (node is not ForEachSlaveNodeViewModel) return;

        // Build the original editor once per selected node, without its Nodify
        // shell. This keeps converters, lists, validation and conditional sections.
        var groups = new ItemsControl
        {
            Name = "LoopParameters", Classes = { "loopParameters" },
            ItemTemplate = new FuncDataTemplate<LoopFieldGroup>((group, _) => Group(group, build))
        };
        groups.Bind(ItemsControl.ItemsSourceProperty, new Binding(nameof(ForEachSlaveNodeViewModel.LoopGroups)));
        var section = new StackPanel { Spacing = 6 };
        section.Children.Add(new TextBlock { Text = "Параметры тела", FontWeight = FontWeight.SemiBold });
        section.Children.Add(groups);
        section.Bind(Visual.IsVisibleProperty, new Binding(nameof(ForEachSlaveNodeViewModel.HasLoopGroups)));
        body.Bind(Layoutable.WidthProperty, new Binding(nameof(ForEachSlaveNodeViewModel.HasLoopGroups))
        {
            Converter = new FuncValueConverter<bool, double>(has => has ? 350 : 220)
        });
        body.Children.Insert(body.Children.Count - 1, section);
    }

    private static Control Group(LoopFieldGroup group, Func<object?, Control?> build)
    {
        var node = group.Node;
        var fields = new StackPanel { Spacing = 6, DataContext = node };
        var title = new TextBlock { FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
        title.Bind(TextBlock.TextProperty, new Binding(nameof(NodeViewModel.DisplayTitle)) { StringFormat = group.Path + " · {0}" });
        fields.Children.Add(title);
        foreach (var (key, label) in Options)
            if (group.Fields.Contains(key) && (key != nameof(NodeViewModel.OperatorName) || node.CanSetOperatorName))
            {
                fields.Children.Add(new TextBlock { Text = label });
                var input = new TextBox();
                input.Bind(TextBox.TextProperty, new Binding(key, BindingMode.TwoWay));
                fields.Children.Add(input);
            }
        if (node is LabelNodeViewModel && group.Fields.Contains("Text"))
        {
            var text = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MaxHeight = 160 };
            text.Bind(TextBox.TextProperty, new Binding(nameof(LabelNodeViewModel.Text), BindingMode.TwoWay));
            fields.Children.Add(text);
        }
        else if (build(node) is Node { Content: StackPanel body } card)
        {
            card.Content = null;
            body.Margin = default;
            body.Width = double.NaN;
            Prepare(body, group.Fields);
            if (body.Children.Count > 0) fields.Children.Add(body);
        }
        var border = new Border
        {
            Margin = new Thickness(0, 0, 0, 6), Padding = new Thickness(10, 6, 0, 4),
            BorderThickness = new Thickness(3, 0, 0, 0), Child = fields,
            IsVisible = fields.Children.Count > 1
        };
        border.Bind(Border.BorderBrushProperty, new Binding(nameof(NodeViewModel.NodeColorBrush)) { Source = node });
        return border;
    }

    // Null selection decorates the body. A selection keeps only requested rows
    // and the conditional containers on their path to the source editor.
    private static void Prepare(StackPanel panel, string[]? selected)
    {
        foreach (var row in panel.Children.ToArray())
        {
            if (GetKey(row) is { } key)
            {
                if (selected != null)
                {
                    if (!selected.Contains(key)) { panel.Children.Remove(row); continue; }
                    if (StandaloneCaption(key) is { } caption && row is not (Grid or CheckBox))
                    {
                        var label = new TextBlock { Text = caption, TextWrapping = TextWrapping.Wrap };
                        label.Bind(Visual.IsVisibleProperty, new Binding(nameof(Visual.IsVisible)) { Source = row });
                        panel.Children.Insert(panel.Children.IndexOf(row), label);
                    }
                }
                else
                {
                    var index = panel.Children.IndexOf(row);
                    var previous = index > 0 ? panel.Children[index - 1] as TextBlock : null;
                    var caption = row switch
                    {
                        Grid grid => grid.Children.OfType<TextBlock>().FirstOrDefault()?.Text,
                        ContentControl { Content: TextBlock text } => text.Text,
                        ContentControl { Content: string text } => text,
                        _ => null
                    };
                    caption ??= StandaloneCaption(key) ?? (previous != null && GetFor(previous) == key ? previous.Text : null);
                    panel.Children.RemoveAt(index);
                    panel.Children.Insert(index, WithToggle(row, key, caption ?? "Параметр"));
                }
            }
            else if (row is Grid grid && grid.Children.Any(child => GetKey(child) != null))
            {
                // Several independent values share a compact row in the normal editor.
                var split = new StackPanel { Spacing = 6 };
                foreach (var field in grid.Children.Where(child => GetKey(child) != null).ToArray())
                {
                    grid.Children.Remove(field);
                    Grid.SetColumn(field, 0);
                    field.Margin = default;
                    var fieldKey = GetKey(field)!;
                    if (selected == null && StandaloneCaption(fieldKey) is { } label)
                        split.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap });
                    split.Children.Add(field);
                }
                Prepare(split, selected);
                var index = panel.Children.IndexOf(row);
                panel.Children.RemoveAt(index);
                if (split.Children.Count > 0) panel.Children.Insert(index, split);
            }
            else if (row is StackPanel nested)
            {
                Prepare(nested, selected);
                if (nested.Children.Count == 0) panel.Children.Remove(nested);
            }
            else if (selected != null && (GetFor(row) is not { } owner || !owner.Split(' ').Any(selected.Contains)))
                panel.Children.Remove(row);
        }
    }

    private static string? StandaloneCaption(string key) => key switch
    {
        "RepeatCount" => "Число повторов", "IndexVariable" => "Имя счётчика",
        "DeviceType" => "Тип изделия", "ExpectedSerialPrefix" => "Префикс серийного номера",
        "SerialVariableName" => "Переменная серийного номера", "RetryCount" => "Число повторов",
        "RetryDelayMs" => "Пауза повтора, мс", "Mode" => "Режим обмена",
        "DataSourceFlags" => "Источник данных", "PrinterName" => "Принтер",
        "ResultVariableName" => "Переменная результата", "Description" => "Описание",
        "RunOnlyOnFirstRun" => "При первом запуске", _ => null
    };

    private static Grid WithToggle(Control row, string key, string caption)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var toggle = Toggle(key, caption);
        Grid.SetColumn(toggle, 1);
        grid.Children.Add(row);
        grid.Children.Add(toggle);
        grid.Bind(Visual.IsVisibleProperty, new Binding(nameof(Visual.IsVisible)) { Source = row });
        return grid;
    }

    internal static readonly (string Key, string Label)[] Options =
    {
        (nameof(NodeViewModel.CustomName), "Название в редакторе"),
        (nameof(NodeViewModel.OperatorName), "Название в пульте"),
        (nameof(NodeViewModel.BoardElements), "Элементы платы через запятую")
    };

    internal static CheckBox Toggle(string key, string caption)
    {
        var toggle = new CheckBox
        {
            Classes = { "loopFieldToggle" }, Tag = key, MinWidth = 0, Padding = default,
            Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center
        };
        var hint = "Показать на цикле · " + caption.TrimEnd(':');
        AutomationProperties.SetName(toggle, hint);
        ToolTip.SetTip(toggle, hint);
        toggle.Bind(ToggleButton.IsCheckedProperty, new Binding(nameof(NodeViewModel.LoopFields), BindingMode.OneWay)
        {
            Converter = new FuncValueConverter<string[], bool>(keys => keys?.Contains(key) == true)
        });
        toggle.Click += (_, _) =>
        {
            if (toggle.DataContext is NodeViewModel node) node.SetLoopField(key, toggle.IsChecked == true);
        };
        return toggle;
    }
}

public sealed class LoopOptionPicker : StackPanel
{
    public LoopOptionPicker()
    {
        Children.Add(new TextBlock { Text = "Показать на цикле", FontWeight = FontWeight.SemiBold });
        foreach (var (key, caption) in LoopField.Options)
        {
            var toggle = LoopField.Toggle(key, caption);
            toggle.Content = caption;
            if (key == nameof(NodeViewModel.OperatorName))
                toggle.Bind(IsVisibleProperty, new Binding(nameof(NodeViewModel.CanSetOperatorName)));
            Children.Add(toggle);
        }
    }
}
