using ClosedXML.Excel;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using RequestChecker.Core;

namespace RequestChecker.Tests;

[TestClass]
public sealed class FormattedWorkbookExportTests
{
    [TestMethod]
    [DataRow("none")]
    [DataRow("range")]
    [DataRow("table")]
    public void SaveSimplified_PreservesWorkbookAndExtendsExactlyOneFilter(string filter)
    {
        using var directory = new XlsxReportExporterTests.ExportDirectory();
        string input = directory.File("original.xlsx");
        string output = directory.File("result.xlsx");
        CreateWorkbook(input, filter);
        byte[] originalBytes = File.ReadAllBytes(input);
        ExcelSheetSnapshot source = ReadSnapshot(input);
        CheckResult[] results = [Result(3, CheckStatus.ConflictFound), Result(4, CheckStatus.NoConflict)];
        var exporter = new XlsxReportExporter();
        exporter.SaveSimplified(new RequestCheckReport(results, []), source, output);

        CollectionAssert.AreEqual(originalBytes, File.ReadAllBytes(input));
        using var reader = new XLWorkbook(output);
        using var original = new XLWorkbook(input);
        CollectionAssert.AreEqual(new[] { "Справочник", "Проверка", "Формулы" },
            reader.Worksheets.Select(sheet => sheet.Name).ToArray());
        var sheet = reader.Worksheet("Проверка");
        var before = original.Worksheet("Проверка");
        CollectionAssert.AreEqual(Enumerable.Range(2, 8).Select(col => before.Cell(2, col).GetString()).ToArray(),
            Enumerable.Range(2, 8).Select(col => sheet.Cell(2, col).GetString()).ToArray());
        Assert.AreEqual("SUM(2,3)", sheet.Cell("I3").FormulaA1);
        Assert.AreEqual("Проверка!I3+1", reader.Worksheet("Формулы").Cell("B2").FormulaA1);
        Assert.AreEqual("Сохранить", reader.Worksheet("Справочник").Cell("A1").GetString());
        Assert.AreEqual(before.Cell("C3").Style.DateFormat.Format, sheet.Cell("C3").Style.DateFormat.Format);
        Assert.AreEqual(before.Cell("C3").GetDateTime(), sheet.Cell("C3").GetDateTime());
        Assert.AreEqual(41d, sheet.Column(9).Width, 0.1);
        Assert.AreEqual(29d, sheet.Row(2).Height, 0.1);
        Assert.AreEqual(34d, sheet.Row(3).Height, 0.1);
        VerifyStyle(before.Cell("I2"), sheet.Cell("I2"));
        VerifyStyle(before.Cell("I2"), sheet.Cell("J2"));
        VerifyStyle(before.Cell("I2"), sheet.Cell("K2"));
        VerifyStyle(before.Cell("I3"), sheet.Cell("I3"));
        Assert.AreEqual(before.Cell("I3").Style.Font.FontName, sheet.Cell("J3").Style.Font.FontName);
        Assert.AreEqual(before.Cell("I3").Style.Border.BottomBorder, sheet.Cell("J3").Style.Border.BottomBorder);
        Assert.AreEqual(XLColor.FromHtml("#FCE8EB"), sheet.Cell("J3").Style.Fill.BackgroundColor);
        Assert.AreEqual(XLColor.FromHtml("#E2F3EA"), sheet.Cell("J4").Style.Fill.BackgroundColor);
        VerifyStyle(before.Cell("I3"), sheet.Cell("K3"));
        Assert.AreEqual("Результат проверки", sheet.Cell("J2").GetString());
        Assert.AreEqual("Конфликтующие заявки", sheet.Cell("K2").GetString());
        Assert.AreEqual("Конфликт найден", sheet.Cell("J3").GetString());
        Assert.AreEqual("000024\n000003", sheet.Cell("K3").GetString().ReplaceLineEndings("\n"));
        Assert.IsTrue(sheet.Cell("K3").Style.Alignment.WrapText);
        Assert.IsTrue(sheet.Cell("K4").IsEmpty());

        using var package = SpreadsheetDocument.Open(output, false);
        var part = FindWorksheet(package, "Проверка");
        if (filter == "table")
        {
            Table table = part.TableDefinitionParts.Single().Table;
            Assert.AreEqual("B2:K4", table.Reference!.Value);
            Assert.AreEqual("B2:K4", table.AutoFilter!.Reference!.Value);
            Assert.IsTrue(table.AutoFilter.Elements<FilterColumn>().Single(item => item.ColumnId!.Value == 9).HiddenButton!.Value);
            Assert.AreEqual("TableStyleMedium2", table.TableStyleInfo!.Name!.Value);
            Assert.AreEqual(10u, table.TableColumns!.Count!.Value);
            CollectionAssert.AreEqual(new[] { "Результат проверки", "Конфликтующие заявки" },
                table.TableColumns.Elements<TableColumn>().TakeLast(2).Select(column => column.Name!.Value).ToArray());
            Assert.IsEmpty(part.Worksheet.Elements<AutoFilter>().ToArray());
        }
        else
        {
            Assert.IsEmpty(part.TableDefinitionParts.ToArray());
            AutoFilter autoFilter = part.Worksheet.Elements<AutoFilter>().Single();
            Assert.AreEqual("B2:K4", autoFilter.Reference!.Value);
            Assert.IsTrue(autoFilter.Elements<FilterColumn>().Single(item => item.ColumnId!.Value == 9).HiddenButton!.Value);
            if (filter == "range")
                Assert.IsTrue(autoFilter.Elements<FilterColumn>().Any(item => item.ColumnId!.Value == 0));
        }

        string second = directory.File("updated.xlsx");
        exporter.SaveSimplified(new RequestCheckReport([Result(3, CheckStatus.NoConflict), Result(4, CheckStatus.UserNotFound)], []),
            ReadSnapshot(output), second);
        using var reread = new XLWorkbook(second);
        var updated = reread.Worksheet("Проверка");
        Assert.AreEqual(11, updated.LastColumnUsed()!.ColumnNumber());
        Assert.AreEqual("Конфликт не найден", updated.Cell("J3").GetString());
        Assert.AreEqual("Пользователь не найден", updated.Cell("J4").GetString());
        Assert.IsTrue(updated.Cell("K3").IsEmpty());
    }

    [TestMethod]
    public void SaveSimplified_RejectsChangedSourceWithIdenticalTimestampAndPreservesDestination()
    {
        using var directory = new XlsxReportExporterTests.ExportDirectory();
        string input = directory.File("original.xlsx");
        string output = directory.File("existing.xlsx");
        CreateWorkbook(input, "none");
        DateTime timestamp = File.GetLastWriteTimeUtc(input);
        var source = ReadSnapshot(input);
        using (var changed = new XLWorkbook(input))
        {
            changed.Worksheet("Проверка").Cell("B3").Value = "Другая услуга";
            changed.Save();
        }
        File.SetLastWriteTimeUtc(input, timestamp);
        File.WriteAllText(output, "previous output");

        var failure = Assert.ThrowsExactly<IOException>(() => new XlsxReportExporter().SaveSimplified(
            new RequestCheckReport([Result(3, CheckStatus.NoConflict), Result(4, CheckStatus.InvalidData)], []),
            source, output));
        StringAssert.Contains(failure.Message, "повторите проверку");
        Assert.AreEqual("previous output", File.ReadAllText(output));
    }

    private static void CreateWorkbook(string path, string filter)
    {
        using var workbook = new XLWorkbook();
        workbook.AddWorksheet("Справочник").Cell("A1").Value = "Сохранить";
        var sheet = workbook.AddWorksheet("Проверка");
        string[] names = ["Услуга", "Дата и время начала предоставления доступа",
            "Дата и время окончания предоставления доступа", "Наименование ОИВ", "Наименование подвед. орг.",
            "Инициатор", "Электронная почта пользователя", "Сумма"];
        for (int index = 0; index < names.Length; index++)
            sheet.Cell(2, index + 2).Value = names[index];

        for (int row = 3; row <= 4; row++)
        {
            sheet.Cell(row, 2).Value = "Услуга";
            sheet.Cell(row, 3).Value = new DateTime(2026, 6, 12, 0, 0, 0);
            sheet.Cell(row, 3).Style.DateFormat.Format = "dd.mm.yyyy hh:mm:ss";
            sheet.Cell(row, 4).Value = "12.06.2026 13:30";
            sheet.Cell(row, 5).Value = "Орган";
            sheet.Cell(row, 6).Value = "Организация";
            sheet.Cell(row, 7).Value = "Инициатор";
            sheet.Cell(row, 8).Value = $"user{row}@example.test";
            sheet.Cell(row, 9).FormulaA1 = "SUM(2,3)";
        }

        sheet.Row(2).Height = 29;
        sheet.Row(3).Height = 34;
        sheet.Column(9).Width = 41;
        sheet.Cell("I2").Style.Font.Bold = true;
        sheet.Cell("I2").Style.Fill.BackgroundColor = XLColor.Coral;
        sheet.Cell("I2").Style.Border.BottomBorder = XLBorderStyleValues.Double;
        sheet.Cell("I3").Style.Font.FontName = "Arial";
        sheet.Cell("I3").Style.Font.Italic = true;
        sheet.Cell("I3").Style.Fill.BackgroundColor = XLColor.Aqua;
        sheet.Cell("I3").Style.Border.BottomBorder = XLBorderStyleValues.Thick;
        if (filter == "range")
            sheet.Range("B2:I4").SetAutoFilter().Column(1).AddFilter("Услуга");
        if (filter == "table")
            sheet.Range("B2:I4").CreateTable("Requests").Theme = XLTableTheme.TableStyleMedium2;
        workbook.AddWorksheet("Формулы").Cell("B2").FormulaA1 = "Проверка!I3+1";
        workbook.SaveAs(path);
    }

    private static void VerifyStyle(IXLCell before, IXLCell after)
    {
        Assert.AreEqual(before.Style.Font.FontName, after.Style.Font.FontName);
        Assert.AreEqual(before.Style.Font.Bold, after.Style.Font.Bold);
        Assert.AreEqual(before.Style.Font.Italic, after.Style.Font.Italic);
        Assert.AreEqual(before.Style.Fill.BackgroundColor, after.Style.Fill.BackgroundColor);
        Assert.AreEqual(before.Style.Border.BottomBorder, after.Style.Border.BottomBorder);
    }

    private static WorksheetPart FindWorksheet(SpreadsheetDocument document, string name)
    {
        WorkbookPart workbook = document.WorkbookPart!;
        Sheet sheet = workbook.Workbook.Sheets!.Elements<Sheet>().Single(sheet => sheet.Name?.Value == name);
        return (WorksheetPart)workbook.GetPartById(sheet.Id!.Value!);
    }

    private static ExcelSheetSnapshot ReadSnapshot(string path)
    {
        var validation = new RequestSheetParser(new ExcelWorkbookReader()).ParseRequestsToCheck(path, "Проверка");
        Assert.IsEmpty(validation.StructureErrors);
        return validation.SourceSheet!;
    }

    private static CheckResult Result(int row, CheckStatus status)
    {
        var request = new RequestToCheck("Услуга", null, null, "", "", "", $"user{row}@example.test", row);
        IReadOnlyList<ConflictInfo> conflicts = status == CheckStatus.ConflictFound
            ? [new("000024", "Услуга", DateTime.Today, DateTime.Today), new("000003", "Услуга", DateTime.Today, DateTime.Today)]
            : [];
        return new CheckResult(request, status, [], conflicts, []);
    }
}
