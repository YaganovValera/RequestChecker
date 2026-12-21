using ClosedXML.Excel;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using RequestChecker.Core;

namespace RequestChecker.Tests;

[TestClass]
public sealed class SimplifiedReportExporterTests
{
    [TestMethod]
    public void SaveSimplified_PreservesSourceCellsAndReusesBothOptionalColumns()
    {
        using var directory = new XlsxReportExporterTests.ExportDirectory();
        string input = directory.File("original.xlsx");
        string output = directory.File("result.xlsx");
        var start = new DateTime(2026, 6, 12, 0, 0, 0);
        var end = new DateTime(2026, 6, 12, 13, 30, 0);
        using (var workbook = new XLWorkbook())
        {
            var sheet = workbook.AddWorksheet("Входящие");
            string[] headings = ["Примечание", "Услуга", "  РЕЗУЛЬТАТ\nпроверки  ",
                "Дата и время начала предоставления доступа", "Дата и время окончания предоставления доступа",
                "Наименование ОИВ", "Наименование подвед. орг.", "Инициатор", "Электронная почта пользователя",
                "", "Лицевой счёт", "Результат проверки", "Конфликтующие   заявки", "Флаг"];
            for (int i = 0; i < headings.Length; i++)
                sheet.Cell(3, i + 1).Value = headings[i];

            foreach (int row in new[] { 5, 9 })
            {
                sheet.Cell(row, 2).Value = "  Сервис тестирования  ";
                sheet.Cell(row, 3).Value = "исходный статус";
                sheet.Cell(row, 4).Value = start;
                sheet.Cell(row, 4).Style.DateFormat.Format = "dd.mm.yyyy hh:mm:ss";
                sheet.Cell(row, 5).Value = "12.06.2026 13:30";
                sheet.Cell(row, 6).Value = "Орган";
                sheet.Cell(row, 7).Value = "Подразделение";
                sheet.Cell(row, 8).Value = "Инициатор";
                sheet.Cell(row, 9).Value = $"user{row}@example.test";
                sheet.Cell(row, 11).Value = row;
                sheet.Cell(row, 11).Style.NumberFormat.Format = "000000";
                sheet.Cell(row, 12).Value = "лишний старый результат";
                sheet.Cell(row, 13).Value = "устаревший номер";
                sheet.Cell(row, 14).Value = true;
            }

            sheet.Cell(5, 1).Value = "=1+2";
            sheet.Cell(9, 1).Value = XLError.DivisionByZero;
            sheet.Cell(9, 4).Value = "ошибочная дата";
            sheet.Cell(5, 10).FormulaA1 = "2+3";
            workbook.AddWorksheet("Другой лист").Cell("A1").FormulaA1 = "1+2";
            workbook.SaveAs(input);
        }

        byte[] sourceBytes = File.ReadAllBytes(input);
        var validation = new RequestSheetParser(new ExcelWorkbookReader()).ParseRequestsToCheck(input, "Входящие");
        var history = new[] { "00000012", "00000003" }.Select((number, index) => new ValidatedRow<ExistingRequest>(
            new ExistingRequest(number, "сервис тестирования", start, end, "Создана", "user5@example.test", index + 2),
            [], null)).ToArray();
        var report = new RequestCheckService().Check(validation.Rows, history);

        new XlsxReportExporter().SaveSimplified(report with { Results = report.Results.Reverse().ToArray() },
            validation.SourceSheet!, output);

        CollectionAssert.AreEqual(sourceBytes, File.ReadAllBytes(input));
        using var reopened = new XLWorkbook(output);
        Assert.AreEqual(2, reopened.Worksheets.Count);
        Assert.AreEqual("1+2", reopened.Worksheet("Другой лист").Cell("A1").FormulaA1);
        var result = reopened.Worksheet("Входящие");
        Assert.AreEqual(14, result.LastColumnUsed()!.ColumnNumber());
        Assert.AreEqual(3, result.FirstRowUsed()!.RowNumber());
        Assert.AreEqual(9, result.LastRowUsed()!.RowNumber());
        Assert.IsTrue(result.Row(6).IsEmpty());
        Assert.AreEqual("  РЕЗУЛЬТАТ\nпроверки  ", result.Cell("C3").GetString());
        Assert.AreEqual("Результат проверки", result.Cell("L3").GetString());
        Assert.AreEqual("Конфликтующие   заявки", result.Cell("M3").GetString());
        Assert.AreEqual("Флаг", result.Cell("N3").GetString());
        Assert.AreEqual("Конфликт найден", result.Cell("C5").GetString());
        Assert.AreEqual("Конфликт найден", result.Cell("L5").GetString());
        Assert.AreEqual("00000012\n00000003", result.Cell("M5").GetString().ReplaceLineEndings("\n"));
        Assert.IsTrue(result.Cell("M5").Style.Alignment.WrapText);
        Assert.AreEqual("Некорректные данные", result.Cell("C9").GetString());
        Assert.IsTrue(result.Cell("M9").IsEmpty());
        Assert.AreEqual("=1+2", result.Cell("A5").GetString());
        Assert.IsFalse(result.Cell("A5").HasFormula);
        Assert.AreEqual(XLError.DivisionByZero, result.Cell("A9").GetError());
        Assert.AreEqual("  Сервис тестирования  ", result.Cell("B5").GetString());
        Assert.AreEqual(start, result.Cell("D5").GetDateTime());
        Assert.AreEqual("12.06.2026 13:30", result.Cell("E5").GetString());
        Assert.AreEqual("ошибочная дата", result.Cell("D9").GetString());
        Assert.AreEqual(5d, result.Cell("K5").GetDouble());
        Assert.AreEqual("000005", result.Cell("K5").GetFormattedString());
        Assert.IsTrue(result.Cell("N5").GetBoolean());
        Assert.AreEqual("2+3", result.Cell("J5").FormulaA1);
    }

    [TestMethod]
    [DataRow("xls")]
    [DataRow("xlsx")]
    public void SaveSimplified_AppendsNewColumnsAndKeepsAdditionalInputFields(string format)
    {
        using var directory = new XlsxReportExporterTests.ExportDirectory();
        string input = Path.Combine(AppContext.BaseDirectory, "Fixtures", $"validation.{format}");
        string output = directory.File("result.xlsx");
        var requests = new RequestSheetParser(new ExcelWorkbookReader()).ParseRequestsToCheck(input, "Проверка");
        var report = new RequestCheckService().Check(requests.Rows, []);
        var source = requests.SourceSheet!;

        new XlsxReportExporter().SaveSimplified(report, source, output);

        using var reopened = new XLWorkbook(output);
        Assert.AreEqual(format == "xls" ? 1 : 7, reopened.Worksheets.Count);
        var sheet = reopened.Worksheet("Проверка");
        int originalColumns = source.Rows.Max(row => row.Cells.Count);
        int headerRow = source.Rows[0].SourceRowNumber;
        Assert.AreEqual("Результат проверки", sheet.Cell(headerRow, originalColumns + 1).GetString());
        Assert.AreEqual("Конфликтующие заявки", sheet.Cell(headerRow, originalColumns + 2).GetString());
        Assert.AreEqual("Комментарий", sheet.Cell(headerRow, 2).GetString());
        Assert.AreEqual("Первая копия", sheet.Cell(5, 2).GetString());
        foreach (CheckResult row in report.Results)
        {
            Assert.AreEqual(CheckStatusText.Label(row.Status), sheet.Cell(row.SourceRowNumber, originalColumns + 1).GetString());
            Assert.IsTrue(sheet.Cell(row.SourceRowNumber, originalColumns + 2).IsEmpty());
        }
    }

    [TestMethod]
    public void SaveSimplified_RejectsUnrelatedResultsWithoutReplacingDestination()
    {
        using var directory = new XlsxReportExporterTests.ExportDirectory();
        string path = directory.File("previous.xlsx");
        File.WriteAllText(path, "previous report");
        string input = Path.Combine(AppContext.BaseDirectory, "Fixtures", "validation.xls");
        var requests = new RequestSheetParser(new ExcelWorkbookReader()).ParseRequestsToCheck(input, "Проверка");
        var report = new RequestCheckService().Check(requests.Rows, []);
        CheckResult[] unrelated = report.Results.ToArray();
        unrelated[0] = unrelated[0] with { Request = unrelated[0].Request with { SourceRowNumber = 100 } };

        Assert.ThrowsExactly<InvalidOperationException>(() => new XlsxReportExporter().SaveSimplified(
            report with { Results = unrelated }, requests.SourceSheet!, path));

        Assert.AreEqual("previous report", File.ReadAllText(path));
        CollectionAssert.AreEqual(new[] { path }, Directory.GetFiles(directory.Path));
    }
}
