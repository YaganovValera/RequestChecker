using Microsoft.VisualStudio.TestTools.UnitTesting;
using RequestChecker.Core;

[assembly: Parallelize(Scope = ExecutionScope.MethodLevel)]

namespace RequestChecker.Tests;

[TestClass]
public sealed class ExcelWorkbookReaderTests
{
    private readonly ExcelWorkbookReader reader = new();

    [TestMethod]
    [DataRow("sample.xls")]
    [DataRow("sample.xlsx")]
    public void Read_ReturnsSheetNamesAndCountsFilledRows(string filename)
    {
        IReadOnlyList<ExcelSheet> sheets = reader.Read(FixturePath(filename));

        CollectionAssert.AreEqual(
            new[] { new ExcelSheet("Заявки", 3), new ExcelSheet("Архив", 1), new ExcelSheet("Пустой", 0) },
            sheets.ToArray());
    }

    [TestMethod]
    public void Read_RejectsUnsupportedExtension()
    {
        ExcelReadException error = Assert.ThrowsExactly<ExcelReadException>(() => reader.Read("sample.csv"));

        StringAssert.Contains(error.Message, "Поддерживаются только файлы XLS и XLSX");
    }

    [TestMethod]
    public void Read_ReportsMissingFile()
    {
        ExcelReadException error = Assert.ThrowsExactly<ExcelReadException>(
            () => reader.Read(FixturePath("missing.xlsx")));

        StringAssert.Contains(error.Message, "Файл не найден");
    }

    [TestMethod]
    [DataRow(".xls")]
    [DataRow(".xlsx")]
    public void Read_ReportsInvalidWorkbook(string extension)
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + extension);
        File.WriteAllText(path, "This file is not an Excel workbook.");
        try
        {
            ExcelReadException error = Assert.ThrowsExactly<ExcelReadException>(() => reader.Read(path));

            StringAssert.Contains(error.Message, "Не удалось прочитать книгу Excel");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void Read_ReportsLockedFile()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".xlsx");
        File.Copy(FixturePath("sample.xlsx"), path);
        try
        {
            using FileStream heldOpen = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None);

            ExcelReadException error = Assert.ThrowsExactly<ExcelReadException>(() => reader.Read(path));

            StringAssert.Contains(error.Message, "Не удалось открыть файл");
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static string FixturePath(string filename) =>
        Path.Combine(AppContext.BaseDirectory, "Fixtures", filename);
}
