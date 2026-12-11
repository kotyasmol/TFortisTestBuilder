using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TestBuilder.Domain.Execution;
using TestBuilder.Domain.Modbus;
using TestBuilder.Services.Modbus;
using TestBuilder.Services;
using TestBuilder.ViewModels.StepVM;
using TestBuilder.Tests.ProfileActions;
using TestBuilder.ViewModels;
using TestBuilder.Views;
using TestBuilder.Views.TestViews;

namespace TestBuilder.Tests.Views;

[Collection("Graph editor UI")]
public class ReportTemplateEditorTests
{
    [Fact]
    public async Task AutomaticPreviewShowsRepeatedBoardMeasurementsWithoutChangingTheProfile()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(GraphEditorViewTests));
        await session.Dispatch<bool>(async () =>
        {
            using var bus = new ModbusService();
            using var vm = new TestViewModel(bus, new SlaveManager(bus));
            ProfileActionTests.LoadEmpty(vm);
            vm.IsOperatorView = false;
            var board = new SubtestNodeViewModel { Name = "Проверка LINK" };
            foreach (var min in new[] { 1000, 3250 })
                board.BodyGraph.Nodes.Add(new CheckRegisterRangeNodeViewModel
                    { Address = 2657, Min = min, Max = min + 100, ReportName = "LED_LINK8" });
            vm.RootGraph.Nodes.Add(board);
            var disabled = new SubtestNodeViewModel { IsEnabled = false, Name = "Выключен" };
            disabled.BodyGraph.Nodes.Add(new CheckRegisterRangeNodeViewModel { ReportName = "Скрытый замер" });
            vm.RootGraph.Nodes.Add(disabled);

            var owner = new Window { Width = 1200, Height = 680 };
            try
            {
                owner.Show();
                var edit = vm.ConfigureReportTemplateAsync(owner);
                var dialog = Assert.IsType<ReportTemplateView>(owner.OpenPages().Single());
                Layout(dialog);
                var list = dialog.GetVisualDescendants().OfType<ListBox>().Single(box =>
                    box.IsEffectivelyVisible && AutomationProperties.GetName(box) == "Предпросмотр отчёта");
                var rows = list.Items.Cast<ReportPreviewLine>().ToArray();
                var link = rows.Where(row => row.Name == "LED_LINK8").ToArray();
                Assert.Equal(2, link.Length);
                Assert.Contains("2657, допуск 1000…1100", link[0].Value);
                Assert.Contains("3250…3350", link[1].Value);
                Assert.DoesNotContain(rows, row => row.Name == "Скрытый замер");
                var draft = Assert.IsType<ReportTemplateEditorViewModel>(dialog.DataContext);
                Assert.Contains("нет нод формирования и отправки", draft.PreviewTarget.Delivery);
                draft.PreviewSearch = "2657";
                Assert.Equal(2, list.ItemCount);
                draft.PreviewSearch = "";
                Capture(dialog, "report-preview-board.png");

                draft.UseTemplate = true;
                draft.IncludeAutomaticEntries = false;
                Assert.Single(draft.Preview);
                draft.IncludeAutomaticEntries = true;
                Assert.Equal(2, draft.Preview.Count(row => row.Name == "LED_LINK8"));
                draft.AddRow();
                draft.SelectedRow!.Source = ReportSourceKind.Entry;
                draft.SelectedRow.Key = "LED_LINK8";
                draft.SelectedRow.Label = "LINK после сброса";
                Assert.DoesNotContain(draft.Preview, row => row.Name == "LED_LINK8");
                Assert.Contains(draft.Preview, row => row.Name == "LINK после сброса");
                draft.UseTemplate = false;
                Click(dialog, FindButton(dialog, "Применить к профилю"));
                await edit;
                Assert.Null(vm.RootGraph.ReportTemplate);
            }
            finally { owner.Close(); }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ExcludingOneOfTwoMeasurementsCanBeCancelledSavedAndOpenedAtItsSource()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(GraphEditorViewTests));
        await session.Dispatch<bool>(async () =>
        {
            using var bus = new ModbusService();
            using var vm = new TestViewModel(bus, new SlaveManager(bus));
            ProfileActionTests.LoadEmpty(vm);
            vm.IsOperatorView = false;
            var board = new SubtestNodeViewModel { Name = "LINK" };
            board.EnsureDefaultBodyNodes();
            var first = new CheckRegisterRangeNodeViewModel { ReportName = "LED", Address = 100 };
            var second = new CheckRegisterRangeNodeViewModel { ReportName = "LED", Address = 200 };
            board.BodyGraph.Nodes.Add(first);
            board.BodyGraph.Nodes.Add(second);
            vm.Nodes.Add(board);
            var owner = new Window { Width = 1200, Height = 750 };
            try
            {
                owner.Show();
                for (var pass = 0; pass < 2; pass++)
                {
                    var edit = vm.ConfigureReportTemplateAsync(owner);
                    var page = Assert.IsType<ReportTemplateView>(owner.OpenPages().Single());
                    Layout(page);
                    var draft = Assert.IsType<ReportTemplateEditorViewModel>(page.DataContext);
                    draft.PreviewSearch = "200";
                    Layout(page);
                    var line = Assert.Single(draft.VisibleLines);
                    Assert.True(line.Included);
                    var box = page.GetVisualDescendants().OfType<CheckBox>().Single(b => b.IsEffectivelyVisible && b.DataContext == line);
                    Click(page, box);
                    Assert.False(Assert.Single(draft.VisibleLines).Included);
                    Assert.Single(draft.Preview, entry => entry.Name == "LED");
                    Assert.Empty(second.ExcludedReportEntries);
                    if (pass == 0) Click(page, FindButton(page, "Отмена"));
                    else
                    {
                        var origin = page.GetVisualDescendants().OfType<Grid>().Single(g => g.IsEffectivelyVisible && g.DataContext == draft.VisibleLines[0] && g.Children.OfType<CheckBox>().Any());
                        var point = origin.TranslatePoint(new Point(origin.Bounds.Width / 2, origin.Bounds.Height / 2), page)!.Value;
                        WorkspacePageTesting.MouseDown(page, point, MouseButton.Right);
                        WorkspacePageTesting.MouseUp(page, point, MouseButton.Right);
                        Layout(page);
                        var menu = Assert.IsType<ContextMenu>(origin.ContextMenu);
                        var item = Assert.IsType<MenuItem>(Assert.Single(menu.Items));
                        Assert.Equal("Применить и перейти к ноде", item.Header);
                        item.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
                    }
                    await edit;
                }
                Assert.Same(board.BodyGraph, vm.CurrentGraph);
                Assert.Same(second, Assert.Single(vm.SelectedNodes));
                Assert.Empty(first.ExcludedReportEntries);
                Assert.Equal(new[] { "LED" }, second.ExcludedReportEntries);
                var json = GraphSerializer.Serialize(vm, "LINK");
                Assert.Contains(GraphSerializer.FilteredReportStartType, json);
                vm.UndoCommand.Execute(null);
                Assert.Empty(second.ExcludedReportEntries);
                GraphSerializer.Deserialize(json, vm);
                var restored = vm.RootGraph.Nodes.OfType<SubtestNodeViewModel>().Single().BodyGraph;
                Assert.Equal(new[] { "LED" }, restored.Nodes.OfType<CheckRegisterRangeNodeViewModel>().Single(n => n.Address == 200).ExcludedReportEntries);
                Assert.Empty(restored.Nodes.OfType<CheckRegisterRangeNodeViewModel>().Single(n => n.Address == 100).ExcludedReportEntries);
            }
            finally { owner.Close(); }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task RtlProfileExplainsPreparationAndShowsConfiguredWireValuesBeforeRun()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(GraphEditorViewTests));
        await session.Dispatch<bool>(async () =>
        {
            using var bus = new ModbusService();
            using var vm = new TestViewModel(bus, new SlaveManager(bus));
            GraphSerializer.Deserialize(File.ReadAllText(TestProfilePaths.Find("RTL-SW · Проверка платы · 11.11.26.json")), vm);
            vm.IsOperatorView = false;
            var owner = new Window { Width = 1250, Height = 780 };
            try
            {
                owner.Show();
                var edit = vm.ConfigureReportTemplateAsync(owner);
                var page = Assert.IsType<ReportTemplateView>(owner.OpenPages().Single());
                Layout(page);
                var draft = Assert.IsType<ReportTemplateEditorViewModel>(page.DataContext);
                Assert.Contains("Включено только формирование отчёта при отказе", draft.PreviewTarget.Delivery);
                var prep = Assert.Single(draft.VisibleLines, line => line.Name == "Перед началом");
                Assert.Contains("Установите плату", prep.Value);
                Assert.IsType<SubtestNodeViewModel>(Assert.Single(prep.Locations).Node);
                var type = Assert.Single(draft.VisibleLines, line => line.Name == "Тип проверки");
                Assert.Same(draft.PreviewTarget.Builder, Assert.Single(type.Locations).Node);
                var result = System.Text.Json.Nodes.JsonNode.Parse(draft.PlanText)!["result"]!;
                Assert.Equal(5, result["deviceType"]!.GetValue<int>());
                Assert.Contains(result["subTests"]!.AsArray(), row => row!["name"]!.GetValue<string>() == "Тип проверки" &&
                    row["additionalInfo"]!.GetValue<string>() == "production");
                Capture(page, "rtl-report-checks.png");
                var tab = page.GetVisualDescendants().OfType<TabItem>().Single(t => t.IsEffectivelyVisible && Equals(t.Header, "Данные запроса"));
                tab.IsSelected = true;
                Layout(page);
                Capture(page, "rtl-report-payload.png");
                Click(page, FindButton(page, "Отмена"));
                await edit;
            }
            finally { owner.Close(); }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public void PreviewUsesSettingsOfSelectedReportAndMatchesSenderByVariable()
    {
        var sources = new ReportPreviewSources();
        sources.Builders.Add(("Штатный", new BuildTestReportNodeViewModel { ReportVariableName = "Board", TestType = "repair" }));
        sources.Builders.Add(("Аварийный", new BuildTestReportNodeViewModel { ReportVariableName = "Other", IncludeAllVariables = true }));
        sources.Senders.Add(new SendTestReportNodeViewModel { ReportVariableName = "Board", Endpoint = "/api/Api.svc/SendTestResultUniverse" });
        var draft = new ReportTemplateEditorViewModel(null, kind => kind == ReportSourceKind.Variable ? ["VCC"] : [],
            false, sources, new RtlReportSettings(316, false));
        Assert.True(draft.CanChooseTarget);
        Assert.Contains("deviceIdent", draft.PlanText);
        Assert.Contains("из переменной «Board»", draft.PreviewTarget.Delivery);
        Assert.Contains(draft.Preview, row => row.Name == "Тип проверки" && row.Value == "repair");
        Assert.DoesNotContain(draft.Preview, row => row.Name == "VCC");
        draft.PreviewTarget = draft.PreviewTargets[1];
        Assert.Contains("нет ноды отправки", draft.PreviewTarget.Delivery);
        Assert.Contains(draft.Preview, row => row.Name == "VCC");
    }

    [Fact]
    public async Task Dialog_ProjectsDraftAndAppliesAsOneUndoableEdit()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(GraphEditorViewTests));
        await session.Dispatch<bool>(async () =>
        {
            using var bus = new ModbusService();
            using var vm = new TestViewModel(bus, new SlaveManager(bus));
            ProfileActionTests.LoadEmpty(vm);
            vm.IsOperatorView = false;
            var template = new ReportTemplate
            {
                Fields =
                [
                    new() { Source = ReportSourceKind.TestType },
                    new() { Source = ReportSourceKind.Variable, Key = "Measured", Label = "Замер" }
                ]
            };
            vm.RootGraph.ReportTemplate = template;
            using var graph = new GraphEditorView { DataContext = vm };
            var owner = new Window { Content = graph, Width = 1280, Height = 700 };
            try
            {
                owner.Show();
                Layout(owner);
                var toolbar = graph.GetVisualDescendants().OfType<Button>()
                    .Single(button => AutomationProperties.GetName(button) == "Состав отчёта");
                Assert.True(toolbar.IsEffectivelyVisible && toolbar.IsEffectivelyEnabled);

                var edit = vm.ConfigureReportTemplateAsync(owner);
                var dialog = Assert.IsType<ReportTemplateView>(owner.OpenPages().Single());
                Layout(dialog);
                var draft = Assert.IsType<ReportTemplateEditorViewModel>(dialog.DataContext);
                var fields = dialog.FindControl<ListBox>("FieldList")!;
                var rows = fields.GetVisualDescendants().OfType<CheckBox>().ToArray();
                Assert.Equal(2, rows.Length);
                Assert.False(rows.Single(row => Equals(row.DataContext, draft.Rows[0])).IsEffectivelyEnabled);
                var toggle = rows.Single(row => Equals(row.DataContext, draft.Rows[1]));
                toggle.IsChecked = false;
                Assert.Equal("Тип проверки", Assert.Single(draft.Preview).Name);
                Assert.Same(template, vm.RootGraph.ReportTemplate);
                Click(dialog, FindButton(dialog, "Отмена"));
                await edit;
                Assert.Same(template, vm.RootGraph.ReportTemplate);

                edit = vm.ConfigureReportTemplateAsync(owner);
                dialog = Assert.IsType<ReportTemplateView>(owner.OpenPages().Single());
                Layout(dialog);
                draft = Assert.IsType<ReportTemplateEditorViewModel>(dialog.DataContext);
                fields = dialog.FindControl<ListBox>("FieldList")!;
                fields.SelectedItem = draft.Rows[1];
                Layout(dialog);
                var name = dialog.GetVisualDescendants().OfType<TextBox>()
                    .Single(input => AutomationProperties.GetName(input) == "Подпись в отчёте");
                name.Text = "Напряжение";
                var move = dialog.GetVisualDescendants().OfType<Button>()
                    .Single(button => AutomationProperties.GetName(button) == "Переместить выше");
                Click(dialog, move);
                Assert.Equal(new[] { "Напряжение", "Тип проверки" }, draft.Preview.Select(entry => entry.Name));
                Capture(dialog, "report-template-editor.png");
                Click(dialog, FindButton(dialog, "Применить к профилю"));
                await edit;
                Assert.Equal("Напряжение", vm.RootGraph.ReportTemplate!.Fields[0].Label);
                vm.UndoCommand.Execute(null);
                Assert.Same(template, vm.RootGraph.ReportTemplate);
            }
            finally { owner.Close(); }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task VariablesTab_FiltersAndKeepsVariableChoicesAndTheirFormatting()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(GraphEditorViewTests));
        await session.Dispatch<bool>(async () =>
        {
            var keys = Enumerable.Range(0, 746).Select(index => $"Diagnostic.{index:D3}").Concat(
                ["DataTest.Port[1].Raw", "DataTest.Port[2].Raw", "Heater.Current"]).ToArray();
            var draft = new ReportTemplateEditorViewModel(null, source =>
                source == ReportSourceKind.Variable ? keys : [], initiallyIncludeKnownVariables: true);
            var owner = new Window { Width = 1280, Height = 700 };
            var dialog = new ReportTemplateView(draft);
            try
            {
                owner.Show();
                var edit = dialog.ShowAsync<ReportTemplateEditResult?>(owner);
                Layout(dialog);
                var useTemplate = dialog.GetVisualDescendants().OfType<CheckBox>()
                    .Single(box => Equals(box.Content, "Выбирать строки отчёта вручную"));
                Click(dialog, useTemplate);
                Assert.True(draft.UseTemplate);
                Assert.Equal("Переменные", Assert.IsType<TabItem>(dialog.FindControl<TabControl>("DetailsTabs")!.SelectedItem).Header);
                Assert.Equal(749, draft.VisibleVariables.Count);
                Assert.All(draft.VisibleVariables, variable => Assert.True(variable.IsIncluded));
                Click(dialog, FindButton(dialog, "Снять найденные"));
                Assert.All(draft.VisibleVariables, variable => Assert.False(variable.IsIncluded));

                var search = dialog.FindControl<TextBox>("VariableSearchBox")!;
                search.Text = "datatest.port[";
                Layout(dialog);
                Assert.Equal(new[] { "DataTest.Port[1].Raw", "DataTest.Port[2].Raw" },
                    draft.VisibleVariables.Select(variable => variable.Key));
                Click(dialog, FindButton(dialog, "Отметить найденные"));
                var retained = draft.Rows.Single(row => row.Key == "DataTest.Port[2].Raw");
                retained.Label = "Напряжение";
                retained.Format = ReportValueFormat.FixedSix;
                var position = retained.Position;

                Click(dialog, FindButton(dialog, "Снять найденные"));
                Assert.All(draft.VisibleVariables, choice => Assert.False(choice.IsIncluded));
                var checkbox = dialog.FindControl<ListBox>("VariableList")!.GetVisualDescendants().OfType<CheckBox>()
                    .Single(box => AutomationProperties.GetName(box) == "DataTest.Port[2].Raw");
                Click(dialog, checkbox);
                Assert.True(retained.Enabled);
                Assert.Equal(position, retained.Position);
                Assert.Equal("Напряжение", retained.Label);
                Assert.Equal(ReportValueFormat.FixedSix, retained.Format);

                search.Text = "heater";
                Layout(dialog);
                Click(dialog, FindButton(dialog, "Отметить найденные"));
                Assert.True(retained.Enabled);
                Assert.Equal("Отмечено 2 из 749", draft.VariableSummary);
                Capture(dialog, "report-variable-checklist.png");
                Click(dialog, FindButton(dialog, "Применить к профилю"));
                var result = Assert.IsType<ReportTemplateEditResult>(await edit).Template!;
                Assert.True(result.IncludeAutomaticEntries);
                Assert.Equal(new[] { "DataTest.Port[2].Raw", "Heater.Current" }, result.Fields
                    .Where(field => field.Source == ReportSourceKind.Variable && field.Enabled)
                    .Select(field => field.Key));
                Assert.Equal(ReportValueFormat.FixedSix, result.Fields.Single(field => field.Key == retained.Key).Format);
            }
            finally
            {
                dialog.Close();
                owner.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    private static Button FindButton(Control window, string title) => window.GetVisualDescendants()
        .OfType<Button>().Single(button => Equals(button.Content, title));

    private static void Click(Control window, Button button)
    {
        button.BringIntoView(); Layout(window);
        var point = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
        WorkspacePageTesting.MouseDown(window, point, MouseButton.Left);
        WorkspacePageTesting.MouseUp(window, point, MouseButton.Left);
        Layout(window);
    }

    private static void Layout(Control window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Capture(Control window, string name)
    {
        var folder = Environment.GetEnvironmentVariable("TFORTIS_UI_ARTIFACTS");
        if (string.IsNullOrEmpty(folder)) return;
        Directory.CreateDirectory(folder);
        using var frame = WorkspacePageTesting.CaptureRenderedFrame(window);
        frame?.Save(Path.Combine(folder, name));
    }
}
