using System.Globalization;
using ClosedXML.Excel;
using ExcelDataReader;
using static RequestChecker.Core.RequestSheetParser;

namespace RequestChecker.Core;

public sealed class XlsxReportExporter
{
    private const int MaxRows = 1_048_576;
    private const int MaxTextLength = 32_767;
    private const string DateTimeFormat = "dd.mm.yyyy hh:mm:ss";

    public void Save(RequestCheckReport report, string path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string destination = Path.GetFullPath(path);
        if (!string.Equals(Path.GetExtension(destination), ".xlsx", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Укажите для отчёта расширение .xlsx.", nameof(path));

        CheckRowLimit("Результаты", report.Results.Count);
        CheckRowLimit("Конфликты", report.Results.Sum(result => (long)result.Conflicts.Count));
        CheckRowLimit("Ошибки второго файла", report.HistoryErrors.Count);

        // Write the complete workbook beside the destination before replacing it.
        string temporaryPath = Path.Combine(Path.GetDirectoryName(destination)!, $".requestchecker-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var workbook = new XLWorkbook())
            {
                WriteWorkbook(workbook, report, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                using var output = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
                workbook.SaveAs(output);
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

    private static void WriteWorkbook(XLWorkbook workbook, RequestCheckReport report, CancellationToken cancellationToken)
    {
        IXLWorksheet results = AddSheet(workbook, "Результаты",
            [Service, StartDate, EndDate, ExecutiveAuthority, SubordinateOrganizationAlias, Initiator, UserEmail,
                "Результат проверки", "Номер строки исходного файла", "Количество конфликтов", "Причины ошибок и предупреждения"],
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

    private static void WriteValue(IXLCell cell, object? value, string? dateFormat = null)
    {
        switch (value)
        {
            case null or DBNull:
                break;
            case DateTime date:
                cell.Value = date;
                cell.Style.DateFormat.Format = dateFormat ?? DateTimeFormat;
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
