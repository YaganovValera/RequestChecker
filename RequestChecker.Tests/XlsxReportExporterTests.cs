using ClosedXML.Excel;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using RequestChecker.Core;

namespace RequestChecker.Tests;

[TestClass]
public sealed class XlsxReportExporterTests
{
    private readonly XlsxReportExporter exporter = new();
    private static readonly DateTime Start = new(2026, 6, 12, 0, 0, 0);
    private static readonly DateTime End = new(2026, 6, 13, 12, 30, 45);

    [TestMethod]
    public void Save_RoundTripsThreeSheetsWithEveryConflictAndErrorInSourceOrder()
    {
        using var directory = new ExportDirectory();
        string path = directory.File("report.xlsx");
        var warning = new ExistingRequestError("000031", 8,
            ["Заявка № 000031, строка 8: отсутствует время начала."]);
        ConflictInfo[] conflicts = Enumerable.Range(1, 120)
            .Select(index => new ConflictInfo(index.ToString("D8"), "Сервис", Start, End)).Reverse().ToArray();
        CheckResult invalid = Row(14, CheckStatus.InvalidData) with
        {
            Request = Row(14, CheckStatus.InvalidData).Request with { StartDate = null, EndDate = null },
            Errors = ["Некорректное начало.", "Некорректное окончание."],
            InvalidRowValues = new Dictionary<string, object?>
            {
                ["Дата и время начала предоставления доступа"] = "=1+2",
                ["Дата и время окончания предоставления доступа"] = 45123d,
                ["Услуга"] = "@текст",
                ["Инициатор"] = "'начальный апостроф",
                ["Наименование ОИВ"] = "+значение",
                ["Наименование подведомственной организации"] = "  пробелы по краям  "
            }
        };
        var report = new RequestCheckReport(
            [Row(22, CheckStatus.ConflictFound) with { Conflicts = conflicts, Warnings = [warning] }, invalid,
                Row(3, CheckStatus.NoConflict), Row(9, CheckStatus.UserNotFound)],
            [warning, new ExistingRequestError("", 11, ["Не указан номер заявки."])]);

        exporter.Save(report, path);

        using var read = new XLWorkbook(path);
        CollectionAssert.AreEqual(new[] { "Результаты", "Конфликты", "Ошибки второго файла" },
            read.Worksheets.Select(sheet => sheet.Name).ToArray());
        foreach (IXLWorksheet sheet in read.Worksheets)
        {
            Assert.IsTrue(sheet.AutoFilter.IsEnabled);
            Assert.AreEqual(1, sheet.SheetView.SplitRow);
            Assert.IsFalse(sheet.CellsUsed().Any(cell => cell.HasFormula));
        }

        var results = read.Worksheet("Результаты");
        Assert.AreEqual(11, results.LastColumnUsed()!.ColumnNumber());
        Assert.AreEqual("Наименование подвед. орг.", results.Cell(1, 5).GetString());
        Assert.AreEqual("Результат проверки", results.Cell(1, 8).GetString());
        CollectionAssert.AreEqual(new[] { 22, 14, 3, 9 }, Enumerable.Range(2, 4)
            .Select(row => results.Cell(row, 9).GetValue<int>()).ToArray());
        Assert.AreEqual(Start, results.Cell(2, 2).GetDateTime());
        Assert.AreEqual("dd.mm.yyyy hh:mm:ss", results.Cell(2, 2).Style.NumberFormat.Format);
        Assert.AreEqual(120, results.Cell(2, 10).GetValue<int>());
        Assert.AreEqual("Предупреждение — Заявка № 000031, строка 8: отсутствует время начала.", results.Cell(2, 11).GetString());
        Assert.AreEqual("=1+2", results.Cell(3, 2).GetString());
        Assert.AreEqual(XLDataType.Text, results.Cell(3, 2).DataType);
        Assert.AreEqual(45123d, results.Cell(3, 3).GetDouble());
        Assert.AreEqual("@текст", results.Cell(3, 1).GetString());
        Assert.AreEqual("+значение", results.Cell(3, 4).GetString());
        Assert.AreEqual("  пробелы по краям  ", results.Cell(3, 5).GetString());
        Assert.AreEqual("'начальный апостроф", results.Cell(3, 6).GetString());
        Assert.AreEqual("Некорректное начало.\nНекорректное окончание.", results.Cell(3, 11).GetString());
        Assert.AreEqual(4, Enumerable.Range(2, 4).Select(row => results.Cell(row, 8).Style.Fill.BackgroundColor).Distinct().Count());

        var conflictSheet = read.Worksheet("Конфликты");
        Assert.AreEqual(121, conflictSheet.LastRowUsed()!.RowNumber());
        CollectionAssert.AreEqual(conflicts.Select(conflict => conflict.RequestNumber).ToArray(),
            Enumerable.Range(2, conflicts.Length).Select(row => conflictSheet.Cell(row, 3).GetString()).ToArray());
        Assert.AreEqual(XLDataType.Text, conflictSheet.Cell(121, 3).DataType);
        Assert.AreEqual(End, conflictSheet.Cell(121, 6).GetDateTime());
        var errorSheet = read.Worksheet("Ошибки второго файла");
        Assert.AreEqual("000031", errorSheet.Cell(2, 1).GetString());
        Assert.AreEqual("отсутствует время начала.", errorSheet.Cell(2, 3).GetString());
        Assert.AreEqual(11, errorSheet.Cell(3, 2).GetValue<int>());
    }

    [TestMethod]
    public void Save_PreservesNativeDateOnlyAndExcelErrorWithoutRecreatingAFormula()
    {
        using var directory = new ExportDirectory();
        string input = directory.File("input.xlsx");
        using (var workbook = new XLWorkbook(Path.Combine(AppContext.BaseDirectory, "Fixtures", "date-times.xlsx")))
        {
            workbook.Worksheet("Проверка").Cell(15, 3).Value = XLError.DivisionByZero;
            workbook.SaveAs(input);
        }

        var parser = new RequestSheetParser(new ExcelWorkbookReader());
        var requests = parser.ParseRequestsToCheck(input, "Проверка");
        var report = new RequestCheckService().Check(requests.Rows, []);
        string output = directory.File("report.xlsx");
        exporter.Save(report, output);

        using var read = new XLWorkbook(output);
        var results = read.Worksheet("Результаты");
        Assert.AreEqual(CheckStatus.InvalidData, report.Results[0].Status);
        Assert.AreEqual(new DateTime(2025, 6, 12), results.Cell(2, 2).GetDateTime());
        Assert.AreEqual("dd.mm.yyyy", results.Cell(2, 2).Style.NumberFormat.Format);
        Assert.AreEqual(XLError.DivisionByZero, results.Cell(2, 3).GetError());
        Assert.IsFalse(results.Cell(2, 3).HasFormula);
    }

    [TestMethod]
    public void Save_LeavesLockedDestinationIntactAndRemovesTemporaryFile()
    {
        using var directory = new ExportDirectory();
        string path = directory.File("report.xlsx");
        var original = new byte[] { 1, 2, 3 };
        File.WriteAllBytes(path, original);
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var failure = Assert.Throws<Exception>(() => exporter.Save(new RequestCheckReport([], []), path));
            Assert.IsTrue(failure is IOException or UnauthorizedAccessException);
        }

        CollectionAssert.AreEqual(original, File.ReadAllBytes(path));
        CollectionAssert.AreEqual(new[] { path }, Directory.GetFiles(directory.Path));

        exporter.Save(new RequestCheckReport([], []), path);
        using var workbook = new XLWorkbook(path);
        Assert.AreEqual(3, workbook.Worksheets.Count);
    }

    [TestMethod]
    public void Save_LeavesPreviousFileIntactWhenExcelCellLimitIsExceeded()
    {
        using var directory = new ExportDirectory();
        string path = directory.File("report.xlsx");
        File.WriteAllText(path, "previous report");
        var invalid = Row(6, CheckStatus.InvalidData) with { Errors = [new string('a', 32_768)] };

        Assert.ThrowsExactly<InvalidOperationException>(() => exporter.Save(new RequestCheckReport([invalid], []), path));
        Assert.AreEqual("previous report", File.ReadAllText(path));
        CollectionAssert.AreEqual(new[] { path }, Directory.GetFiles(directory.Path));
    }

    [TestMethod]
    public void Save_HandlesMissingOutputDirectoryAndCancellation()
    {
        using var directory = new ExportDirectory();
        var report = new RequestCheckReport([Row(3, CheckStatus.NoConflict)], []);
        Assert.ThrowsExactly<DirectoryNotFoundException>(() => exporter.Save(report, directory.File("missing/report.xlsx")));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.ThrowsExactly<OperationCanceledException>(() => exporter.Save(report, directory.File("cancelled.xlsx"), cancellation.Token));
        Assert.IsEmpty(Directory.GetFiles(directory.Path));
    }

    private static CheckResult Row(int number, CheckStatus status)
        => new(new RequestToCheck("Услуга", Start, End, "ОИВ", "Организация", "Инициатор", "user@example.test", number),
            status, [], [], []);

    internal sealed class ExportDirectory : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("requestchecker-tests-").FullName;

        public string File(string name) => System.IO.Path.Combine(Path, name);

        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
