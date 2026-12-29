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
    public void RegistryRunsWithoutFirstFileExportsOnlyConflictsAndSwitchesModes()
    {
        var old = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        using var directory = new XlsxReportExporterTests.ExportDirectory();
        try
        {
            string input = directory.File("registry.xlsx");
            string output = directory.File("report.xlsx");
            using (var workbook = new XLWorkbook())
            {
                var sheet = workbook.AddWorksheet("Реестр");
                string[] headings = ["Номер заявки", "Услуга", "Дата и время начала предоставления доступа",
                    "Дата и время окончания предоставления доступа", "Статус", "Электронная почта пользователя"];
                for (int i = 0; i < headings.Length; i++)
                    sheet.Cell(1, i + 1).Value = headings[i];
                for (int row = 2; row <= 7; row++)
                {
                    sheet.Cell(row, 1).Value = row.ToString("D6");
                    sheet.Cell(row, 2).Value = "Услуга";
                    sheet.Cell(row, 3).Value = row == 5 ? "12.06.2026" : "12.06.2026 10:00";
                    sheet.Cell(row, 4).Value = row is 2 or 7 ? "11.07.2026 12:00" : "12.06.2026 12:00";
                    sheet.Cell(row, 5).Value = row == 4 ? "Отклонена" : row == 3 ? "Отменена" : "Создана";
                    sheet.Cell(row, 6).Value = row >= 6 ? $"user{row}@example.test" : "test@example.test";
                }
                sheet.Cell("A2").Style.Font.Bold = true;
                sheet.Cell("A3").Value = 3;
                sheet.Cell("A3").Style.NumberFormat.Format = "000000";
                workbook.SaveAs(input);
            }
            byte[] baseline = File.ReadAllBytes(input);
            var files = new Queue<string>([input, Path.Combine(AppContext.BaseDirectory, "Fixtures", "date-times.xlsx")]);
            var main = new MainViewModel(files.Dequeue, () => output);
            main.History.SelectFileCommand.Execute(null);
            WaitUntil(() => main.CheckRegistryCommand.CanExecute(null));
            Assert.IsFalse(main.CheckCommand.CanExecute(null));
            main.CheckRegistryCommand.Execute(null);
            WaitUntil(() => main.DownloadCommand.CanExecute(null));
            Assert.IsTrue(main.Results!.IsRegistry);
            Assert.AreEqual(new RegistrySummary(4, 2), main.Report!.Registry);
            CollectionAssert.AreEqual(new[] { 4L, 2L, 3L, 1L, 0L }, main.Results.Summary.Select(item => item.Count).ToArray());
            Assert.AreEqual("Свободных номеров", main.Results.Summary[4].Label);
            Assert.AreEqual(0, main.Report.FreeRequestNumbers!.FreeCount);
            Assert.AreEqual("000005", main.Report.HistoryErrors.Single().RequestNumber);
            main.Results.SelectedResult = main.Report.Results[1];
            var details = main.Results.Details!;
            Assert.HasCount(2, details.Reasons);
            Assert.AreEqual("1", details.Fields.Single(field => field.Name == "Срок доступа (календарные дни)").Value);
            main.Results.SearchText = "скрыть все строки";
            Assert.IsFalse(main.Results.IncludeFreeNumbersInReport);
            main.DownloadCommand.Execute(null);
            WaitUntil(() => main.DownloadCommand.CanExecute(null));
            using (var workbook = new XLWorkbook(output))
            {
                Assert.AreEqual(1, workbook.Worksheets.Count);
                var sheet = workbook.Worksheet("Реестр");
                Assert.AreEqual(4, sheet.LastRowUsed()!.RowNumber());
                Assert.AreEqual("000002", sheet.Cell("A2").GetString());
                Assert.IsTrue(sheet.Cell("A2").Style.Font.Bold);
                Assert.AreEqual("000003", sheet.Cell("H2").GetString());
                Assert.AreEqual("000002", sheet.Cell("H3").GetString());
                Assert.AreEqual("000006", sheet.Cell("A4").GetString());
                Assert.IsTrue(sheet.Cell("H4").IsEmpty());
                Assert.AreEqual("Причина конфликта", sheet.Cell("I1").GetString());
                Assert.AreEqual("Пересечение периодов доступа.", sheet.Cell("I2").GetString());
                const string durationReason = "Срок действия заявки составляет 1 календарный день вместо 30.";
                Assert.AreEqual($"Пересечение периодов доступа.\n{durationReason}", sheet.Cell("I3").GetString());
                Assert.AreEqual(durationReason, sheet.Cell("I4").GetString());
                Assert.AreEqual("A1:I4", sheet.AutoFilter.Range!.RangeAddress.ToStringRelative());
            }
            main.Results.IncludeFreeNumbersInReport = true;
            main.DownloadCommand.Execute(null);
            WaitUntil(() => main.DownloadCommand.CanExecute(null));
            using (var workbook = new XLWorkbook(output))
            {
                Assert.AreEqual(2, workbook.Worksheets.Count);
                Assert.AreEqual("Свободные номера не найдены", workbook.Worksheet("Свободные номера").Cell(1, 1).GetString());
                Assert.AreEqual("Причина конфликта", workbook.Worksheet("Реестр").Cell("I1").GetString());
            }
            CollectionAssert.AreEqual(baseline, File.ReadAllBytes(input));
            main.Requests.SelectFileCommand.Execute(null);
            WaitUntil(() => main.CheckCommand.CanExecute(null));
            Assert.IsNull(main.Report);
            main.CheckCommand.Execute(null);
            WaitUntil(() => main.DownloadCommand.CanExecute(null));
            Assert.IsFalse(main.Results!.IsRegistry);
            main.CheckRegistryCommand.Execute(null);
            WaitUntil(() => main.Results?.IsRegistry == true);
            main.ClearCommand.Execute(null);
            Assert.IsNull(main.Report);
            Assert.IsFalse(main.CheckRegistryCommand.CanExecute(null));
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(old);
        }
    }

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
        CollectionAssert.AreEqual(new[] { 5L, 2L, 1L, 1L, 1L }, view.Summary.Select(item => item.Count).ToArray());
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
        CollectionAssert.AreEqual(new[] { 5L, 2L, 1L, 1L, 1L }, view.Summary.Select(item => item.Count).ToArray());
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
    public void DownloadExportsUnfilteredReportHandlesCancellationAndProtectsInput()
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
            var main = new MainViewModel(() => input, () => destination);
            Assert.IsFalse(main.DownloadCommand.CanExecute(null));
            LoadAndCheck();
            RequestCheckReport report = main.Report!;
            var view = main.Results!;
            view.SearchText = "No matching records";
            view.ResultsView.SortDescriptions.Add(new SortDescription(nameof(CheckResult.SourceRowNumber), ListSortDirection.Descending));
            Assert.IsFalse(view.HasVisibleResults);

            main.DownloadCommand.Execute(null);
            Assert.IsNull(main.SaveMessage);
            CollectionAssert.AreEqual(new[] { input }, Directory.GetFiles(directory.Path));

            destination = directory.File("result.xlsx");
            main.DownloadCommand.Execute(null);
            WaitUntil(() => main.DownloadCommand.CanExecute(null));
            StringAssert.Contains(main.SaveMessage!, "Отчёт сохранён");
            using (var workbook = new XLWorkbook(destination))
            {
                CollectionAssert.AreEqual(new[] { "Проверка", "История" },
                    workbook.Worksheets.Select(sheet => sheet.Name).ToArray());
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

            destination = directory.File("result.xlsx");
            using (File.Open(destination, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                main.DownloadCommand.Execute(null);
                WaitUntil(() => main.DownloadCommand.CanExecute(null));
                StringAssert.Contains(main.SaveMessage!, "Не удалось сохранить отчёт");
            }

            using (var changed = new XLWorkbook(input))
            {
                changed.Worksheet("Проверка").Cell("A15").Value = "Изменённая услуга";
                changed.Save();
            }
            destination = directory.File("stale.xlsx");
            main.DownloadCommand.Execute(null);
            WaitUntil(() => main.DownloadCommand.CanExecute(null));
            StringAssert.Contains(main.SaveMessage!, "повторите проверку");
            Assert.IsFalse(File.Exists(destination));
            File.WriteAllBytes(input, original);

            main.ClearCommand.Execute(null);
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
                WaitUntil(() => main.DownloadCommand.CanExecute(null));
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
