using System.Diagnostics;
using ClosedXML.Excel;
using System.Windows;
using System.Windows.Controls;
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
    public void RegistryWindowShowsFreeNumbersAndOldModeHidesTheFeature()
    {
        var registry = new CheckReportViewModel(new RequestCheckReport([], [])
        {
            Registry = new(2, 0),
            FreeRequestNumbers = FreeRequestNumberFinder.Find(["1", "2", "4"])
        });
        var twoFile = new CheckReportViewModel(new RequestCheckReport(
            [CheckReportViewModelTests.Row(2, CheckStatus.NoConflict, "user@example.test", "Портал")], []));

        var registryView = new CheckResultsView { DataContext = registry };
        var twoFileView = new CheckResultsView { DataContext = twoFile };
        var registryWindow = CreateHost(registryView);
        var twoFileWindow = CreateHost(twoFileView);
        try
        {
            registryWindow.Show();
            twoFileWindow.Show();
            Arrange(registryWindow);
            Arrange(twoFileWindow);

            Assert.AreEqual("Свободных номеров", registry.Summary[4].Label);
            Assert.AreEqual(1, registry.Summary[4].Count);
            Assert.IsTrue(Find<Button>(registryView).Any(button => button.IsVisible && Equals(button.Content, "Свободные номера")));
            Assert.IsFalse(Find<Button>(twoFileView).Any(button => button.IsVisible && Equals(button.Content, "Свободные номера")));
            Assert.HasCount(5, twoFile.Summary);
            Assert.IsFalse(twoFile.Summary.Any(item => item.Label == "Свободных номеров"));

            var dialog = new FreeRequestNumbersWindow(registry.FreeRequestNumbers!);
            dialog.Show();
            Arrange(dialog);
            Assert.AreEqual("Свободные номера", dialog.Title);
            Assert.IsTrue(Find<TextBlock>(dialog).Any(text => text.Text == "1"));
            Assert.IsTrue(Find<TextBlock>(dialog).Any(text => text.Text == "4"));
            Assert.IsTrue(Find<ListBox>(dialog).Single().Items.Cast<string>().SequenceEqual(["3"]));
            Assert.IsTrue(Find<Button>(dialog).Any(button => Equals(button.Content, "Копировать все")));
            Assert.IsTrue(Find<Button>(dialog).Any(button => Equals(button.Content, "Закрыть")));
            Assert.AreEqual("3", dialog.CopyText);
            dialog.Close();

            var empty = new FreeRequestNumbersWindow(FreeRequestNumberFinder.Find(["1", "2"]));
            empty.Show();
            Arrange(empty);
            Assert.IsTrue(Find<TextBlock>(empty).Any(text =>
                text.IsVisible && text.Text == FreeRequestNumberSearchResult.NoFreeNumbersMessage));
            empty.Close();

            var invalid = new FreeRequestNumbersWindow(FreeRequestNumberFinder.Find(["abc"]));
            invalid.Show();
            Arrange(invalid);
            Assert.IsTrue(Find<TextBlock>(invalid).Any(text =>
                text.IsVisible && text.Text == FreeRequestNumberSearchResult.NoValidNumbersMessage));
            Assert.IsTrue(Find<TextBlock>(invalid).Any(text =>
                text.IsVisible && text.Text.Contains("Некорректные номера не участвуют в проверке")));
            invalid.Close();
        }
        finally
        {
            registryWindow.Close();
            twoFileWindow.Close();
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

    private static Window CreateHost(UIElement content) => new()
    {
        Width = 1200,
        Height = 700,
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
