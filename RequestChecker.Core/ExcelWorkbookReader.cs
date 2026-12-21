using System.Security;
using System.Security.Cryptography;
using System.Text;
using ExcelDataReader;

namespace RequestChecker.Core;

public sealed class ExcelWorkbookReader
{
    static ExcelWorkbookReader()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public IReadOnlyList<ExcelSheet> Read(string path) =>
        ReadWorkbook(path, reader => ReadSheets(reader, sheet => new ExcelSheet(sheet.Name, CountRows(sheet))));

    public IReadOnlyList<string> ReadSheetNames(string path, CancellationToken cancellationToken = default) =>
        ReadWorkbook(path, reader => ReadSheets(reader, sheet => sheet.Name, cancellationToken), cancellationToken);

    public IReadOnlyList<ExcelRow> ReadSheet(string path, string sheetName, CancellationToken cancellationToken = default)
        => ReadSheet(path, sheetName, preserveNumberFormats: false, cancellationToken);

    internal ExcelSheetSnapshot ReadSnapshot(string path, string sheetName, CancellationToken cancellationToken)
    {
        string fullPath = Path.GetFullPath(path);
        byte[] fingerprint = [];
        var rows = ReadSheet(fullPath, sheetName, preserveNumberFormats: true, cancellationToken, stream =>
        {
            fingerprint = SHA256.HashData(stream);
            stream.Position = 0;
        });
        return new ExcelSheetSnapshot(sheetName, rows, fullPath, fingerprint);
    }

    private IReadOnlyList<ExcelRow> ReadSheet(string path, string sheetName, bool preserveNumberFormats,
        CancellationToken cancellationToken, Action<FileStream>? fingerprintSource = null)
    {
        return ReadWorkbook(path, reader =>
        {
            if (reader.ResultsCount > 0)
            {
                do
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (string.Equals(reader.Name, sheetName, StringComparison.Ordinal))
                        return ReadRows(reader, preserveNumberFormats, cancellationToken);
                }
                while (reader.NextResult());
            }

            throw new ExcelReadException($"Лист «{sheetName}» не найден. Загрузите файл заново.");
        }, cancellationToken, fingerprintSource);
    }

    private static T ReadWorkbook<T>(string path, Func<IExcelDataReader, T> read,
        CancellationToken cancellationToken = default, Action<FileStream>? fingerprintSource = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(path))
            throw new ExcelReadException("Укажите файл Excel.");

        string extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension is not (".xls" or ".xlsx"))
            throw new ExcelReadException("Поддерживаются только файлы XLS и XLSX.");

        using FileStream stream = OpenFile(path, fingerprintSource is null ? FileShare.ReadWrite : FileShare.Read);
        try
        {
            fingerprintSource?.Invoke(stream);
            cancellationToken.ThrowIfCancellationRequested();
            var configuration = new ExcelReaderConfiguration { SinglePassMode = true };
            using IExcelDataReader reader = extension == ".xls"
                ? ExcelReaderFactory.CreateBinaryReader(stream, configuration)
                : ExcelReaderFactory.CreateOpenXmlReader(stream, configuration);

            return read(reader);
        }
        catch (Exception exception) when (exception is not (ExcelReadException or OperationCanceledException or OutOfMemoryException))
        {
            // Повреждённые книги могут вызывать ошибки на разных этапах чтения.
            throw new ExcelReadException(
                "Не удалось прочитать книгу Excel. Проверьте формат, целостность файла и наличие пароля.",
                exception);
        }
    }

    private static IReadOnlyList<T> ReadSheets<T>(IExcelDataReader reader, Func<IExcelDataReader, T> readSheet,
        CancellationToken cancellationToken = default)
    {
        if (reader.ResultsCount == 0)
            throw new ExcelReadException("В книге Excel нет листов.");

        List<T> sheets = [];
        do
        {
            cancellationToken.ThrowIfCancellationRequested();
            sheets.Add(readSheet(reader));
        }
        while (reader.NextResult());

        return sheets.AsReadOnly();
    }

    private static IReadOnlyList<ExcelRow> ReadRows(IExcelDataReader reader, bool preserveNumberFormats,
        CancellationToken cancellationToken)
    {
        List<ExcelRow> rows = [];
        int rowNumber = 0;
        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            rowNumber++;
            List<object?> cells = [];
            Dictionary<int, string>? numberFormats = null;
            bool hasData = false;
            for (int column = 0; column < reader.FieldCount; column++)
            {
                object? value = reader.GetValue(column) ?? reader.GetCellError(column);
                if (value is null or DBNull)
                    continue;

                while (cells.Count < column)
                    cells.Add(null);
                cells.Add(value);
                hasData |= value is not string text || !string.IsNullOrWhiteSpace(text);

                if ((value is DateTime || preserveNumberFormats && value is (double or int or TimeSpan))
                    && reader.GetNumberFormatString(column) is string format)
                    (numberFormats ??= []).Add(column, format);
            }

            if (hasData)
                rows.Add(new ExcelRow(rowNumber, cells.AsReadOnly()) { NumberFormats = numberFormats });
        }

        return rows.AsReadOnly();
    }

    private static FileStream OpenFile(string path, FileShare share)
    {
        try
        {
            return File.Open(path, FileMode.Open, FileAccess.Read, share);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new ExcelReadException("Файл не найден. Выберите его заново.", exception);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or SecurityException)
        {
            throw new ExcelReadException("Нет доступа к файлу.", exception);
        }
        catch (Exception exception) when (exception is IOException or ArgumentException or NotSupportedException)
        {
            throw new ExcelReadException("Не удалось открыть файл. Проверьте путь и доступность файла.", exception);
        }
    }

    private static int CountRows(IExcelDataReader reader)
    {
        int rows = 0;
        while (reader.Read())
        {
            for (int column = 0; column < reader.FieldCount; column++)
            {
                if (reader.GetValue(column) is null or DBNull or "")
                    continue;

                rows++;
                break;
            }
        }

        return rows;
    }
}
