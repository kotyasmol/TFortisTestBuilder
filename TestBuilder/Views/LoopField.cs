using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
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
            card.Content = new StackPanel
            {
                Children = { new LoopFieldPicker() { Margin = new Thickness(12, 12, 12, 0) }, note }
            };
            return;
        }
        if (card.Content is not StackPanel body) return;
        if (node.IsInsideLoop) body.Children.Insert(0, new LoopFieldPicker());
        if (node is not ForEachSlaveNodeViewModel || node is RegisterLoopNodeViewModel) return;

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
            Converter = new FuncValueConverter<bool, double>(has => has ? 350 : 300)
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
                var property = key == nameof(NodeViewModel.CustomName) ? nameof(NodeViewModel.EditorName) : key;
                input.Bind(TextBox.TextProperty, new Binding(property, BindingMode.TwoWay));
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
            if (node is CheckRegisterRangeNodeViewModel or CheckVariableRangeNodeViewModel)
                PairRangeFields(body);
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

    // Reuse the two bound editors. A single pinned limit keeps its full row.
    private static void PairRangeFields(StackPanel body)
    {
        var min = body.Children.OfType<Grid>().FirstOrDefault(row => GetKey(row) == "Min");
        var max = body.Children.OfType<Grid>().FirstOrDefault(row => GetKey(row) == "Max");
        if (min == null || max == null) return;

        var index = body.Children.IndexOf(min);
        var pair = new Grid { ColumnDefinitions = new ColumnDefinitions("*,12,*") };
        foreach (var row in new[] { min, max })
        {
            body.Children.Remove(row);
            row.ColumnDefinitions[0].Width = GridLength.Auto;
            foreach (var input in row.Children.OfType<TextBox>())
            {
                input.Padding = new Thickness(5, 0);
                input.TextAlignment = TextAlignment.Center;
                input.VerticalContentAlignment = VerticalAlignment.Center;
            }
            pair.Children.Add(row);
        }
        Grid.SetColumn(max, 2);
        body.Children.Insert(index, pair);
    }

    // Keep only requested rows and their conditional containers on the outer card.
    private static void Prepare(StackPanel panel, string[] selected)
    {
        foreach (var row in panel.Children.ToArray())
        {
            if (GetKey(row) is { } key)
            {
                if (!selected.Contains(key)) { panel.Children.Remove(row); continue; }
                if (StandaloneCaption(key) is { } caption && row is not (Grid or CheckBox))
                {
                    var label = new TextBlock { Text = caption, TextWrapping = TextWrapping.Wrap };
                    label.Bind(Visual.IsVisibleProperty, new Binding(nameof(Visual.IsVisible)) { Source = row });
                    panel.Children.Insert(panel.Children.IndexOf(row), label);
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
                    split.Children.Add(field);
                }
                Prepare(split, selected);
                var index = panel.Children.IndexOf(row);
                panel.Children.RemoveAt(index);
                if (split.Children.Count > 0) panel.Children.Insert(index, split);
            }
            else if (row is Expander { Content: StackPanel settings } expander)
            {
                // Pinned advanced settings are directly editable on the parent loop.
                var index = panel.Children.IndexOf(row);
                expander.Content = null;
                panel.Children.RemoveAt(index);
                Prepare(settings, selected);
                if (settings.Children.Count > 0) panel.Children.Insert(index, settings);
            }
            else if (row is StackPanel nested)
            {
                Prepare(nested, selected);
                if (nested.Children.Count == 0) panel.Children.Remove(nested);
            }
            else if (GetFor(row) is not { } owner || !owner.Split(' ').Any(selected.Contains))
                panel.Children.Remove(row);
        }
    }

    internal static string? StandaloneCaption(string key) => key switch
    {
        "RepeatCount" => "Сколько раз выполнить", "IndexVariable" => "Имя счётчика",
        "DeviceType" => "Тип изделия", "ExpectedSerialPrefix" => "Префикс серийного номера",
        "SerialVariableName" => "Переменная серийного номера", "RetryCount" => "Число повторов",
        "RetryDelayMs" => "Пауза повтора, мс", "Mode" => "Режим обмена",
        "DataSourceFlags" => "Источник данных", "PrinterName" => "Принтер",
        "ResultVariableName" => "Переменная результата", "Description" => "Описание",
        "RunOnlyOnFirstRun" => "При первом запуске", _ => null
    };

    internal static readonly (string Key, string Label)[] Options =
    {
        (nameof(NodeViewModel.CustomName), "Название в редакторе"),
        (nameof(NodeViewModel.OperatorName), "Название в пульте"),
        (nameof(NodeViewModel.BoardElements), "Элементы платы через запятую")
    };
}
