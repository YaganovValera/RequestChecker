using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Threading;
using ClosedXML.Excel;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using RequestChecker.App.ViewModels;
using RequestChecker.Core;

namespace RequestChecker.Tests;

[TestClass]
public sealed class CheckReportViewModelTests
{
    [STATestMethod]
    public void FiltersIntersectAndKeepOriginalReportAndSummary()
    {
        CheckResult[] original =
        [
            Row(8, CheckStatus.ConflictFound, "one@example.test", "Портал"),
            Row(3, CheckStatus.NoConflict, "two@example.test", "Архив"),
            Row(5, CheckStatus.UserNotFound, "portal@example.test", "Архив"),
            Row(4, CheckStatus.InvalidData, "invalid@example.test", "Портал"),
            Row(7, CheckStatus.ConflictFound, "three@example.test", "Портал 2"),
        ];
        var report = new RequestCheckReport(Array.AsReadOnly(original), []);
        var view = new CheckReportViewModel(report);

        CollectionAssert.AreEqual(new[] { 8, 3, 5, 4, 7 }, VisibleRowNumbers(view));
        CollectionAssert.AreEqual(new[] { 5, 2, 1, 1, 1 }, view.Summary.Select(item => item.Count).ToArray());
        view.SearchText = "  пОрТаЛ ";
        CollectionAssert.AreEqual(new[] { 8, 4, 7 }, VisibleRowNumbers(view));
        view.StatusFilter = view.StatusOptions.Single(option => option.Status == CheckStatus.ConflictFound);
        CollectionAssert.AreEqual(new[] { 8, 7 }, VisibleRowNumbers(view));
        view.SelectedResult = original[0];
        view.SearchText = " TWO@EXAMPLE.TEST ";
        Assert.IsFalse(view.HasVisibleResults);
        Assert.IsNull(view.Details);

        view.StatusFilter = view.StatusOptions[0];
        CollectionAssert.AreEqual(new[] { 3 }, VisibleRowNumbers(view));
        view.SearchText = "";
        view.ResultsView.SortDescriptions.Add(new SortDescription(nameof(CheckResult.SourceRowNumber), ListSortDirection.Ascending));
        CollectionAssert.AreEqual(new[] { 3, 4, 5, 7, 8 }, VisibleRowNumbers(view));
        CollectionAssert.AreEqual(new[] { 8, 3, 5, 4, 7 }, report.Results.Select(item => item.SourceRowNumber).ToArray());
        CollectionAssert.AreEqual(new[] { 5, 2, 1, 1, 1 }, view.Summary.Select(item => item.Count).ToArray());
    }

    [STATestMethod]
    public void HistoryAndWarningDetailsShowTheLocationOnceAndKeepSourceReasons()
    {
        const string reason = "Заявка № 0019, строка 17: отсутствует время начала.";
        var error = new ExistingRequestError("0019", 17, [reason, "Не указан статус."]);
        var result = Row(5, CheckStatus.ConflictFound, "one@example.test", "Портал") with { Warnings = [error] };
        var report = new RequestCheckReport([result], [error, new ExistingRequestError("", 22, ["Не указан номер заявки."])]);
        var view = new CheckReportViewModel(report) { SelectedResult = result };

        Assert.AreEqual("Ошибки второго файла (2)", view.HistoryHeading);
        Assert.AreEqual("0019", view.HistoryErrors[0].RequestNumber);
        Assert.AreEqual(17, view.HistoryErrors[0].SourceRowNumber);
        Assert.AreEqual("—", view.HistoryErrors[1].RequestNumber);
        Assert.AreEqual("отсутствует время начала." + Environment.NewLine + "Не указан статус.", view.HistoryErrors[0].Reasons);
        HistoryErrorDetails warning = view.Details!.Warnings.Single();
        Assert.AreEqual("Заявка № 0019, строка 17", warning.Location);
        Assert.AreEqual(view.HistoryErrors[0].Reasons, warning.Reasons);
        Assert.AreEqual(reason, report.HistoryErrors[0].Reasons[0]);
    }

    [STATestMethod]
    public void MainViewModelKeepsRawReportAndResetsFiltersAndSelectionOnInputChanges()
    {
        var oldContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        try
        {
            VerifyReportLifecycle();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(oldContext);
        }
    }

    [STATestMethod]
    public void SaveCommandExportsUnfilteredReportHandlesCancellationAndProtectsInput()
    {
        var oldContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        using var directory = new XlsxReportExporterTests.ExportDirectory();
        try
        {
            string input = directory.File("input.xlsx");
            File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "date-times.xlsx"), input);
            byte[] original = File.ReadAllBytes(input);
            string? destination = null;
            var main = new MainViewModel(() => input, () => destination, () => destination);
            Assert.IsFalse(main.SaveCommand.CanExecute(null));
            Assert.IsFalse(main.DownloadCommand.CanExecute(null));
            LoadAndCheck();
            RequestCheckReport report = main.Report!;
            var view = main.Results!;
            view.SearchText = "No matching records";
            view.ResultsView.SortDescriptions.Add(new SortDescription(nameof(CheckResult.SourceRowNumber), ListSortDirection.Descending));
            Assert.IsFalse(view.HasVisibleResults);

            main.SaveCommand.Execute(null);
            Assert.IsNull(main.SaveMessage);
            main.DownloadCommand.Execute(null);
            Assert.IsNull(main.SaveMessage);
            CollectionAssert.AreEqual(new[] { input }, Directory.GetFiles(directory.Path));

            destination = directory.File("report.xlsx");
            main.SaveCommand.Execute(null);
            WaitUntil(() => main.SaveCommand.CanExecute(null));
            StringAssert.Contains(main.SaveMessage!, "Отчёт сохранён");
            using (var workbook = new XLWorkbook(destination))
            {
                var sheet = workbook.Worksheet("Результаты");
                Assert.AreEqual(report.Results.Count + 1, sheet.LastRowUsed()!.RowNumber());
                CollectionAssert.AreEqual(report.Results.Select(result => result.SourceRowNumber).ToArray(),
                    Enumerable.Range(2, report.Results.Count).Select(row => sheet.Cell(row, 9).GetValue<int>()).ToArray());
            }

            destination = directory.File("result.xlsx");
            main.DownloadCommand.Execute(null);
            WaitUntil(() => main.DownloadCommand.CanExecute(null));
            StringAssert.Contains(main.SaveMessage!, "Отчёт сохранён");
            using (var workbook = new XLWorkbook(destination))
            {
                Assert.AreEqual(1, workbook.Worksheets.Count);
                var sheet = workbook.Worksheet("Проверка");
                Assert.AreEqual(23, sheet.LastRowUsed()!.RowNumber());
                Assert.AreEqual("Результат проверки", sheet.Cell(1, 8).GetString());
                Assert.AreEqual("Конфликтующие заявки", sheet.Cell(1, 9).GetString());
                Assert.AreEqual("001236", sheet.Cell(17, 9).GetString());
            }

            destination = input;
            main.DownloadCommand.Execute(null);
            WaitUntil(() => main.DownloadCommand.CanExecute(null));
            StringAssert.Contains(main.SaveMessage!, "Исходная книга Excel");
            CollectionAssert.AreEqual(original, File.ReadAllBytes(input));

            destination = directory.File("report.xlsx");
            using (File.Open(destination, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                main.SaveCommand.Execute(null);
                WaitUntil(() => main.SaveCommand.CanExecute(null));
                StringAssert.Contains(main.SaveMessage!, "Не удалось сохранить отчёт");
            }

            main.ClearCommand.Execute(null);
            Assert.IsFalse(main.SaveCommand.CanExecute(null));
            Assert.IsFalse(main.DownloadCommand.CanExecute(null));
            LoadAndCheck();
            Assert.AreNotSame(report, main.Report);
            Assert.AreEqual(report.Results.Count, main.Report!.Results.Count);
            CollectionAssert.AreEqual(original, File.ReadAllBytes(input));

            void LoadAndCheck()
            {
                main.Requests.SelectFileCommand.Execute(null);
                main.History.SelectFileCommand.Execute(null);
                WaitUntil(() => main.Requests.IsLoaded && main.History.HasSheets);
                main.History.SelectedSheet = "История";
                WaitUntil(() => main.CheckCommand.CanExecute(null));
                main.CheckCommand.Execute(null);
                WaitUntil(() => main.SaveCommand.CanExecute(null));
            }
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(oldContext);
        }
    }

    private static void VerifyReportLifecycle()
    {
        string fixture = Path.Combine(AppContext.BaseDirectory, "Fixtures", "date-times.xlsx");
        var main = new MainViewModel(() => fixture);
        Assert.IsNull(main.Report);
        Assert.IsFalse(main.CheckCommand.CanExecute(null));

        main.Requests.SelectFileCommand.Execute(null);
        main.History.SelectFileCommand.Execute(null);
        WaitUntil(() => main.Requests.IsLoaded && main.History.HasSheets);
        main.History.SelectedSheet = "История";
        WaitUntil(() => main.CheckCommand.CanExecute(null));
        main.CheckCommand.Execute(null);
        WaitUntil(() => main.Report is not null && main.CheckCommand.CanExecute(null));
        RequestCheckReport report = main.Report!;
        CheckReportViewModel view = main.Results!;
        CheckResult invalid = report.Results.Single(result => result.SourceRowNumber == 19);
        Assert.AreEqual("13.06.2025", invalid.InvalidRowValues!["Дата и время окончания предоставления доступа"]);
        view.StatusFilter = view.StatusOptions.Single(option => option.Status == CheckStatus.InvalidData);
        view.SearchText = invalid.Request.UserEmail;
        view.SelectedResult = invalid;
        Assert.AreEqual("13.06.2025", view.Details!.Fields.Single(field => field.Name.StartsWith("Дата и время окончания")).Value);
        view.ResultsView.SortDescriptions.Add(new SortDescription(nameof(CheckResult.SourceRowNumber), ListSortDirection.Descending));
        Assert.AreSame(report, main.Report);
        Assert.AreEqual(15, report.Results[0].SourceRowNumber);

        main.History.SelectedSheet = "Проверка";
        Assert.IsNull(main.Report);
        Assert.IsNull(main.Results);
        main.History.SelectedSheet = "История";
        WaitUntil(() => main.CheckCommand.CanExecute(null));
        main.CheckCommand.Execute(null);
        WaitUntil(() => main.Results is not null && main.CheckCommand.CanExecute(null));
        Assert.AreEqual("", main.Results!.SearchText);
        Assert.IsNull(main.Results.StatusFilter.Status);
        Assert.IsNull(main.Results.SelectedResult);
        Assert.IsEmpty(main.Results.ResultsView.SortDescriptions);

        main.CheckCommand.Execute(null);
        main.ClearCommand.Execute(null);
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        Assert.IsNull(main.Report);
        Assert.IsNull(main.Results);
        Assert.IsFalse(main.CheckCommand.CanExecute(null));
    }

    internal static CheckResult Row(int number, CheckStatus status, string email, string service)
        => new(new RequestToCheck(service, new DateTime(2025, 6, 12, 9, 0, 0),
            new DateTime(2025, 6, 12, 14, 0, 0), "ОИВ", "Организация", "Инициатор", email, number),
            status, [], [], []);

    private static int[] VisibleRowNumbers(CheckReportViewModel view) =>
        view.ResultsView.Cast<CheckResult>().Select(result => result.SourceRowNumber).ToArray();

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
}
