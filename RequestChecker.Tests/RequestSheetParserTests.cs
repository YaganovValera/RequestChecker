using System.Globalization;
using ClosedXML.Excel;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using RequestChecker.Core;

namespace RequestChecker.Tests;

[TestClass]
public sealed class RequestSheetParserTests
{
    private readonly RequestSheetParser parser = new(new ExcelWorkbookReader());

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ParseDates_KeepsTextInXlsxCellsFormattedAsDates(bool registry)
    {
        string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.xlsx");
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ru-RU");
            string[] headers = registry
                ? ["Услуга", "Дата и время начала предоставления доступа", "Дата и время окончания предоставления доступа",
                    "Электронная почта пользователя", "Номер заявки", "Статус"]
                : ["Услуга", "Дата и время начала предоставления доступа", "Дата и время окончания предоставления доступа",
                    "Электронная почта пользователя", "Наименование ОИВ", "Наименование подвед. орг.", "Инициатор"];
            using (var workbook = new XLWorkbook())
            {
                var sheet = workbook.AddWorksheet("Данные");
                for (int column = 0; column < headers.Length; column++)
                    sheet.Cell(1, column + 1).Value = headers[column];
                for (int row = 2; row <= 3; row++)
                {
                    sheet.Cell(row, 1).Value = "Услуга";
                    sheet.Cell(row, 4).Value = "user@example.test";
                    for (int column = 5; column <= headers.Length; column++)
                        sheet.Cell(row, column).Value = "120" + row;
                }
                sheet.Range("B2:C3").Value = new DateTime(2026, 10, 10, 9, 0, 0);
                sheet.Range("B2:C3").Style.DateFormat.Format = "dd.mm.yyyy hh:mm:ss";
                workbook.SaveAs(path);
            }

            const string invalidDate = "10.10.2026 09:00:00 +04:00";
            using (var document = SpreadsheetDocument.Open(path, true))
            {
                var sheet = document.WorkbookPart!.WorksheetParts.Single().Worksheet;
                foreach (var (address, value) in new[]
                {
                    ("B2", "10.10.2026 09:00"), ("C2", "16.10.2026 09:00:01"),
                    ("B3", invalidDate), ("C3", "16.10.2026 09:00:01")
                })
                {
                    var cell = sheet.Descendants<Cell>().Single(item => item.CellReference?.Value == address);
                    cell.DataType = CellValues.String;
                    cell.CellValue = new CellValue(value);
                }
            }

            if (registry)
            {
                var rows = parser.ParseExistingRequests(path, "Данные").Rows;
                AssertParsed(rows[0].Record.StartDate, rows[0].Record.EndDate, rows[0].Errors,
                    rows[1].Record.StartDate, rows[1].InvalidRowValues);
            }
            else
            {
                var rows = parser.ParseRequestsToCheck(path, "Данные").Rows;
                AssertParsed(rows[0].Record.StartDate, rows[0].Record.EndDate, rows[0].Errors,
                    rows[1].Record.StartDate, rows[1].InvalidRowValues);
            }

            static void AssertParsed(DateTime? start, DateTime? end, IReadOnlyList<string> errors,
                DateTime? invalidStart, IReadOnlyDictionary<string, object?>? invalidValues)
            {
                Assert.IsEmpty(errors);
                Assert.AreEqual(new DateTime(2026, 10, 10, 9, 0, 0), start);
                Assert.AreEqual(new DateTime(2026, 10, 16, 9, 0, 1), end);
                Assert.AreEqual(DateTimeKind.Unspecified, start!.Value.Kind);
                Assert.IsNull(invalidStart);
                Assert.AreEqual(invalidDate, invalidValues!["Дата и время начала предоставления доступа"]);
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            File.Delete(path);
        }
    }

    [TestMethod]
    [DataRow("xls")]
    [DataRow("xlsx")]
    public void ParseRequests_MapsReorderedHeadersAndPreservesPhysicalRows(string format)
    {
        var result = ParseRequests(format);

        Assert.IsEmpty(result.StructureErrors);
        Assert.AreEqual(9, result.TotalCount);
        Assert.AreEqual(2, result.ValidCount);
        Assert.AreEqual(7, result.InvalidCount);
        CollectionAssert.AreEqual(new[] { 5, 7, 8, 10, 11, 13, 14, 17, 18 },
            result.Rows.Select(row => row.Record.SourceRowNumber).ToArray());
        var entry = result.Rows[0].Record;
        Assert.AreEqual("Тестовая услуга", entry.Service);
        Assert.AreEqual("Орган 1", entry.ExecutiveAuthority);
        Assert.AreEqual("Организация 1", entry.SubordinateOrganization);
        Assert.AreEqual("Инициатор 1", entry.Initiator);
        Assert.AreEqual("tester@example.test", entry.UserEmail);
    }

    [TestMethod]
    [DataRow("xls")]
    [DataRow("xlsx")]
    public void ParseExisting_MapsReorderedColumnsAndKeepsRequestNumbersAsStrings(string format)
    {
        var result = parser.ParseExistingRequests(Fixture(format), "История");

        Assert.IsEmpty(result.StructureErrors);
        Assert.AreEqual(4, result.TotalCount);
        Assert.AreEqual(2, result.ValidCount);
        Assert.AreEqual(2, result.InvalidCount);
        CollectionAssert.AreEqual(new[] { 3, 6, 8, 9 }, result.Rows.Select(row => row.Record.SourceRowNumber).ToArray());
        Assert.AreEqual(new ExistingRequest("0007", "Услуга 1",
            new DateTime(2025, 3, 30, 2, 15, 20), new DateTime(2025, 3, 30, 3, 40, 50),
            "Создана", "first@example.test", 3), result.Rows[0].Record);
        Assert.AreEqual("2048", result.Rows[1].Record.RequestNumber);
        Assert.AreEqual("Закрыта", result.Rows[1].Record.Status);
        Assert.AreEqual("Заявка № 2048, строка 6: отсутствует время начала предоставления доступа.",
            result.Rows[1].Errors.Single());
        var errors = result.Rows[2].Errors;
        Assert.AreEqual(3, errors.Count);
        Assert.IsTrue(errors.Any(error => error.Contains("Номер Заявки")));
        Assert.IsTrue(errors.Any(error => error.Contains("некорректный адрес")));
        Assert.IsTrue(errors.Any(error => error.Contains("Дата и время окончания")));
        Assert.IsEmpty(result.Rows[3].Errors);
    }

    [TestMethod]
    [DataRow("xls")]
    [DataRow("xlsx")]
    public void ParseRequests_RequiresTimeInTextAndAcceptsBothDateTimeFormats(string format)
    {
        var result = ParseRequests(format);

        Assert.AreEqual(new DateTime(2025, 3, 30, 2, 15, 20), result.Rows[0].Record.StartDate);
        Assert.AreEqual(DateTimeKind.Unspecified, result.Rows[0].Record.StartDate!.Value.Kind);
        Assert.AreEqual(new DateTime(2025, 3, 30, 3, 40, 50), result.Rows[0].Record.EndDate);
        Assert.AreEqual(new DateTime(2025, 3, 31, 9, 14, 15), result.Rows[1].Record.StartDate);
        Assert.AreEqual(new DateTime(2025, 3, 31, 10, 20, 0), result.Rows[1].Record.EndDate);
        Assert.IsNull(result.Rows[2].Record.StartDate);
        Assert.IsNull(result.Rows[2].Record.EndDate);
        CollectionAssert.AreEqual(new[]
        {
            "Строка 8: отсутствует время начала предоставления доступа.",
            "Строка 8: отсутствует время окончания предоставления доступа."
        }, result.Rows[2].Errors.ToArray());
    }

    [TestMethod]
    [DataRow("xls")]
    [DataRow("xlsx")]
    public void ParseExisting_UsesNativeCellFormatAndDistinguishesMidnightFromMissingTime(string format)
    {
        string path = DateFixture(format);
        var result = parser.ParseExistingRequests(path, "История");

        Assert.IsEmpty(result.StructureErrors);
        Assert.AreEqual(9, result.TotalCount);
        Assert.AreEqual(3, result.ValidCount);
        Assert.AreEqual("Заявка № 001234, строка 15: отсутствует время начала предоставления доступа.",
            result.Rows[0].Errors.Single());
        Assert.AreEqual("Заявка № 001235, строка 16: отсутствует время окончания предоставления доступа.",
            result.Rows[1].Errors.Single());
        foreach (int index in new[] { 2, 3, 7 })
        {
            Assert.IsEmpty(result.Rows[index].Errors);
            Assert.AreEqual(new DateTime(2025, 6, 12, 0, 0, 0), result.Rows[index].Record.StartDate);
            Assert.AreEqual(new DateTime(2025, 6, 13, 0, 0, 0), result.Rows[index].Record.EndDate);
        }
        CollectionAssert.Contains(result.Rows[4].Errors.ToArray(),
            "Строка 19: отсутствует время окончания предоставления доступа.");
        Assert.IsNull(result.Rows[5].Record.StartDate);
        Assert.AreEqual("Заявка № 001239, строка 20: отсутствует время начала предоставления доступа.",
            result.Rows[5].Errors.Single());
        Assert.AreEqual("Заявка № 001240, строка 21: отсутствует время начала предоставления доступа.",
            result.Rows[6].Errors.Single());
        StringAssert.Contains(result.Rows[8].Errors.Single(), "дата окончания раньше даты начала");
    }

    [TestMethod]
    [DataRow("xls")]
    [DataRow("xlsx")]
    public void ParseRequests_ReportsPhysicalRowForNativeDateWithoutTime(string format)
    {
        var result = parser.ParseRequestsToCheck(DateFixture(format), "Проверка");

        Assert.AreEqual("Строка 15: отсутствует время начала предоставления доступа.", result.Rows[0].Errors.Single());
        Assert.AreEqual("Строка 16: отсутствует время окончания предоставления доступа.", result.Rows[1].Errors.Single());
        Assert.IsEmpty(result.Rows[2].Errors);
        Assert.AreEqual(new DateTime(2025, 6, 12), result.Rows[2].Record.StartDate);
        StringAssert.Contains(result.Rows[8].Errors.Single(), "дата окончания раньше даты начала");
    }

    [TestMethod]
    [DataRow("xls")]
    [DataRow("xlsx")]
    public void ParseRequests_RetainsBadRecordsWithSpecificReasonsAndOriginalValues(string format)
    {
        var result = ParseRequests(format);

        StringAssert.Contains(result.Rows[3].Errors.Single(), "Наименование ОИВ");
        StringAssert.Contains(result.Rows[3].Errors.Single(), "не заполнено");
        if (format == "xls")
            Assert.AreEqual("  ", result.Rows[3].InvalidRowValues!["Наименование ОИВ"]);
        StringAssert.Contains(result.Rows[4].Errors.Single(), "некорректный адрес");
        StringAssert.Contains(result.Rows[5].Errors.Single(), "Дата и время начала");
        Assert.IsNull(result.Rows[5].Record.StartDate);
        Assert.AreEqual("31.02.2025",
            result.Rows[5].InvalidRowValues!["Дата и время начала предоставления доступа"]);
        Assert.HasCount(2, result.Rows[6].Errors);
        CollectionAssert.Contains(result.Rows[6].Errors.ToArray(), "Строка 14: отсутствует время окончания предоставления доступа.");
        Assert.IsEmpty(result.Rows[8].Errors);
    }

    [TestMethod]
    [DataRow("xls")]
    [DataRow("xlsx")]
    public void ParseRequests_FlagsBothCopiesAndKeepsOrder(string format)
    {
        var result = ParseRequests(format);

        var copies = result.Rows.Where(row => row.Errors.Any(error => error.Contains("Дубликат"))).ToArray();
        CollectionAssert.AreEqual(new[] { 5, 17 }, copies.Select(row => row.Record.SourceRowNumber).ToArray());
        StringAssert.Contains(copies[0].Errors.Single(), "17");
        StringAssert.Contains(copies[1].Errors.Single(), "5");
        Assert.AreEqual(copies[0].Record, copies[1].Record with { SourceRowNumber = 5 });
        Assert.IsEmpty(result.Rows.Single(row => row.Record.SourceRowNumber == 18).Errors);
    }

    [TestMethod]
    [DataRow("xls")]
    [DataRow("xlsx")]
    public void ParseRequests_ReportsMissingHeader(string format)
    {
        var result = parser.ParseRequestsToCheck(Fixture(format), "Пропуск");

        StringAssert.Contains(result.StructureErrors.Single(), "Инициатор");
        Assert.AreEqual(1, result.TotalCount);
        Assert.IsEmpty(result.Rows);
    }

    [TestMethod]
    [DataRow("xls")]
    [DataRow("xlsx")]
    public void ParseRequests_ReportsRepeatedHeadersIncludingAlias(string format)
    {
        var result = parser.ParseRequestsToCheck(Fixture(format), "Неоднозначный");

        Assert.HasCount(2, result.StructureErrors);
        StringAssert.Contains(result.StructureErrors[0], "«Услуга»");
        StringAssert.Contains(result.StructureErrors[0], "F, J");
        StringAssert.Contains(result.StructureErrors[1], "Наименование подведомственной организации");
        StringAssert.Contains(result.StructureErrors[1], "E, I");
        Assert.IsEmpty(result.Rows);
    }

    [TestMethod]
    [DataRow("Без данных", "нет строк с данными")]
    [DataRow("Пустой", "Лист пуст")]
    public void ParseRequests_ReportsEmptySheetOrMissingData(string sheet, string message)
    {
        var result = parser.ParseRequestsToCheck(Fixture("xlsx"), sheet);

        StringAssert.Contains(result.StructureErrors.Single(), message);
        Assert.AreEqual(0, result.TotalCount);
        Assert.IsEmpty(result.Rows);
    }

    [TestMethod]
    public void ReadSheet_ReportsUnknownSheet()
    {
        var reader = new ExcelWorkbookReader();

        var error = Assert.ThrowsExactly<ExcelReadException>(() => reader.ReadSheet(Fixture("xls"), "Несуществующий"));

        StringAssert.Contains(error.Message, "«Несуществующий» не найден");
    }

    private SheetValidationResult<RequestToCheck> ParseRequests(string format) =>
        parser.ParseRequestsToCheck(Fixture(format), "Проверка");

    private static string Fixture(string format) =>
        Path.Combine(AppContext.BaseDirectory, "Fixtures", $"validation.{format}");

    private static string DateFixture(string format) =>
        Path.Combine(AppContext.BaseDirectory, "Fixtures", $"date-times.{format}");
}
