using System.Globalization;
using System.Security.Cryptography;
using ClosedXML.Excel;
using ExcelDataReader;
using static RequestChecker.Core.RequestSheetParser;

namespace RequestChecker.Core;

public sealed class XlsxReportExporter
{
    private const int MaxRows = 1_048_576;
    internal const int MaxColumns = 16_384;
    internal const int MaxTextLength = 32_767;
    private const string DateTimeFormat = "dd.mm.yyyy hh:mm:ss";
    internal const string ResultHeader = "Результат проверки";
    internal const string ConflictsHeader = "Конфликтующие заявки";
    private const string ConflictReasonHeader = "Причина конфликта";
    internal static string StatusColor(CheckStatus status) => status switch
    {
        CheckStatus.ConflictFound => "FCE8EB",
        CheckStatus.NoConflict => "E2F3EA",
        CheckStatus.UserNotFound => "E9EFFA",
        CheckStatus.InvalidData => "FFF0D7",
        _ => throw new ArgumentOutOfRangeException(nameof(status))
    };

    public void Save(RequestCheckReport report, string path, CancellationToken cancellationToken = default)
    {
        CheckRowLimit("Результаты", report.Results.Count);
        CheckRowLimit("Конфликты", report.Results.Sum(result => (long)result.Conflicts.Count));
        CheckRowLimit("Ошибки второго файла", report.HistoryErrors.Count);
        SaveWorkbook(path, workbook => WriteWorkbook(workbook, report, cancellationToken), cancellationToken);
    }

    public void SaveSimplified(RequestCheckReport report, ExcelSheetSnapshot source, string path,
        CancellationToken cancellationToken = default, bool includeFreeNumbers = false)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.Equals(Path.GetFullPath(path), source.Path, StringComparison.OrdinalIgnoreCase))
            throw new IOException("Выберите отдельный путь для выгрузки. Исходная книга останется без изменений.");

        using FileStream original = OpenVerifiedSource(source, cancellationToken);
        if (source.IsLegacy || source.IsEncrypted || report.Registry is not null)
        {
            SaveAtomically(path, output =>
            {
                using var workbook = new XLWorkbook();
                using var styledSource = report.Registry is not null && !source.IsLegacy && !source.IsEncrypted
                    ? new XLWorkbook(original)
                    : null;
                int column = WriteSheetFromValues(workbook, report, source, cancellationToken,
                    styledSource?.Worksheet(source.Name));
                if (report.Registry is not null && includeFreeNumbers)
                    WriteFreeNumbersSheet(workbook, report.FreeRequestNumbers, cancellationToken);
                workbook.SaveAs(output);
                output.Position = 0;
                using var document = DocumentFormat.OpenXml.Packaging.SpreadsheetDocument.Open(output, true);
                var workbookPart = document.WorkbookPart!;
                var firstSheet = workbookPart.Workbook.Sheets!.Elements<DocumentFormat.OpenXml.Spreadsheet.Sheet>().First();
                var worksheet = ((DocumentFormat.OpenXml.Packaging.WorksheetPart)workbookPart.GetPartById(firstSheet.Id!.Value!)).Worksheet;
                XlsxWorkbookResultWriter.HideConflictFilters(
                    worksheet.GetFirstChild<DocumentFormat.OpenXml.Spreadsheet.AutoFilter>()!, 1, [column]);
            }, cancellationToken);
            return;
        }

        SaveAtomically(path, output =>
        {
            original.CopyTo(output);
            cancellationToken.ThrowIfCancellationRequested();
            output.Position = 0;
            if (!SHA256.HashData(output).AsSpan().SequenceEqual(source.Fingerprint))
                throw new IOException("Исходный файл изменился. Загрузите его заново и повторите проверку.");
            output.Position = 0;
            XlsxWorkbookResultWriter.Write(output, report, source, cancellationToken);
        }, cancellationToken);
    }

    private static FileStream OpenVerifiedSource(ExcelSheetSnapshot source, CancellationToken cancellationToken)
    {
        FileStream original;
        try
        {
            original = File.Open(source.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new IOException("Исходный файл больше недоступен. Загрузите книгу и повторите проверку.", exception);
        }

        try
        {
            byte[] fingerprint = SHA256.HashData(original);
            cancellationToken.ThrowIfCancellationRequested();
            if (!fingerprint.AsSpan().SequenceEqual(source.Fingerprint))
                throw new IOException("Исходный файл изменился. Загрузите его заново и повторите проверку.");

            original.Position = 0;
            return original;
        }
        catch
        {
            original.Dispose();
            throw;
        }
    }

    private static void SaveWorkbook(string path, Action<XLWorkbook> write, CancellationToken cancellationToken) =>
        SaveAtomically(path, output =>
        {
            using var workbook = new XLWorkbook();
            write(workbook);
            cancellationToken.ThrowIfCancellationRequested();
            workbook.SaveAs(output);
        }, cancellationToken);

    private static void SaveAtomically(string path, Action<FileStream> write, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string destination = Path.GetFullPath(path);
        if (!string.Equals(Path.GetExtension(destination), ".xlsx", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Укажите для отчёта расширение .xlsx.", nameof(path));

        // Write the complete workbook beside the destination before replacing it.
        string temporaryPath = Path.Combine(Path.GetDirectoryName(destination)!, $".requestchecker-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var output = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                write(output);
                output.Flush(flushToDisk: true);
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporaryPath, destination, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
        }
    }

    private static int WriteSheetFromValues(XLWorkbook workbook, RequestCheckReport report,
        ExcelSheetSnapshot source, CancellationToken cancellationToken, IXLWorksheet? original = null)
    {
        bool registry = report.Registry is not null;
        if (!registry && source.Rows.Count != report.Results.Count + 1)
            throw new InvalidOperationException("Строки отчёта не соответствуют исходному листу.");

        ExcelRow header = source.Rows[0];
        int[] columns = new int[source.Rows.Max(row => row.Cells.Count)];
        int columnCount = 0;
        int resultColumn = 0;
        int conflictsColumn = 0;
        int reasonColumn = 0;
        for (int index = 0; index < columns.Length; index++)
        {
            string name = index < header.Cells.Count ? NormalizeHeader(header.Cells[index]) : "";
            bool isResult = string.Equals(name, ResultHeader, StringComparison.OrdinalIgnoreCase);
            bool isConflicts = string.Equals(name, ConflictsHeader, StringComparison.OrdinalIgnoreCase);
            bool isReason = registry && string.Equals(name, ConflictReasonHeader, StringComparison.OrdinalIgnoreCase);
            if ((isResult && resultColumn > 0) || (isConflicts && conflictsColumn > 0) || (isReason && reasonColumn > 0))
                continue;

            columns[index] = ++columnCount;
            if (isResult)
                resultColumn = columnCount;
            if (isConflicts)
                conflictsColumn = columnCount;
            if (isReason)
                reasonColumn = columnCount;
        }

        if (resultColumn == 0)
            resultColumn = ++columnCount;
        if (conflictsColumn == 0)
            conflictsColumn = ++columnCount;
        if (registry && reasonColumn == 0)
            reasonColumn = ++columnCount;
        if (columnCount > MaxColumns)
            throw new InvalidOperationException($"На лист «{source.Name}» требуется {columnCount} столбцов. Предел XLSX — {MaxColumns}.");

        var remaining = report.Results.ToDictionary(result => result.SourceRowNumber);
        IXLWorksheet sheet = workbook.AddWorksheet(source.Name);
        sheet.Columns(1, columnCount).Width = 24;
        sheet.Column(conflictsColumn).Style.Alignment.WrapText = true;
        if (registry)
        {
            sheet.Column(reasonColumn).Width = 58;
            sheet.Column(reasonColumn).Style.Alignment.WrapText = true;
        }
        int outputRow = 0;
        if (original is not null)
        {
            for (int index = 0; index < columns.Length; index++)
                if (columns[index] > 0)
                    sheet.Column(columns[index]).Width = original.Column(index + 1).Width;
        }
        foreach (ExcelRow row in source.Rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            bool isHeader = ReferenceEquals(row, header);
            if (registry && !isHeader && !remaining.ContainsKey(row.SourceRowNumber))
                continue;

            int rowNumber = registry ? ++outputRow : row.SourceRowNumber;
            if (rowNumber > MaxRows)
                throw new InvalidOperationException($"Номер строки {rowNumber} превышает предел XLSX.");
            if (original is not null)
                sheet.Row(rowNumber).Height = original.Row(row.SourceRowNumber).Height;

            for (int index = 0; index < row.Cells.Count; index++)
            {
                int column = columns[index];
                if (column == 0 || column == resultColumn || column == conflictsColumn || column == reasonColumn
                    || row.Cells[index] is not { } value)
                    continue;

                var cell = sheet.Cell(rowNumber, column);
                if (original is not null)
                    cell.Style = original.Cell(row.SourceRowNumber, index + 1).Style;
                WriteValue(cell, value, row.NumberFormats?.GetValueOrDefault(index));
            }

            if (isHeader)
            {
                WriteText(sheet.Cell(rowNumber, resultColumn), ResultHeader);
                WriteText(sheet.Cell(rowNumber, conflictsColumn), ConflictsHeader);
                if (registry)
                    WriteText(sheet.Cell(rowNumber, reasonColumn), ConflictReasonHeader);
                continue;
            }

            if (!remaining.Remove(row.SourceRowNumber, out CheckResult? result))
                throw new InvalidOperationException($"Для строки {rowNumber} отсутствует результат проверки.");

            WriteText(sheet.Cell(rowNumber, resultColumn), CheckStatusText.Label(result.Status));
            sheet.Cell(rowNumber, resultColumn).Style.Fill.BackgroundColor = XLColor.FromHtml("#" + StatusColor(result.Status));
            WriteText(sheet.Cell(rowNumber, conflictsColumn),
                string.Join('\n', result.Conflicts.Select(conflict => conflict.RequestNumber)));
            if (registry)
                WriteText(sheet.Cell(rowNumber, reasonColumn), string.Join('\n', result.GetRegistryConflictReasons()));
        }

        if (remaining.Count > 0)
            throw new InvalidOperationException("В исходном листе отсутствуют строки из отчёта.");
        sheet.Range(registry ? 1 : header.SourceRowNumber, 1,
            registry ? outputRow : source.Rows[^1].SourceRowNumber, columnCount).SetAutoFilter();
        return conflictsColumn;
    }

    private static void WriteFreeNumbersSheet(XLWorkbook workbook, FreeRequestNumberSearchResult? result,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string sheetName = workbook.Worksheets.Any(sheet =>
            string.Equals(sheet.Name, FreeRequestNumberSearchResult.SheetName, StringComparison.OrdinalIgnoreCase))
            ? "Свободные номера заявок"
            : FreeRequestNumberSearchResult.SheetName;
        IXLWorksheet sheet = workbook.AddWorksheet(sheetName);
        sheet.SheetView.FreezeRows(1);

        if (result is null || !result.HasValidNumbers)
        {
            WriteFreeNumbersMessage(sheet, FreeRequestNumberSearchResult.NoValidNumbersMessage);
            return;
        }

        if (result.FreeCount == 0)
        {
            WriteFreeNumbersMessage(sheet, FreeRequestNumberSearchResult.NoFreeNumbersMessage);
            return;
        }

        if (result.RequiresCompactExport)
        {
            sheet.Column(1).Width = 32;
            WriteText(sheet.Cell(1, 1), "Начало диапазона");
            WriteText(sheet.Cell(1, 2), "Конец диапазона");
            WriteText(sheet.Cell(1, 3), "Количество свободных номеров");
            sheet.Column(2).Width = 32;
            sheet.Column(3).Width = 36;
            StyleHeader(sheet, 3);
            int row = 1;
            foreach (FreeNumberGap gap in result.Gaps)
            {
                cancellationToken.ThrowIfCancellationRequested();
                row++;
                CheckRowLimit(sheetName, row - 1);
                sheet.Cell(row, 1).Value = gap.Start;
                sheet.Cell(row, 2).Value = gap.End;
                sheet.Cell(row, 3).Value = gap.Count;
            }

            sheet.Range(1, 1, row, 3).SetAutoFilter();
            return;
        }

        int columns = FreeRequestNumberSearchResult.ExportColumns;
        long dataRows = (result.FreeCount + columns - 1) / columns;
        CheckRowLimit(sheetName, dataRows);
        sheet.Range(1, 1, 1, columns).Merge();
        WriteText(sheet.Cell(1, 1), FreeRequestNumberSearchResult.SheetTitle);
        StyleHeader(sheet, columns);
        sheet.Range(1, 1, 1, columns).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        sheet.ColumnWidth = 14;
        sheet.Columns(1, columns).Width = 14;
        for (int column = 1; column <= columns; column++)
            sheet.Column(column).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

        int index = 0;
        int lastRow = 1;
        foreach (long number in result.EnumerateFreeNumbers())
        {
            cancellationToken.ThrowIfCancellationRequested();
            int row = 2 + index / columns;
            int column = 1 + index % columns;
            sheet.Cell(row, column).Value = number;
            lastRow = row;
            index++;
        }

        for (int row = 2; row <= lastRow; row++)
        {
            IXLRange dataRow = sheet.Range(row, 1, row, columns);
            dataRow.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            dataRow.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            if (row % 2 == 1)
                dataRow.Style.Fill.BackgroundColor = XLColor.FromHtml("#F7F9FD");
        }

        sheet.Columns(1, columns).Width = 14;
    }

    private static void WriteFreeNumbersMessage(IXLWorksheet sheet, string message)
    {
        int columns = FreeRequestNumberSearchResult.ExportColumns;
        sheet.Range(1, 1, 1, columns).Merge();
        WriteText(sheet.Cell(1, 1), message);
        sheet.Range(1, 1, 1, columns).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        sheet.ColumnWidth = 14;
        sheet.Columns(1, columns).Width = 14;
    }

    private static void StyleHeader(IXLWorksheet sheet, int columns)
    {
        IXLStyle header = sheet.Range(1, 1, 1, columns).Style;
        header.Fill.BackgroundColor = XLColor.FromHtml("#24364D");
        header.Font.FontColor = XLColor.White;
        header.Font.Bold = true;
        header.Alignment.WrapText = true;
        header.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        sheet.Row(1).Height = 32;
    }

    private static void WriteWorkbook(XLWorkbook workbook, RequestCheckReport report, CancellationToken cancellationToken)
    {
        IXLWorksheet results = AddSheet(workbook, "Результаты",
            [Service, StartDate, EndDate, ExecutiveAuthority, SubordinateOrganizationAlias, Initiator, UserEmail,
                ResultHeader, "Номер строки исходного файла", "Количество конфликтов", "Причины ошибок и предупреждения"],
            [32, 27, 27, 38, 38, 31, 35, 29, 22, 18, 83]);
        IXLWorksheet conflicts = AddSheet(workbook, "Конфликты",
            ["Номер строки проверяемой заявки", UserEmail, "Номер конфликтующей заявки", Service,
                "Дата и время начала доступа", "Дата и время окончания доступа"],
            [25, 35, 25, 35, 26, 26]);
        IXLWorksheet errors = AddSheet(workbook, "Ошибки второго файла",
            ["Номер заявки", "Номер строки Excel", "Причины ошибок"], [22, 22, 100]);
        results.Column(11).Style.Alignment.WrapText = true;
        errors.Column(3).Style.Alignment.WrapText = true;

        int resultRow = 1;
        int conflictRow = 1;
        int errorRow = 1;
        foreach (CheckResult result in report.Results)
        {
            cancellationToken.ThrowIfCancellationRequested();
            resultRow++;
            RequestToCheck request = result.Request;
            WriteValue(results.Cell(resultRow, 1), OriginalValue(result, Service, request.Service));
            WriteValue(results.Cell(resultRow, 2), request.StartDate ?? OriginalValue(result, StartDate, null),
                request.StartDate is null ? result.SourceStartDateFormat : DateTimeFormat);
            WriteValue(results.Cell(resultRow, 3), request.EndDate ?? OriginalValue(result, EndDate, null),
                request.EndDate is null ? result.SourceEndDateFormat : DateTimeFormat);
            WriteValue(results.Cell(resultRow, 4), OriginalValue(result, ExecutiveAuthority, request.ExecutiveAuthority));
            WriteValue(results.Cell(resultRow, 5), OriginalValue(result, SubordinateOrganization, request.SubordinateOrganization));
            WriteValue(results.Cell(resultRow, 6), OriginalValue(result, Initiator, request.Initiator));
            WriteValue(results.Cell(resultRow, 7), OriginalValue(result, UserEmail, request.UserEmail));
            IXLCell status = results.Cell(resultRow, 8);
            WriteText(status, CheckStatusText.Label(result.Status));
            status.Style.Fill.BackgroundColor = result.Status switch
            {
                CheckStatus.ConflictFound => XLColor.FromHtml("#FCE8EB"),
                CheckStatus.NoConflict => XLColor.FromHtml("#E2F3EA"),
                CheckStatus.UserNotFound => XLColor.FromHtml("#E9EFFA"),
                CheckStatus.InvalidData => XLColor.FromHtml("#FFF0D7"),
                _ => throw new ArgumentOutOfRangeException(nameof(result.Status))
            };
            results.Cell(resultRow, 9).Value = result.SourceRowNumber;
            results.Cell(resultRow, 10).Value = result.Conflicts.Count;
            WriteText(results.Cell(resultRow, 11), string.Join('\n', result.Errors.Concat(result.Warnings.Select(warning =>
                $"Предупреждение — {warning.Location}: {string.Join(" ", warning.GetReasonsWithoutLocation())}"))));

            foreach (ConflictInfo conflict in result.Conflicts)
            {
                cancellationToken.ThrowIfCancellationRequested();
                conflictRow++;
                conflicts.Cell(conflictRow, 1).Value = result.SourceRowNumber;
                WriteText(conflicts.Cell(conflictRow, 2), request.UserEmail);
                WriteText(conflicts.Cell(conflictRow, 3), conflict.RequestNumber);
                WriteText(conflicts.Cell(conflictRow, 4), conflict.Service);
                WriteValue(conflicts.Cell(conflictRow, 5), conflict.StartDate);
                WriteValue(conflicts.Cell(conflictRow, 6), conflict.EndDate);
            }
        }

        foreach (ExistingRequestError error in report.HistoryErrors)
        {
            cancellationToken.ThrowIfCancellationRequested();
            errorRow++;
            WriteText(errors.Cell(errorRow, 1), error.RequestNumber);
            errors.Cell(errorRow, 2).Value = error.SourceRowNumber;
            WriteText(errors.Cell(errorRow, 3), string.Join('\n', error.GetReasonsWithoutLocation()));
        }

        results.Range(1, 1, resultRow, 11).SetAutoFilter();
        conflicts.Range(1, 1, conflictRow, 6).SetAutoFilter();
        errors.Range(1, 1, errorRow, 3).SetAutoFilter();
    }

    private static IXLWorksheet AddSheet(XLWorkbook workbook, string name, string[] headers, int[] widths)
    {
        IXLWorksheet sheet = workbook.AddWorksheet(name);
        for (int index = 0; index < headers.Length; index++)
        {
            sheet.Cell(1, index + 1).Value = headers[index];
            sheet.Column(index + 1).Width = widths[index];
        }

        IXLStyle header = sheet.Range(1, 1, 1, headers.Length).Style;
        header.Fill.BackgroundColor = XLColor.FromHtml("#24364D");
        header.Font.FontColor = XLColor.White;
        header.Font.Bold = true;
        header.Alignment.WrapText = true;
        header.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        sheet.Row(1).Height = 32;
        sheet.SheetView.FreezeRows(1);
        return sheet;
    }

    private static object? OriginalValue(CheckResult result, string column, object? fallback) =>
        result.InvalidRowValues is { } raw && raw.TryGetValue(column, out object? value) ? value : fallback;

    private static void WriteValue(IXLCell cell, object? value, string? numberFormat = null)
    {
        switch (value)
        {
            case null or DBNull:
                break;
            case DateTime date:
                cell.Value = date;
                cell.Style.DateFormat.Format = numberFormat ?? DateTimeFormat;
                break;
            case TimeSpan duration:
                cell.Value = duration;
                break;
            case int integer:
                cell.Value = integer;
                break;
            case double number when double.IsFinite(number):
                cell.Value = number;
                break;
            case bool logical:
                cell.Value = logical;
                break;
            case CellError error:
                WriteCellError(cell, error);
                break;
            default:
                WriteText(cell, Convert.ToString(value, CultureInfo.InvariantCulture) ?? "");
                break;
        }

        if (numberFormat is not null && value is (double or int or TimeSpan))
            cell.Style.NumberFormat.Format = numberFormat;
    }

    private static void WriteCellError(IXLCell cell, CellError error)
    {
        XLError? value = error switch
        {
            CellError.NULL => XLError.NullValue,
            CellError.DIV0 => XLError.DivisionByZero,
            CellError.VALUE => XLError.IncompatibleValue,
            CellError.REF => XLError.CellReference,
            CellError.NAME => XLError.NameNotRecognized,
            CellError.NUM => XLError.NumberInvalid,
            CellError.NA => XLError.NoValueAvailable,
            _ => null
        };
        if (value is XLError supported)
            cell.Value = supported;
        else
            WriteText(cell, "#GETTING_DATA");
    }

    private static void WriteText(IXLCell cell, string text)
    {
        if (text.Length > MaxTextLength)
            throw new InvalidOperationException($"Ячейка «{cell.Worksheet.Name}» {cell.Address} превышает предел Excel в {MaxTextLength} символов.");
        if (text.StartsWith('\''))
            cell.CreateRichText().AddText(text);
        else if (text.Length > 0)
            cell.Value = text;
    }

    private static void CheckRowLimit(string sheet, long count)
    {
        if (count >= MaxRows)
            throw new InvalidOperationException($"На лист «{sheet}» требуется {count} строк данных. Предел XLSX с учётом заголовка — {MaxRows - 1}.");
    }
}
