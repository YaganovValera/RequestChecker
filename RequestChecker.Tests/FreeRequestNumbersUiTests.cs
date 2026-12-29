using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using RequestChecker.App.ViewModels;
using RequestChecker.App.Views;
using RequestChecker.Core;

namespace RequestChecker.Tests;

[TestClass]
[DoNotParallelize]
public sealed class FreeRequestNumbersUiTests
{
    [STATestMethod]
    public void RegistryShowsFreeNumbersTabAndOldModeHidesIt()
    {
        var registry = CreateRegistryModel(["1", "2", "4", "5", "8"]);
        var twoFile = new CheckReportViewModel(new RequestCheckReport(
            [CheckReportViewModelTests.Row(2, CheckStatus.NoConflict, "user@example.test", "Портал")], []));

        var registryView = new CheckResultsView { DataContext = registry };
        var twoFileView = new CheckResultsView { DataContext = twoFile };
        var registryWindow = CreateHost(registryView, 1200, 700);
        var twoFileWindow = CreateHost(twoFileView, 1200, 700);
        try
        {
            registryWindow.Show();
            twoFileWindow.Show();
            Arrange(registryWindow);
            Arrange(twoFileWindow);

            Assert.AreEqual("Свободных номеров", registry.Summary[4].Label);
            Assert.AreEqual(3, registry.Summary[4].Count);
            Assert.IsFalse(Find<Button>(registryView).Any(button => Equals(button.Content, "Свободные номера")));
            Assert.IsFalse(Find<Button>(twoFileView).Any(button => Equals(button.Content, "Свободные номера")));

            var registryTabs = Find<TabControl>(registryView).Single();
            CollectionAssert.AreEqual(
                new[] { "Результаты проверки", "Свободные номера (3)", "Ошибки реестра (0)" },
                VisibleTabHeaders(registryTabs));
            Assert.AreEqual(Visibility.Visible, ((TabItem)registryView.FindName("FreeNumbersTab")).Visibility);

            var twoFileTabs = Find<TabControl>(twoFileView).Single();
            CollectionAssert.AreEqual(
                new[] { "Результаты проверки", "Ошибки второго файла (0)" },
                VisibleTabHeaders(twoFileTabs));
            Assert.AreEqual(Visibility.Collapsed, ((TabItem)twoFileView.FindName("FreeNumbersTab")).Visibility);
            Assert.HasCount(5, twoFile.Summary);
            Assert.IsFalse(twoFile.Summary.Any(item => item.Label == "Свободных номеров"));

            registryTabs.SelectedItem = registryView.FindName("FreeNumbersTab");
            Arrange(registryWindow);
            Assert.IsTrue(Find<TextBlock>(registryView).Any(text =>
                text.IsVisible && AutomationProperties.GetName(text) == "Минимальный номер" && text.Text == "1"));
            Assert.IsTrue(Find<TextBlock>(registryView).Any(text =>
                text.IsVisible && AutomationProperties.GetName(text) == "Максимальный номер" && text.Text == "8"));
            Assert.IsFalse(((Border)registryView.FindName("DetailsPanel")).IsVisible);

            DataGrid grid = FindGrid(registryView, "Свободные номера");
            Assert.IsTrue(grid.EnableRowVirtualization);
            Assert.AreEqual(DataGridSelectionUnit.Cell, grid.SelectionUnit);
            Assert.IsTrue(grid.Columns.Count >= 1);
            Assert.AreEqual("3", CellText(registry, 0, 0));
            CollectionAssert.AreEqual(new[] { "3", "6", "7" }, VisibleNumbers(registry));
            Assert.IsTrue(Find<Button>(registryView).Single(button => Equals(button.Content, "Скопировать все номера")).IsEnabled);
            var includeInReport = Find<CheckBox>(registryView).Single(box =>
                AutomationProperties.GetName(box) == "Добавлять свободные номера в отчёт");
            Assert.IsTrue(includeInReport.IsVisible);
            Assert.IsFalse(includeInReport.IsChecked);
            Assert.IsFalse(registry.IncludeFreeNumbersInReport);
            includeInReport.IsChecked = true;
            Arrange(registryWindow);
            Assert.IsTrue(registry.IncludeFreeNumbersInReport);
            CollectionAssert.AreEqual(new[] { "3", "6", "7" }, VisibleNumbers(registry));
            Assert.IsTrue(Find<Button>(registryView).Single(button => Equals(button.Content, "Скопировать все номера")).IsEnabled);
        }
        finally
        {
            registryWindow.Close();
            twoFileWindow.Close();
        }
    }

    [STATestMethod]
    public void FreeNumbersTableAdaptsColumnsAndKeepsAscendingOrder()
    {
        var model = CreateRegistryModel(["1", "102"]);
        var view = new CheckResultsView { DataContext = model };
        var window = CreateHost(view, 1280, 720);
        try
        {
            window.Show();
            Arrange(window);
            var tabs = Find<TabControl>(view).Single();
            tabs.SelectedItem = view.FindName("FreeNumbersTab");
            Arrange(window);

            DataGrid grid = FindGrid(view, "Свободные номера");
            int wideColumns = grid.Columns.Count;
            Assert.IsGreaterThan(1, wideColumns);
            Assert.IsTrue(grid.Columns.All(column => column.Width.IsStar));
            CollectionAssert.AreEqual(model.FreeRequestNumbers!.ListedNumbers.Select(number => number.ToString()).ToArray(), VisibleNumbers(model));
            Assert.AreEqual(model.FreeRequestNumbers.ListedNumbers[0].ToString(), CellText(model, 0, 0));
            if (wideColumns > 1)
                Assert.AreEqual(model.FreeRequestNumbers.ListedNumbers[1].ToString(), CellText(model, 0, 1));

            window.Width = 760;
            WaitForDebouncedResize(window);
            int narrowColumns = grid.Columns.Count;
            Assert.IsTrue(narrowColumns < wideColumns);
            Assert.IsTrue(narrowColumns >= 1);
            CollectionAssert.AreEqual(model.FreeRequestNumbers.ListedNumbers.Select(number => number.ToString()).ToArray(), VisibleNumbers(model));
            Assert.IsTrue(Find<DataGridRow>(grid).Count() < 80);
        }
        finally
        {
            window.Close();
        }
    }

    [STATestMethod]
    public void FreeNumbersResizePreservesSelectionAndKeepsExistingColumns()
    {
        var model = CreateRegistryModel(["1", "102"]);
        var view = new CheckResultsView { DataContext = model };
        var window = CreateHost(view, 1280, 720);
        try
        {
            window.Show();
            Arrange(window);
            Find<TabControl>(view).Single().SelectedItem = view.FindName("FreeNumbersTab");
            Arrange(window);

            DataGrid grid = FindGrid(view, "Свободные номера");
            int initialColumns = grid.Columns.Count;
            Assert.IsGreaterThan(1, initialColumns);
            DataGridColumn firstColumn = grid.Columns[0];
            SelectCells(grid, (IndexOf(model, "6") / model.FreeNumberColumns, IndexOf(model, "6") % model.FreeNumberColumns),
                (IndexOf(model, "12") / model.FreeNumberColumns, IndexOf(model, "12") % model.FreeNumberColumns));
            Arrange(window);
            CollectionAssert.AreEquivalent(new[] { "6", "12" }, SelectedNumbers(grid).ToArray());

            window.Width = 1276;
            WaitForDebouncedResize(window);
            Assert.AreEqual(initialColumns, grid.Columns.Count);
            Assert.AreSame(firstColumn, grid.Columns[0]);
            CollectionAssert.AreEquivalent(new[] { "6", "12" }, SelectedNumbers(grid).ToArray());

            window.Width = 760;
            WaitForDebouncedResize(window);
            Assert.IsTrue(grid.Columns.Count < initialColumns);
            Assert.AreSame(firstColumn, grid.Columns[0]);
            CollectionAssert.AreEquivalent(new[] { "6", "12" }, SelectedNumbers(grid).ToArray());
            Assert.IsTrue(grid.EnableRowVirtualization);
            view.CopySelectedFreeNumbers();
            Assert.AreEqual("6" + Environment.NewLine + "12", ReadClipboard());
        }
        finally
        {
            window.Close();
        }
    }

    [STATestMethod]
    public void FreeNumbersCanBeCopiedIndividuallyTogetherAndAsAWhole()
    {
        var model = CreateRegistryModel(["10", "15", "12"]);
        var view = new CheckResultsView { DataContext = model };
        var window = CreateHost(view, 1100, 680);
        try
        {
            window.Show();
            Arrange(window);
            Find<TabControl>(view).Single().SelectedItem = view.FindName("FreeNumbersTab");
            Arrange(window);

            DataGrid grid = FindGrid(view, "Свободные номера");
            Assert.AreEqual("11" + Environment.NewLine + "13" + Environment.NewLine + "14", model.FreeRequestNumbers!.CopyText);
            Assert.AreEqual("13", model.FormatSelectedFreeNumbers(["13"]));
            Assert.AreEqual("11" + Environment.NewLine + "14", model.FormatSelectedFreeNumbers(["14", "11"]));

            SelectCells(grid, (0, IndexOf(model, "13")));
            Arrange(window);
            Assert.IsTrue(ApplicationCommands.Copy.CanExecute(null, grid));
            view.CopySelectedFreeNumbers();
            Assert.AreEqual("13", ReadClipboard());
            Assert.AreEqual("Свободные номера скопированы.", model.CopyMessage);

            int first = IndexOf(model, "14");
            int second = IndexOf(model, "11");
            SelectCells(grid, (first / model.FreeNumberColumns, first % model.FreeNumberColumns),
                (second / model.FreeNumberColumns, second % model.FreeNumberColumns));
            Arrange(window);
            ApplicationCommands.Copy.Execute(null, grid);
            Assert.AreEqual("11" + Environment.NewLine + "14", ReadClipboard());

            model.CopyAllFreeNumbersCommand.Execute(null);
            Assert.AreEqual(model.FreeRequestNumbers.CopyText, ReadClipboard());
            Assert.AreEqual("Свободные номера скопированы.", model.CopyMessage);
        }
        finally
        {
            window.Close();
        }
    }

    [STATestMethod]
    public void EmptyInvalidAndCompactFreeNumberStatesStayVisible()
    {
        var empty = CreateRegistryModel(["1", "2"]);
        var invalid = CreateRegistryModel(["abc"]);
        var compact = new CheckReportViewModel(new RequestCheckReport([], [])
        {
            Registry = new(2, 0),
            FreeRequestNumbers = FreeRequestNumberFinder.Find(["1", "20002"])
        });

        var emptyView = new CheckResultsView { DataContext = empty };
        var invalidView = new CheckResultsView { DataContext = invalid };
        var compactView = new CheckResultsView { DataContext = compact };
        var emptyWindow = CreateHost(emptyView, 1100, 680);
        var invalidWindow = CreateHost(invalidView, 1100, 680);
        var compactWindow = CreateHost(compactView, 1100, 680);
        try
        {
            emptyWindow.Show();
            invalidWindow.Show();
            compactWindow.Show();
            Arrange(emptyWindow);
            Arrange(invalidWindow);
            Arrange(compactWindow);

            Find<TabControl>(emptyView).Single().SelectedItem = emptyView.FindName("FreeNumbersTab");
            Find<TabControl>(invalidView).Single().SelectedItem = invalidView.FindName("FreeNumbersTab");
            Find<TabControl>(compactView).Single().SelectedItem = compactView.FindName("FreeNumbersTab");
            Arrange(emptyWindow);
            Arrange(invalidWindow);
            Arrange(compactWindow);

            Assert.AreEqual("Свободные номера (0)", empty.FreeNumbersHeading);
            Assert.IsTrue(Find<TextBlock>(emptyView).Any(text =>
                text.IsVisible && text.Text == FreeRequestNumberSearchResult.NoFreeNumbersMessage));
            Assert.IsFalse(Find<Button>(emptyView).Single(button => Equals(button.Content, "Скопировать все номера")).IsEnabled);
            Assert.IsFalse(empty.CopyAllFreeNumbersCommand.CanExecute(null));

            Assert.IsTrue(Find<TextBlock>(invalidView).Any(text =>
                text.IsVisible && text.Text == FreeRequestNumberSearchResult.NoValidNumbersMessage));
            Assert.IsTrue(Find<TextBlock>(invalidView).Any(text =>
                text.IsVisible && text.Text.Contains("Некорректные номера не участвуют в проверке")));
            Assert.IsFalse(invalid.CopyAllFreeNumbersCommand.CanExecute(null));

            Assert.IsTrue(compact.UsesCompactFreeNumbers);
            Assert.IsTrue(compact.FreeRequestNumbers!.FreeCount > FreeRequestNumberSearchResult.MaxExpandedNumbers);
            Assert.IsTrue(compact.FreeNumberRows.Count * Math.Max(1, compact.FreeNumberColumns) >= compact.FreeRequestNumbers.Gaps.Count);
            DataGrid compactGrid = FindGrid(compactView, "Свободные номера");
            Assert.IsTrue(compactGrid.EnableRowVirtualization);
            Assert.IsTrue(Find<DataGridRow>(compactGrid).Count() < 80);
            Assert.AreEqual(compact.FreeRequestNumbers.CopyText, string.Join(Environment.NewLine, compact.FreeRequestNumbers.Gaps.Select(gap => $"{gap.Start}\t{gap.End}\t{gap.Count}")));
        }
        finally
        {
            emptyWindow.Close();
            invalidWindow.Close();
            compactWindow.Close();
        }
    }

    [STATestMethod]
    public void LargeFreeNumberListVirtualizesRows()
    {
        var numbers = new[] { "1", "10002" };
        var model = CreateRegistryModel(numbers);
        Assert.AreEqual(10_000, model.FreeRequestNumbers!.FreeCount);
        Assert.IsFalse(model.UsesCompactFreeNumbers);

        var view = new CheckResultsView { DataContext = model };
        var window = CreateHost(view, 1200, 700);
        try
        {
            window.Show();
            Arrange(window);
            Find<TabControl>(view).Single().SelectedItem = view.FindName("FreeNumbersTab");
            Arrange(window);

            DataGrid grid = FindGrid(view, "Свободные номера");
            Assert.AreEqual(model.FreeNumberRows.Count, grid.Items.Count);
            Assert.IsTrue(grid.Items.Count > 20);
            Assert.IsTrue(grid.EnableRowVirtualization);
            Assert.IsTrue(Find<DataGridRow>(grid).Count() is > 0 and < 80);
            Assert.AreEqual("2", CellText(model, 0, 0));
            model.CopyAllFreeNumbersCommand.Execute(null);
            string copied = ReadClipboard();
            Assert.AreEqual(10_000, copied.Split(Environment.NewLine).Length);
            Assert.AreEqual("2", copied.Split(Environment.NewLine)[0]);
            Assert.AreEqual("10001", copied.Split(Environment.NewLine)[^1]);
        }
        finally
        {
            window.Close();
        }
    }

    [STATestMethod]
    public void SwitchingToOldModeReturnsToResultsTab()
    {
        var registry = CreateRegistryModel(["1", "3"]);
        var twoFile = new CheckReportViewModel(new RequestCheckReport(
            [CheckReportViewModelTests.Row(2, CheckStatus.NoConflict, "user@example.test", "Портал")], []));
        var view = new CheckResultsView { DataContext = registry };
        var window = CreateHost(view, 1200, 700);
        try
        {
            window.Show();
            Arrange(window);
            var tabs = Find<TabControl>(view).Single();
            tabs.SelectedItem = view.FindName("FreeNumbersTab");
            Arrange(window);
            Assert.AreEqual(view.FindName("FreeNumbersTab"), tabs.SelectedItem);

            view.DataContext = twoFile;
            Arrange(window);
            Assert.AreEqual(0, tabs.SelectedIndex);
            Assert.AreEqual(Visibility.Collapsed, ((TabItem)view.FindName("FreeNumbersTab")).Visibility);
            Assert.AreEqual("Результаты проверки", ((TabItem)tabs.SelectedItem).Header);
        }
        finally
        {
            window.Close();
        }
    }

    [STATestMethod]
    public void ClearingOrChangingRegistryResetsFreeNumberResults()
    {
        var old = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        using var directory = new XlsxReportExporterTests.ExportDirectory();
        try
        {
            string first = directory.File("first.xlsx");
            string second = directory.File("second.xlsx");
            FreeRequestNumberTests.WriteRegistry(first, sheet =>
            {
                FreeRequestNumberTests.WriteValidRow(sheet, 2, 1);
                FreeRequestNumberTests.WriteValidRow(sheet, 3, 3);
            });
            FreeRequestNumberTests.WriteRegistry(second, sheet =>
            {
                FreeRequestNumberTests.WriteValidRow(sheet, 2, 10);
                FreeRequestNumberTests.WriteValidRow(sheet, 3, 11);
                var other = sheet.Workbook.AddWorksheet("Другой");
                other.Cell(1, 1).Value = "Номер Заявки";
                other.Cell(1, 2).Value = "Услуга";
                other.Cell(1, 3).Value = "Дата и время начала предоставления доступа";
                other.Cell(1, 4).Value = "Дата и время окончания предоставления доступа";
                other.Cell(1, 5).Value = "Статус";
                other.Cell(1, 6).Value = "Электронная почта пользователя";
                FreeRequestNumberTests.WriteValidRow(other, 2, 20);
                FreeRequestNumberTests.WriteValidRow(other, 3, 22);
            });

            var files = new Queue<string>([first, second, second]);
            var main = new MainViewModel(files.Dequeue);
            main.History.SelectFileCommand.Execute(null);
            WaitUntil(() => main.CheckRegistryCommand.CanExecute(null));
            main.CheckRegistryCommand.Execute(null);
            WaitUntil(() => main.Results is not null && main.CheckRegistryCommand.CanExecute(null));
            CollectionAssert.AreEqual(new[] { 2L }, main.Report!.FreeRequestNumbers!.ListedNumbers.ToArray());
            Assert.AreEqual(1, main.Results!.Summary.Single(item => item.Label == "Свободных номеров").Count);

            main.ClearCommand.Execute(null);
            Assert.IsNull(main.Report);
            Assert.IsNull(main.Results);

            main.History.SelectFileCommand.Execute(null);
            WaitUntil(() => main.CheckRegistryCommand.CanExecute(null));
            main.CheckRegistryCommand.Execute(null);
            WaitUntil(() => main.Results is not null && main.CheckRegistryCommand.CanExecute(null));
            Assert.AreEqual(0, main.Report!.FreeRequestNumbers!.FreeCount);

            main.History.SelectFileCommand.Execute(null);
            WaitUntil(() => main.History.IsLoaded);
            Assert.IsNull(main.Report);
            Assert.IsNull(main.Results);

            main.CheckRegistryCommand.Execute(null);
            WaitUntil(() => main.Results is not null && main.CheckRegistryCommand.CanExecute(null));
            Assert.AreEqual(0, main.Report!.FreeRequestNumbers!.FreeCount);
            main.History.SelectedSheet = "Другой";
            WaitUntil(() => main.History.IsLoaded && main.History.SelectedSheet == "Другой");
            Assert.IsNull(main.Report);
            Assert.IsNull(main.Results);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(old);
        }
    }

    private static CheckReportViewModel CreateRegistryModel(IReadOnlyList<string> numbers) =>
        new(new RequestCheckReport([], [])
        {
            Registry = new(numbers.Count, 0),
            FreeRequestNumbers = FreeRequestNumberFinder.Find(numbers)
        });

    private static string[] VisibleTabHeaders(TabControl tabs) =>
        tabs.Items.Cast<TabItem>().Where(tab => tab.Visibility == Visibility.Visible)
            .Select(tab => tab.Header?.ToString() ?? "").ToArray();

    private static string[] VisibleNumbers(CheckReportViewModel model) =>
        model.FreeNumberRows.SelectMany(row => Enumerable.Range(0, model.FreeNumberColumns).Select(column => row[column]))
            .Where(value => value.Length > 0).ToArray();

    private static string CellText(CheckReportViewModel model, int row, int column) =>
        model.FreeNumberRows[row][column];

    private static int IndexOf(CheckReportViewModel model, string value)
    {
        string[] numbers = VisibleNumbers(model);
        int index = Array.IndexOf(numbers, value);
        Assert.AreNotEqual(-1, index);
        return index;
    }

    private static IEnumerable<string> SelectedNumbers(DataGrid grid) =>
        grid.SelectedCells
            .Where(cell => cell.Item is FreeNumberTableRow && cell.Column is not null)
            .Select(cell => ((FreeNumberTableRow)cell.Item)[grid.Columns.IndexOf(cell.Column)])
            .Where(value => value.Length > 0);

    private static void SelectCells(DataGrid grid, params (int Row, int Column)[] cells)
    {
        grid.SelectedCells.Clear();
        foreach ((int row, int column) in cells)
        {
            Assert.IsTrue(row < grid.Items.Count);
            Assert.IsTrue(column < grid.Columns.Count);
            grid.SelectedCells.Add(new DataGridCellInfo(grid.Items[row], grid.Columns[column]));
        }
    }

    private static string ReadClipboard()
    {
        string? text = null;
        for (int attempt = 0; attempt < 8 && text is null; attempt++)
        {
            try
            {
                text = Clipboard.GetText();
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                Thread.Sleep(20);
            }
        }

        Assert.IsNotNull(text);
        return text;
    }

    private static DataGrid FindGrid(DependencyObject root, string name) =>
        Find<DataGrid>(root).Single(grid => AutomationProperties.GetName(grid) == name);

    private static Window CreateHost(UIElement content, double width, double height) => new()
    {
        Width = width,
        Height = height,
        Content = content,
        ShowInTaskbar = false,
        ShowActivated = false,
        WindowStartupLocation = WindowStartupLocation.Manual,
        Left = -16000
    };

    private static void Arrange(Window window)
    {
        window.UpdateLayout();
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        window.UpdateLayout();
    }

    private static void WaitForDebouncedResize(Window window)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < TimeSpan.FromMilliseconds(220))
        {
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Thread.Sleep(20);
        }

        Arrange(window);
    }

    private static void WaitUntil(Func<bool> ready)
    {
        var watch = Stopwatch.StartNew();
        while (!ready() && watch.Elapsed < TimeSpan.FromSeconds(8))
        {
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Thread.Sleep(10);
        }
        Assert.IsTrue(ready(), "Операция WPF не завершилась за 8 секунд.");
    }

    private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
    {
        for (int index = 0; index < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); index++)
        {
            DependencyObject child = System.Windows.Media.VisualTreeHelper.GetChild(root, index);
            if (child is T match)
                yield return match;
            foreach (T nested in Find<T>(child))
                yield return nested;
        }
    }
}
