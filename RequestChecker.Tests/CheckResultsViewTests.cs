using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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
            DataGrid grid = Find<DataGrid>(view).Single();
            Assert.AreEqual(rowCount, grid.Items.Count);
            Assert.IsTrue(grid.IsReadOnly);
            Assert.IsTrue(grid.Columns.All(column => column.CanUserSort));
            Assert.IsTrue(grid.EnableRowVirtualization);
            Assert.IsTrue(Find<DataGridRow>(grid).Count() is > 0 and < 150);
            var detailPanel = (Border)view.FindName("DetailsPanel");
            Assert.AreEqual(1, Grid.GetColumn(detailPanel));

            grid.ScrollIntoView(rows[^1], grid.Columns[^1]);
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
            tabs.SelectedIndex = 1;
            Arrange(window);
            DataGrid errors = Find<DataGrid>(view).Single();
            Assert.HasCount(3, errors.Columns);
            Assert.AreEqual("001", ((HistoryErrorDetails)errors.Items[0]).RequestNumber);
        }
        finally
        {
            window.Close();
        }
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
