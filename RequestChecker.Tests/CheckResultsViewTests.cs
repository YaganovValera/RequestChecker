using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using RequestChecker.App.ViewModels;
using RequestChecker.App.Views;
using RequestChecker.Core;

namespace RequestChecker.Tests;

[TestClass]
public sealed class CheckResultsViewTests
{
    [STATestMethod]
    public void GridVirtualizesLargeReportsAndKeepsDetailsReachableAtNarrowWidths()
    {
        const int rowCount = 20_000;
        CheckResult[] rows = Enumerable.Range(2, rowCount).Select(row =>
            CheckReportViewModelTests.Row(row, CheckStatus.NoConflict, $"user{row}@example.test", "Портал")).ToArray();
        var model = new CheckReportViewModel(new RequestCheckReport(rows, [new ExistingRequestError("001", 7, ["Тестовая ошибка."])]));
        var view = new CheckResultsView { DataContext = model };
        var window = new Window
        {
            Width = 1380,
            Height = 670,
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -16000,
            Content = view
        };
        try
        {
            window.Show();
            Arrange(window);
            DataGrid grid = FindGrid(view, "Результаты проверки");
            Assert.AreEqual(rowCount, grid.Items.Count);
            Assert.IsTrue(grid.IsReadOnly);
            Assert.IsTrue(grid.Columns.All(column => column.CanUserSort));
            Assert.IsTrue(grid.EnableRowVirtualization);
            Assert.IsTrue(Find<DataGridRow>(grid).Count() is > 0 and < 150);
            var detailPanel = (Border)view.FindName("DetailsPanel");
            Assert.AreEqual(1, Grid.GetColumn(detailPanel));

            grid.ScrollIntoView(rows[^1], grid.Columns.Last(column => column.Visibility == Visibility.Visible));
            grid.SelectedItem = rows[^1];
            Arrange(window);
            Assert.IsNotNull(grid.ItemContainerGenerator.ContainerFromIndex(rowCount - 1));
            Assert.AreEqual(rows[^1], model.Details!.Result);
            Assert.IsTrue(Find<DataGridRow>(grid).Count() < 150);

            window.Width = 750;
            window.Height = 520;
            Arrange(window);
            Assert.AreEqual(1, Grid.GetRow(detailPanel));
            Assert.IsGreaterThan(0, detailPanel.ActualHeight);
            Assert.IsTrue(Find<ScrollBar>(grid).Any(bar => bar.Orientation == Orientation.Horizontal && bar.IsVisible));
            Assert.IsTrue(Find<ScrollBar>(grid).Any(bar => bar.Orientation == Orientation.Vertical && bar.IsVisible));

            window.Height = 300;
            Arrange(window);
            Assert.AreEqual(1, Grid.GetColumn(detailPanel));
            Assert.IsGreaterThan(0, grid.ActualHeight);

            model.SearchText = "Нет такой услуги";
            Arrange(window);
            Assert.AreEqual(0, grid.Items.Count);
            Assert.IsNull(model.Details);
            Assert.IsTrue(Find<TextBlock>(view).Any(text =>
                text.IsVisible && text.Text == "Нет записей по установленным фильтрам."));

            var tabs = Find<TabControl>(view).Single();
            tabs.SelectedIndex = tabs.Items.Count - 1;
            Arrange(window);
            DataGrid errors = FindGrid(view, "Ошибки второго файла");
            Assert.HasCount(3, errors.Columns);
            Assert.AreEqual("001", ((HistoryErrorDetails)errors.Items[0]).RequestNumber);
        }
        finally
        {
            window.Close();
        }
    }

    [STATestMethod]
    public void ResultsAndHistoryExposeSelectableReadOnlyText()
    {
        var result = CheckReportViewModelTests.Row(5, CheckStatus.ConflictFound, "user@example.test", "Портал") with
        {
            Errors = ["Причина ошибки записи."],
            Conflicts = [new ConflictInfo("000023", "Портал", new DateTime(2026, 6, 12), new DateTime(2026, 6, 13))]
        };
        var report = new RequestCheckReport([result], [new ExistingRequestError("000049", 7, ["Причина ошибки истории."])]);
        var model = new CheckReportViewModel(report);
        var view = new CheckResultsView { DataContext = model };
        var window = new Window
        {
            Width = 1380,
            Height = 670,
            Content = view,
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -16000
        };
        try
        {
            window.Show();
            Arrange(window);
            var grid = FindGrid(view, "Результаты проверки");
            Assert.AreEqual("Request.UserEmail", grid.Columns[1].SortMemberPath);
            VerifyCopy(Find<TextBox>(grid).Single(text => text.Text == "user@example.test"), 0, 4, "user");
            var details = (Border)view.FindName("DetailsPanel");
            VerifyEmptyDetails(details);

            grid.SelectedItem = result;
            Arrange(window);
            VerifyCopy(Find<TextBox>(details).Single(text => text.Text.EndsWith("000023")), 9, 6, "000023");
            VerifyCopy(Find<TextBox>(details).Single(text => text.Text == "Портал"), 0, 6, "Портал");
            VerifyCopy(Find<TextBox>(details).Single(text => text.Text == "Причина ошибки записи."), 0, 7, "Причина");

            grid.SelectedItem = null;
            Arrange(window);
            VerifyEmptyDetails(details);

            var tabs = Find<TabControl>(view).Single();
            tabs.SelectedIndex = tabs.Items.Count - 1;
            Arrange(window);
            var history = FindGrid(view, "Ошибки второго файла");
            Assert.AreEqual("RequestNumber", history.Columns[0].SortMemberPath);
            VerifyCopy(Find<TextBox>(history).Single(text => text.Text == "000049"), 0, 6, "000049");
            VerifyCopy(Find<TextBox>(history).Single(text => text.Text == "Причина ошибки истории."), 0, 7, "Причина");

            var registry = report with { Results = [result with { RequestNumber = "000010" }], Registry = new(1, 1) };
            Find<TabControl>(view).Single().SelectedIndex = 0;
            view.DataContext = new CheckReportViewModel(registry);
            Arrange(window);
            var registryGrid = FindGrid(view, "Результаты проверки");
            CollectionAssert.AreEqual(new[] { "Номер заявки", "Email пользователя", "Услуга",
                "Начало доступа", "Окончание доступа", "Конфликты" }, registryGrid.Columns
                    .Where(column => column.Visibility == Visibility.Visible).OrderBy(column => column.DisplayIndex)
                    .Select(column => (string)column.Header).ToArray());
            VerifyCopy(Find<TextBox>(registryGrid).Single(text => text.Text == "000010"), 0, 6, "000010");
        }
        finally
        {
            window.Close();
        }
    }

    private static DataGrid FindGrid(DependencyObject root, string name) =>
        Find<DataGrid>(root).Single(grid => AutomationProperties.GetName(grid) == name);

    private static void VerifyEmptyDetails(Border panel)
    {
        CollectionAssert.AreEqual(new[] { "Выберите строку, чтобы увидеть детали." },
            Find<TextBlock>(panel).Where(text => text.IsVisible).Select(text => text.Text).ToArray());
    }

    private static void VerifyCopy(TextBox text, int start, int length, string expected)
    {
        Assert.IsTrue(text.IsReadOnly);
        text.Select(start, length);
        Assert.AreEqual(expected, text.SelectedText);
        Assert.IsTrue(ApplicationCommands.Copy.CanExecute(null, text));
    }

    private static void Arrange(Window window)
    {
        window.UpdateLayout();
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        window.UpdateLayout();
    }

    private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, index);
            if (child is T match)
                yield return match;
            foreach (T nested in Find<T>(child))
                yield return nested;
        }
    }
}
