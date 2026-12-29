using System.Diagnostics;
using ClosedXML.Excel;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using RequestChecker.Core;

namespace RequestChecker.Tests;

[TestClass]
public sealed class FreeRequestNumberTests
{
    private readonly RequestCheckService service = new();
    private readonly RequestSheetParser parser = new(new ExcelWorkbookReader());
    private readonly XlsxReportExporter exporter = new();

    [TestMethod]
    public void Find_ReturnsMissingNumbersInAscendingOrder()
    {
        AssertMissing(["1", "2", "4", "5"], [3L]);
        AssertMissing(["1", "3", "5", "7"], [2L, 4L, 6L]);
        AssertMissing(["1", "5"], [2L, 3L, 4L]);
        AssertMissing(["5", "4", "2", "1"], [3L]);
        AssertMissing(["5", "1", "4", "2"], [3L]);
        AssertMissing(["1", "1", "2", "4"], [3L]);
        AssertMissing(["1", "2", "3", "4"], []);
        AssertMissing(["100"], []);
    }

    [TestMethod]
    public void Find_EmptyRegistryHasNoValidNumbers()
    {
        var result = FreeRequestNumberFinder.Find(Array.Empty<string>());

        Assert.IsFalse(result.HasValidNumbers);
        Assert.AreEqual(0, result.FreeCount);
        Assert.AreEqual(FreeRequestNumberSearchResult.NoValidNumbersMessage, result.StatusMessage);
        Assert.IsEmpty(result.ListedNumbers);
    }

    [TestMethod]
    public void Find_RegistryWithoutValidNumbersReportsInvalidEntries()
    {
        var result = FreeRequestNumberFinder.Find(["", "abc", "-3", "1.5"]);

        Assert.IsFalse(result.HasValidNumbers);
        Assert.AreEqual(FreeRequestNumberSearchResult.NoValidNumbersMessage, result.StatusMessage);
        Assert.HasCount(4, result.InvalidNumbers);
    }

    [TestMethod]
    public void Find_AcceptsTextAndNumericExcelCells()
    {
        using var directory = new XlsxReportExporterTests.ExportDirectory();
        string path = directory.File("numbers.xlsx");
        WriteRegistry(path, sheet =>
        {
            WriteValidRow(sheet, 2, 1);
            sheet.Cell(3, 1).Value = "2";
            WriteValidRow(sheet, 4, 4);
            sheet.Cell(4, 1).Value = 4;
        });

        var parsed = parser.ParseExistingRequests(path, "Реестр");
        var report = service.CheckRegistry(parsed.Rows);

        CollectionAssert.AreEqual(new[] { 3L }, report.FreeRequestNumbers!.ListedNumbers.ToArray());
        Assert.AreEqual("1", parsed.Rows[0].Record.RequestNumber);
        Assert.AreEqual("2", parsed.Rows[1].Record.RequestNumber);
        Assert.AreEqual("4", parsed.Rows[2].Record.RequestNumber);
    }

    [TestMethod]
    public void Find_TrimsOuterSpacesAndTreatsLeadingZerosAsTheSameNumber()
    {
        var spaced = FreeRequestNumberFinder.Find(["  1", "2  ", "  4  "]);
        var padded = FreeRequestNumberFinder.Find(["001", "2", "0004"]);

        CollectionAssert.AreEqual(new[] { 3L }, spaced.ListedNumbers.ToArray());
        CollectionAssert.AreEqual(new[] { 3L }, padded.ListedNumbers.ToArray());
        Assert.AreEqual(1, padded.Minimum);
        Assert.AreEqual(4, padded.Maximum);
    }

    [TestMethod]
    public void Find_ExcludesEmptyAndNonNumericNumbersFromTheRange()
    {
        var result = FreeRequestNumberFinder.Find(["1", "", "abc", "5"]);

        Assert.AreEqual(1, result.Minimum);
        Assert.AreEqual(5, result.Maximum);
        CollectionAssert.AreEqual(new[] { 2L, 3L, 4L }, result.ListedNumbers.ToArray());
        Assert.HasCount(2, result.InvalidNumbers);
        StringAssert.Contains(result.InvalidNumbersWarning, "Некорректные номера не участвуют в проверке");
    }

    [TestMethod]
    public void Find_ExcludesNegativeAndFractionalNumbersFromTheRange()
    {
        var result = FreeRequestNumberFinder.Find(["1", "-2", "3.5", "5"]);

        CollectionAssert.AreEqual(new[] { 2L, 3L, 4L }, result.ListedNumbers.ToArray());
        Assert.HasCount(2, result.InvalidNumbers);
        Assert.IsTrue(result.InvalidNumbers.Any(item => item.Value == "-2"));
        Assert.IsTrue(result.InvalidNumbers.Any(item => item.Value == "3.5"));
    }

    [TestMethod]
    [DataRow("Отклонена")]
    [DataRow("Новая")]
    [DataRow("Согласована")]
    [DataRow("Обработана")]
    public void CheckRegistry_CountsOccupiedNumbersRegardlessOfStatus(string status)
    {
        using var directory = new XlsxReportExporterTests.ExportDirectory();
        string path = directory.File("status.xlsx");
        WriteRegistry(path, sheet =>
        {
            WriteValidRow(sheet, 2, 1, status: "Обработана");
            WriteValidRow(sheet, 3, 2, status: status);
            WriteValidRow(sheet, 4, 4, status: "Обработана");
        });

        var report = Check(path);

        CollectionAssert.AreEqual(new[] { 3L }, report.FreeRequestNumbers!.ListedNumbers.ToArray());
        Assert.IsFalse(report.FreeRequestNumbers.ListedNumbers.Contains(2));
    }

    [TestMethod]
    public void CheckRegistry_CountsValidNumberWhenEmailOrDatesAreInvalid()
    {
        using var directory = new XlsxReportExporterTests.ExportDirectory();
        string path = directory.File("invalid-fields.xlsx");
        WriteRegistry(path, sheet =>
        {
            WriteValidRow(sheet, 2, 1);
            WriteValidRow(sheet, 3, 2, email: "not-an-email");
            WriteValidRow(sheet, 4, 3, start: "12.06.2026", end: "не дата");
            WriteValidRow(sheet, 5, 5);
        });

        var parsed = parser.ParseExistingRequests(path, "Реестр");
        var report = service.CheckRegistry(parsed.Rows);

        Assert.IsTrue(parsed.Rows[1].Errors.Count > 0);
        Assert.IsTrue(parsed.Rows[2].Errors.Count > 0);
        CollectionAssert.AreEqual(new[] { 4L }, report.FreeRequestNumbers!.ListedNumbers.ToArray());
        Assert.AreEqual("2", parsed.Rows[1].Record.RequestNumber);
        Assert.AreEqual("3", parsed.Rows[2].Record.RequestNumber);
    }

    [TestMethod]
    public void Find_ProtectsAgainstOverflowAndLargeContinuousGaps()
    {
        var overflow = FreeRequestNumberFinder.Find(
            [(long.MaxValue - 2).ToString(), long.MaxValue.ToString(), "9223372036854775808"]);
        CollectionAssert.AreEqual(new[] { long.MaxValue - 1 }, overflow.ListedNumbers.ToArray());
        Assert.HasCount(1, overflow.InvalidNumbers);

        var watch = Stopwatch.StartNew();
        long before = GC.GetTotalMemory(true);
        var large = FreeRequestNumberFinder.Find(["1", "1000000000"]);
        long after = GC.GetTotalMemory(false);
        watch.Stop();

        Assert.AreEqual(999_999_998, large.FreeCount);
        Assert.AreEqual(new FreeNumberGap(2, 999_999_999), large.Gaps.Single());
        Assert.IsTrue(large.RequiresCompactDisplay);
        Assert.IsTrue(large.RequiresCompactExport);
        Assert.IsEmpty(large.ListedNumbers);
        Assert.AreEqual("2–999999999 (999999998)", large.DisplayItems.Single());
        Assert.IsTrue(watch.Elapsed < TimeSpan.FromSeconds(2));
        Assert.IsLessThan(8_000_000, after - before);
    }

    [TestMethod]
    public void CheckRegistry_FreeNumbersDoNotChangeConflictCounts()
    {
        using var directory = new XlsxReportExporterTests.ExportDirectory();
        string path = directory.File("conflicts.xlsx");
        WriteRegistry(path, sheet =>
        {
            WriteValidRow(sheet, 2, 1, start: "01.06.2026 10:00", end: "30.06.2026 10:00");
            WriteValidRow(sheet, 3, 2, start: "15.06.2026 10:00", end: "14.07.2026 10:00");
            WriteValidRow(sheet, 4, 4, start: "01.08.2026 10:00", end: "30.08.2026 10:00");
        });

        var parsed = parser.ParseExistingRequests(path, "Реестр");
        var report = service.CheckRegistry(parsed.Rows);

        CollectionAssert.AreEqual(new[] { 3L }, report.FreeRequestNumbers!.ListedNumbers.ToArray());
        Assert.AreEqual(2, report.Results.Count);
        Assert.AreEqual(new RegistrySummary(3, 1), report.Registry);
        CollectionAssert.AreEqual(new[] { "1", "2" }, report.Results.Select(result => result.RequestNumber).ToArray());
        Assert.AreEqual(1, report.Results[0].Conflicts.Count);
        Assert.AreEqual(1, report.Results[1].Conflicts.Count);
        Assert.IsFalse(report.Results.Any(result => result.RequestNumber == "3"));
    }

    [TestMethod]
    public void Export_WritesFreeNumbersOnTheSecondSheetWithoutChangingTheFirst()
    {
        using var directory = new XlsxReportExporterTests.ExportDirectory();
        string path = directory.File("registry.xlsx");
        string output = directory.File("report.xlsx");
        WriteRegistry(path, sheet =>
        {
            WriteValidRow(sheet, 2, 1003, start: "01.06.2026 10:00", end: "02.06.2026 10:00");
            WriteValidRow(sheet, 3, 1005, start: "01.06.2026 10:00", end: "02.06.2026 10:00");
            WriteValidRow(sheet, 4, 1006, start: "01.06.2026 10:00", end: "02.06.2026 10:00");
            WriteValidRow(sheet, 5, 1008, start: "10.06.2026 10:00", end: "11.06.2026 10:00");
        });
        var parsed = parser.ParseExistingRequests(path, "Реестр");
        var report = service.CheckRegistry(parsed.Rows);

        exporter.SaveSimplified(report, parsed.SourceSheet!, output);
        using (var skipped = new XLWorkbook(output))
        {
            Assert.AreEqual(1, skipped.Worksheets.Count);
            Assert.IsFalse(skipped.Worksheets.Any(sheet => sheet.Name == "Свободные номера"));
            Assert.AreEqual("Причина конфликта", skipped.Worksheet("Реестр").Cell(1, 9).GetString());
        }

        exporter.SaveSimplified(report, parsed.SourceSheet!, output, includeFreeNumbers: true);

        using var workbook = new XLWorkbook(output);
        Assert.AreEqual(2, workbook.Worksheets.Count);
        var first = workbook.Worksheet("Реестр");
        Assert.AreEqual("Номер Заявки", first.Cell(1, 1).GetString());
        Assert.AreEqual("Причина конфликта", first.Cell(1, 9).GetString());
        Assert.AreEqual(5, first.LastRowUsed()!.RowNumber());
        AssertExportedFreeNumbers(workbook.Worksheet("Свободные номера"), [1004L, 1007L]);
    }

    [TestMethod]
    public void Export_WritesNotificationWhenNoFreeNumbersExist()
    {
        using var directory = new XlsxReportExporterTests.ExportDirectory();
        string path = directory.File("registry.xlsx");
        string output = directory.File("report.xlsx");
        WriteRegistry(path, sheet =>
        {
            WriteValidRow(sheet, 2, 1);
            WriteValidRow(sheet, 3, 2);
            WriteValidRow(sheet, 4, 3);
        });
        var parsed = parser.ParseExistingRequests(path, "Реестр");
        var report = service.CheckRegistry(parsed.Rows);

        exporter.SaveSimplified(report, parsed.SourceSheet!, output, includeFreeNumbers: true);

        using var workbook = new XLWorkbook(output);
        Assert.AreEqual("Свободные номера не найдены", workbook.Worksheet("Свободные номера").Cell(1, 1).GetString());
        Assert.AreEqual(1, workbook.Worksheet("Свободные номера").LastRowUsed()!.RowNumber());
    }

    [TestMethod]
    public void Export_WorksWhenFreeNumbersExistWithoutRequestConflicts()
    {
        using var directory = new XlsxReportExporterTests.ExportDirectory();
        string path = directory.File("registry.xlsx");
        string output = directory.File("report.xlsx");
        WriteRegistry(path, sheet =>
        {
            WriteValidRow(sheet, 2, 10, email: "one@example.test");
            WriteValidRow(sheet, 3, 12, email: "two@example.test");
        });
        var parsed = parser.ParseExistingRequests(path, "Реестр");
        var report = service.CheckRegistry(parsed.Rows);

        Assert.IsEmpty(report.Results);
        CollectionAssert.AreEqual(new[] { 11L }, report.FreeRequestNumbers!.ListedNumbers.ToArray());
        exporter.SaveSimplified(report, parsed.SourceSheet!, output, includeFreeNumbers: true);

        using var workbook = new XLWorkbook(output);
        var first = workbook.Worksheet("Реестр");
        Assert.AreEqual(1, first.LastRowUsed()!.RowNumber());
        AssertExportedFreeNumbers(workbook.Worksheet("Свободные номера"), [11L]);
    }

    [TestMethod]
    public void Export_UsesCompactRangesWhenTheListExceedsExcelSheetCapacity()
    {
        using var directory = new XlsxReportExporterTests.ExportDirectory();
        string path = directory.File("registry.xlsx");
        string output = directory.File("report.xlsx");
        WriteRegistry(path, sheet =>
        {
            WriteValidRow(sheet, 2, 1);
            WriteValidRow(sheet, 3, 2_000_000);
        });
        var parsed = parser.ParseExistingRequests(path, "Реестр");
        var report = service.CheckRegistry(parsed.Rows);

        Assert.IsTrue(report.FreeRequestNumbers!.RequiresCompactExport);
        Assert.AreEqual(1_999_998, report.FreeRequestNumbers.FreeCount);
        exporter.SaveSimplified(report, parsed.SourceSheet!, output, includeFreeNumbers: true);

        using var workbook = new XLWorkbook(output);
        var free = workbook.Worksheet("Свободные номера");
        Assert.AreEqual("Начало диапазона", free.Cell(1, 1).GetString());
        Assert.AreEqual("Конец диапазона", free.Cell(1, 2).GetString());
        Assert.AreEqual("Количество свободных номеров", free.Cell(1, 3).GetString());
        Assert.AreEqual(2d, free.Cell(2, 1).GetDouble());
        Assert.AreEqual(1_999_999d, free.Cell(2, 2).GetDouble());
        Assert.AreEqual(1_999_998d, free.Cell(2, 3).GetDouble());
        Assert.AreEqual(2, free.LastRowUsed()!.RowNumber());
    }

    [TestMethod]
    public void TwoFileMode_DoesNotSearchOrExportFreeNumbers()
    {
        using var directory = new XlsxReportExporterTests.ExportDirectory();
        string input = directory.File("input.xlsx");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "date-times.xlsx"), input);
        string output = directory.File("result.xlsx");
        var requests = parser.ParseRequestsToCheck(input, "Проверка");
        var history = parser.ParseExistingRequests(input, "История");
        var report = service.Check(requests.Rows, history.Rows);

        Assert.IsNull(report.Registry);
        Assert.IsNull(report.FreeRequestNumbers);
        exporter.SaveSimplified(report, requests.SourceSheet!, output);

        using var workbook = new XLWorkbook(output);
        CollectionAssert.AreEqual(new[] { "Проверка", "История" },
            workbook.Worksheets.Select(sheet => sheet.Name).ToArray());
        Assert.IsFalse(workbook.Worksheets.Any(sheet => sheet.Name == "Свободные номера"));
    }

    [TestMethod]
    public void Find_IgnoresParentRequestColumnAndKeepsOriginalNumberText()
    {
        using var directory = new XlsxReportExporterTests.ExportDirectory();
        string path = directory.File("parent.xlsx");
        WriteRegistry(path, sheet =>
        {
            sheet.Cell(1, 7).Value = "Родительская Заявка";
            WriteValidRow(sheet, 2, 1);
            sheet.Cell(2, 1).Value = "001";
            sheet.Cell(2, 7).Value = 2;
            WriteValidRow(sheet, 3, 3);
            sheet.Cell(3, 7).Value = 2;
        });

        var parsed = parser.ParseExistingRequests(path, "Реестр");
        var report = service.CheckRegistry(parsed.Rows);

        Assert.AreEqual("001", parsed.Rows[0].Record.RequestNumber);
        CollectionAssert.AreEqual(new[] { 2L }, report.FreeRequestNumbers!.ListedNumbers.ToArray());
    }

    [TestMethod]
    public void Find_HandlesThirtyThousandRegistryRows()
    {
        var rows = Enumerable.Range(1, 30_000)
            .Select(index => new ValidatedRow<ExistingRequest>(
                new ExistingRequest(index == 15_000 ? "" : (index * 2).ToString(), "Услуга",
                    new DateTime(2026, 6, 1), new DateTime(2026, 6, 30), "Обработана",
                    $"user{index}@example.test", index + 1), [], null))
            .ToArray();

        var watch = Stopwatch.StartNew();
        var report = service.CheckRegistry(rows);
        watch.Stop();

        Assert.AreEqual(2, report.FreeRequestNumbers!.Minimum);
        Assert.AreEqual(60_000, report.FreeRequestNumbers.Maximum);
        Assert.AreEqual(30_000, report.FreeRequestNumbers.FreeCount);
        Assert.HasCount(1, report.FreeRequestNumbers.InvalidNumbers);
        Assert.IsTrue(report.FreeRequestNumbers.RequiresCompactDisplay);
        Assert.IsTrue(watch.Elapsed < TimeSpan.FromSeconds(5));
    }

    [TestMethod]
    public void CopyText_UsesNewLinesForNumbersAndCompactRangesForLargeGaps()
    {
        var list = FreeRequestNumberFinder.Find(["10", "15", "12"]);
        Assert.AreEqual("11" + Environment.NewLine + "13" + Environment.NewLine + "14", list.CopyText);

        var empty = FreeRequestNumberFinder.Find(["1", "2"]);
        Assert.AreEqual(FreeRequestNumberSearchResult.NoFreeNumbersMessage, empty.CopyText);

        var invalid = FreeRequestNumberFinder.Find(["abc"]);
        Assert.AreEqual(FreeRequestNumberSearchResult.NoValidNumbersMessage, invalid.CopyText);

        var compact = FreeRequestNumberFinder.Find(["1", "20000"]);
        Assert.IsTrue(compact.RequiresCompactDisplay);
        Assert.AreEqual($"2\t19999\t19998", compact.CopyText);
        Assert.IsFalse(compact.CopyText.Contains(Environment.NewLine + "3"));
    }

    [TestMethod]
    [DataRow(1)]
    [DataRow(9)]
    [DataRow(10)]
    [DataRow(11)]
    [DataRow(100)]
    [DataRow(1885)]
    public void Export_WritesFreeNumbersInTenColumnsWithoutLossOrDuplicates(int freeCount)
    {
        using var directory = new XlsxReportExporterTests.ExportDirectory();
        string path = directory.File("registry.xlsx");
        string output = directory.File("report.xlsx");
        WriteRegistry(path, sheet =>
        {
            WriteValidRow(sheet, 2, 1);
            WriteValidRow(sheet, 3, freeCount + 2);
        });
        var parsed = parser.ParseExistingRequests(path, "Реестр");
        var report = service.CheckRegistry(parsed.Rows);
        long[] expected = Enumerable.Range(2, freeCount).Select(number => (long)number).ToArray();

        CollectionAssert.AreEqual(expected, report.FreeRequestNumbers!.ListedNumbers.ToArray());
        exporter.SaveSimplified(report, parsed.SourceSheet!, output, includeFreeNumbers: true);

        using var workbook = new XLWorkbook(output);
        Assert.AreEqual("Номер Заявки", workbook.Worksheet("Реестр").Cell(1, 1).GetString());
        AssertExportedFreeNumbers(workbook.Worksheet("Свободные номера"), expected);
    }

    private static void AssertExportedFreeNumbers(IXLWorksheet sheet, long[] expected)
    {
        Assert.AreEqual(FreeRequestNumberSearchResult.SheetTitle, sheet.Cell(1, 1).GetString());
        Assert.AreEqual(1, sheet.SheetView.SplitRow);
        double width = sheet.Column(1).Width;
        for (int column = 1; column <= FreeRequestNumberSearchResult.ExportColumns; column++)
        {
            Assert.AreEqual(width, sheet.Column(column).Width);
            Assert.AreEqual(XLAlignmentHorizontalValues.Center, sheet.Column(column).Style.Alignment.Horizontal);
        }

        var actual = new List<long>();
        int lastRow = Math.Max(2, sheet.LastRowUsed()?.RowNumber() ?? 1);
        bool seenEmpty = false;
        for (int row = 2; row <= lastRow; row++)
        {
            for (int column = 1; column <= FreeRequestNumberSearchResult.ExportColumns; column++)
            {
                IXLCell cell = sheet.Cell(row, column);
                if (cell.IsEmpty())
                {
                    seenEmpty = true;
                    continue;
                }

                Assert.IsFalse(seenEmpty, "Пустая ячейка встретилась до конца списка свободных номеров.");
                actual.Add((long)cell.GetDouble());
            }
        }

        CollectionAssert.AreEqual(expected, actual.ToArray());
        Assert.AreEqual(expected.Length, actual.Distinct().Count());
        int expectedRows = expected.Length == 0 ? 1 : 1 + (expected.Length + FreeRequestNumberSearchResult.ExportColumns - 1) / FreeRequestNumberSearchResult.ExportColumns;
        Assert.AreEqual(expectedRows, lastRow);
        if (expected.Length % FreeRequestNumberSearchResult.ExportColumns != 0)
        {
            int filled = expected.Length % FreeRequestNumberSearchResult.ExportColumns;
            for (int column = filled + 1; column <= FreeRequestNumberSearchResult.ExportColumns; column++)
                Assert.IsTrue(sheet.Cell(lastRow, column).IsEmpty());
        }
    }

    private static void AssertMissing(string[] input, long[] expected)
    {
        var result = FreeRequestNumberFinder.Find(input);
        Assert.IsTrue(result.HasValidNumbers);
        CollectionAssert.AreEqual(expected, result.ListedNumbers.ToArray());
        Assert.AreEqual(expected.Length, result.FreeCount);
        CollectionAssert.AreEqual(expected.Select(number => number.ToString()).ToArray(), result.DisplayItems.ToArray());
        if (expected.Length == 0)
            Assert.AreEqual(FreeRequestNumberSearchResult.NoFreeNumbersMessage, result.StatusMessage);
    }

    private RequestCheckReport Check(string path) =>
        service.CheckRegistry(parser.ParseExistingRequests(path, "Реестр").Rows);

    internal static void WriteRegistry(string path, Action<IXLWorksheet> fill)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("Реестр");
        string[] headings = ["Номер Заявки", "Услуга", "Дата и время начала предоставления доступа",
            "Дата и время окончания предоставления доступа", "Статус", "Электронная почта пользователя"];
        for (int i = 0; i < headings.Length; i++)
            sheet.Cell(1, i + 1).Value = headings[i];
        fill(sheet);
        workbook.SaveAs(path);
    }

    internal static void WriteValidRow(IXLWorksheet sheet, int row, int number, string status = "Обработана",
        string email = "user@example.test", string start = "01.06.2026 10:00", string end = "30.06.2026 10:00")
    {
        sheet.Cell(row, 1).Value = number;
        sheet.Cell(row, 2).Value = "Услуга";
        sheet.Cell(row, 3).Value = start;
        sheet.Cell(row, 4).Value = end;
        sheet.Cell(row, 5).Value = status;
        sheet.Cell(row, 6).Value = email;
    }
}
