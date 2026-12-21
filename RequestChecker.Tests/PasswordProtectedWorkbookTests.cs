using Microsoft.VisualStudio.TestTools.UnitTesting;
using ClosedXML.Excel;
using RequestChecker.Core;

namespace RequestChecker.Tests;

[TestClass]
public sealed class PasswordProtectedWorkbookTests
{
    [TestMethod]
    public void Read_RequiresCorrectPasswordAndParsesSelectedSheet()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "password-protected.xlsx");
        var reader = new ExcelWorkbookReader();
        Assert.IsFalse(Assert.ThrowsExactly<ExcelPasswordRequiredException>(() => reader.ReadSheetNames(path)).IncorrectPassword);
        Assert.IsTrue(Assert.ThrowsExactly<ExcelPasswordRequiredException>(() =>
            reader.ReadSheetNames(path, password: "wrong")).IncorrectPassword);

        const string password = "RequestChecker-Test-008";
        CollectionAssert.Contains(reader.ReadSheetNames(path, password: password).ToArray(), "Проверка");
        var result = new RequestSheetParser(reader).ParseRequestsToCheck(path, "Проверка", password: password);
        Assert.IsEmpty(result.StructureErrors);
        Assert.AreEqual(9, result.TotalCount);
    }

    [TestMethod]
    public void Export_UsesValidatedValuesFromEncryptedWorkbook()
    {
        string input = Path.Combine(AppContext.BaseDirectory, "Fixtures", "password-protected.xlsx");
        byte[] before = File.ReadAllBytes(input);
        var parsed = new RequestSheetParser(new ExcelWorkbookReader()).ParseRequestsToCheck(
            input, "Проверка", password: "RequestChecker-Test-008");
        Assert.IsTrue(parsed.SourceSheet!.IsEncrypted);
        var report = new RequestCheckService().Check(parsed.Rows, []);
        using var directory = new XlsxReportExporterTests.ExportDirectory();
        string output = directory.File("result.xlsx");
        new XlsxReportExporter().SaveSimplified(report, parsed.SourceSheet, output);

        using var workbook = new XLWorkbook(output);
        Assert.AreEqual(1, workbook.Worksheets.Count);
        var sheet = workbook.Worksheet("Проверка");
        Assert.AreEqual("Результат проверки", sheet.Cell("H1").GetString());
        foreach (var row in report.Results)
            Assert.AreEqual(CheckStatusText.Label(row.Status), sheet.Cell(row.SourceRowNumber, 8).GetString());
        CollectionAssert.AreEqual(before, File.ReadAllBytes(input));
    }
}
