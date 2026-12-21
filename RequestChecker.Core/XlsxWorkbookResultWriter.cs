using System.Globalization;
using ClosedXML.Excel;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using static RequestChecker.Core.RequestSheetParser;
using static RequestChecker.Core.XlsxReportExporter;

namespace RequestChecker.Core;

internal static class XlsxWorkbookResultWriter
{
    public static void Write(Stream copy, RequestCheckReport report, ExcelSheetSnapshot source,
        CancellationToken cancellationToken)
    {
        if (source.Rows.Count != report.Results.Count + 1)
            throw new InvalidOperationException("Строки отчёта не соответствуют исходному листу.");

        using var document = SpreadsheetDocument.Open(copy, true, new OpenSettings { AutoSave = false });
        WorkbookPart workbook = document.WorkbookPart!;
        Sheet[] sheets = workbook.Workbook.Sheets!.Elements<Sheet>().ToArray();
        int sheetIndex = Array.FindIndex(sheets, sheet => sheet.Name?.Value == source.Name);
        if (sheetIndex < 0 || workbook.GetPartById(sheets[sheetIndex].Id!.Value!) is not WorksheetPart part)
            throw new InvalidOperationException($"В исходной книге отсутствует лист «{source.Name}».");

        Worksheet worksheet = part.Worksheet;
        var rows = ReadRows(worksheet.GetFirstChild<SheetData>()!);
        ExcelRow header = source.Rows[0];
        string[] headers = header.Cells.Select(NormalizeHeader).ToArray();
        int firstCol = Array.FindIndex(headers, name => name.Length > 0) + 1;
        int serviceCol = Array.FindIndex(headers, name =>
            string.Equals(name, Service, StringComparison.OrdinalIgnoreCase)) + 1;
        var tables = part.TableDefinitionParts.Select(definition => definition.Table).ToArray();
        Table? table = tables.FirstOrDefault(candidate =>
        {
            var range = RangeRef.Parse(candidate.Reference!);
            return range.Top == header.SourceRowNumber && range.ContainsColumn(serviceCol);
        });
        AutoFilter? sheetFilter = worksheet.GetFirstChild<AutoFilter>();
        RangeRef? originalTable = table is null ? null : RangeRef.Parse(table.Reference!);
        RangeRef? originalFilter = sheetFilter?.Reference?.Value is string reference ? RangeRef.Parse(reference) : null;
        if (table is null && originalFilter is { } filter && filter.Top != header.SourceRowNumber)
            throw new InvalidOperationException("Автофильтр на листе относится к другому диапазону заголовков.");

        int originalLastCol = Math.Max(source.Rows.Max(row => row.Cells.Count),
            originalTable?.Right ?? originalFilter?.Right ?? 0);
        int lastCol = originalLastCol;
        int[] resultColumns = LocateColumns(headers, ResultHeader, ref lastCol);
        int[] conflictColumns = LocateColumns(headers, ConflictsHeader, ref lastCol);
        if (lastCol > MaxColumns)
            throw new InvalidOperationException($"На лист «{source.Name}» требуется {lastCol} столбцов. Предел XLSX — {MaxColumns}.");

        int left = originalTable?.Left ?? Math.Min(firstCol, originalFilter?.Left ?? firstCol);
        int lastRow = Math.Max(source.Rows[^1].SourceRowNumber, originalTable?.Bottom ?? originalFilter?.Bottom ?? 0);
        var target = new RangeRef(left, header.SourceRowNumber, lastCol, lastRow);
        if (tables.Any(candidate => !ReferenceEquals(candidate, table) && target.Overlaps(RangeRef.Parse(candidate.Reference!))))
            throw new InvalidOperationException("Расширение диапазона затрагивает другую таблицу этого листа.");
        if (table is not null && (resultColumns.Any(column => column < left) || conflictColumns.Any(column => column < left)))
            throw new InvalidOperationException("Столбцы результатов находятся левее исходной таблицы Excel.");

        var remaining = report.Results.ToDictionary(result => result.SourceRowNumber);
        int donorColumn = Enumerable.Range(firstCol, originalLastCol - firstCol + 1)
            .Last(column => !resultColumns.Contains(column) && !conflictColumns.Contains(column));
        var columns = worksheet.GetFirstChild<Columns>();
        uint? donorColumnStyle = columns?.Elements<Column>()
            .FirstOrDefault(column => column.Min!.Value <= donorColumn && column.Max!.Value >= donorColumn)
            ?.Style?.Value;
        var styles = new Dictionary<(uint, string?), uint>();
        bool removedFormula = false;
        foreach (ExcelRow sourceRow in source.Rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int rowNumber = sourceRow.SourceRowNumber;
            if (!rows.TryGetValue(rowNumber, out Row? row))
                throw new InvalidOperationException($"В исходном листе отсутствует строка {rowNumber}.");

            var cells = IndexCells(row);
            uint? baseStyle = cells.GetValueOrDefault(donorColumn)?.StyleIndex?.Value
                ?? row.StyleIndex?.Value ?? donorColumnStyle;
            if (rowNumber == header.SourceRowNumber)
            {
                foreach (int column in resultColumns.Where(column => column > originalLastCol))
                    SetText(row, cells, rowNumber, column, ResultHeader, baseStyle);
                foreach (int column in conflictColumns.Where(column => column > originalLastCol))
                    SetText(row, cells, rowNumber, column, ConflictsHeader, baseStyle);
                continue;
            }

            if (!remaining.Remove(rowNumber, out CheckResult? result))
                throw new InvalidOperationException($"Для строки {rowNumber} отсутствует результат проверки.");

            foreach (int column in resultColumns)
            {
                removedFormula |= SetText(row, cells, rowNumber, column, CheckStatusText.Label(result.Status), baseStyle);
                cells[column].StyleIndex = ResultStyle(workbook, cells[column].StyleIndex?.Value ?? 0, styles, StatusColor(result.Status));
            }

            string conflicts = string.Join('\n', result.Conflicts.Select(conflict => conflict.RequestNumber));
            foreach (int column in conflictColumns)
            {
                removedFormula |= SetText(row, cells, rowNumber, column, conflicts, baseStyle);
                if (conflicts.Length > 0)
                    cells[column].StyleIndex = ResultStyle(workbook, cells[column].StyleIndex?.Value ?? 0, styles);
            }
        }

        for (int column = originalLastCol + 1; column <= lastCol; column++)
            SetNewColumnWidth(worksheet, column);

        if (table is null)
        {
            sheetFilter ??= new AutoFilter();
            if (sheetFilter.Parent is null)
                worksheet.AddChild(sheetFilter);
            if (originalFilter is { } previous && previous.Left > left)
            {
                foreach (var column in sheetFilter.Elements<FilterColumn>())
                    column.ColumnId = column.ColumnId!.Value + (uint)(previous.Left - left);
            }
            sheetFilter.Reference = target.ToString();
            HideConflictFilters(sheetFilter, left, conflictColumns);
            ExpandFilterName(workbook, source.Name, sheetIndex, target);
        }
        else
        {
            ExtendTable(table, originalTable!.Value, target, header, resultColumns, conflictColumns);
            HideConflictFilters(table.AutoFilter!, left, conflictColumns);
            table.Save();
            if (originalFilter is { } duplicate && duplicate.Overlaps(target))
            {
                sheetFilter!.Remove();
                RemoveFilterName(workbook, sheetIndex);
            }
        }

        if (worksheet.SheetDimension?.Reference?.Value is string dimensions)
        {
            var used = RangeRef.Parse(dimensions);
            worksheet.SheetDimension.Reference = new RangeRef(Math.Min(used.Left, left), Math.Min(used.Top, target.Top),
                Math.Max(used.Right, lastCol), Math.Max(used.Bottom, lastRow)).ToString();
        }
        if (styles.Count > 0)
            workbook.WorkbookStylesPart?.Stylesheet.Save();
        if (removedFormula && workbook.CalculationChainPart is { } chain)
            workbook.DeletePart(chain);
        worksheet.Save();
    }

    private static void ExtendTable(Table table, RangeRef before, RangeRef after, ExcelRow header,
        int[] resultColumns, int[] conflictColumns)
    {
        int totals = (int)(table.TotalsRowCount?.Value ?? 0);
        if (totals > 0 && before.Bottom != after.Bottom)
            throw new InvalidOperationException("Строки за пределами таблицы с итогами нельзя включить в её фильтр.");

        TableColumns fields = table.TableColumns!;
        var names = fields.Elements<TableColumn>().Select(field => field.Name!.Value!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        uint id = fields.Elements<TableColumn>().Max(field => field.Id!.Value);
        for (int column = before.Right + 1; column <= after.Right; column++)
        {
            string? name = column <= header.Cells.Count
                ? Convert.ToString(header.Cells[column - 1], CultureInfo.InvariantCulture)
                : resultColumns.Contains(column) ? ResultHeader : conflictColumns.Contains(column) ? ConflictsHeader : null;
            if (string.IsNullOrWhiteSpace(name) || !names.Add(name))
                throw new InvalidOperationException("Расширяемая таблица Excel должна иметь уникальные непустые заголовки.");
            fields.AppendChild(new TableColumn { Id = ++id, Name = name });
        }
        fields.Count = (uint)fields.ChildElements.Count;
        table.Reference = after.ToString();
        table.AutoFilter ??= new AutoFilter();
        table.AutoFilter.Reference = (after with { Bottom = after.Bottom - totals }).ToString();
    }

    internal static void HideConflictFilters(AutoFilter filter, int left, IEnumerable<int> conflicts)
    {
        foreach (int column in conflicts)
        {
            uint id = (uint)(column - left);
            foreach (var old in filter.Elements<FilterColumn>().Where(item => item.ColumnId?.Value == id).ToArray())
                old.Remove();
            filter.PrependChild(new FilterColumn { ColumnId = id, HiddenButton = true, ShowButton = false });
        }
    }

    private static void ExpandFilterName(WorkbookPart workbook, string name, int sheetIndex, RangeRef range)
    {
        if (GetFilterName(workbook, sheetIndex) is { } filter)
        {
            filter.Text = $"'{name.Replace("'", "''")}'!{Address(range.Left, range.Top, true)}:{Address(range.Right, range.Bottom, true)}";
            workbook.Workbook.Save();
        }
    }

    private static void RemoveFilterName(WorkbookPart workbook, int sheetIndex)
    {
        if (GetFilterName(workbook, sheetIndex) is { } filter)
        {
            filter.Remove();
            workbook.Workbook.Save();
        }
    }

    private static DefinedName? GetFilterName(WorkbookPart workbook, int sheetIndex) =>
        workbook.Workbook.DefinedNames?.Elements<DefinedName>().FirstOrDefault(name =>
            name.LocalSheetId?.Value == sheetIndex && name.Name?.Value == "_xlnm._FilterDatabase");

    private static void SetNewColumnWidth(Worksheet worksheet, int number)
    {
        Columns? columns = worksheet.GetFirstChild<Columns>();
        if (columns is null)
        {
            columns = new Columns();
            worksheet.AddChild(columns);
        }
        if (!columns.Elements<Column>().Any(column => column.Min!.Value <= number && column.Max!.Value >= number))
        {
            var added = new Column { Min = (uint)number, Max = (uint)number, Width = 27, CustomWidth = true };
            if (columns.Elements<Column>().FirstOrDefault(column => column.Min!.Value > number) is { } next)
                columns.InsertBefore(added, next);
            else
                columns.AppendChild(added);
        }
    }

    private static uint ResultStyle(WorkbookPart workbook, uint baseIndex, Dictionary<(uint, string?), uint> cache, string? color = null)
    {
        if (cache.TryGetValue((baseIndex, color), out uint index))
            return index;
        var part = workbook.WorkbookStylesPart ?? workbook.AddNewPart<WorkbookStylesPart>();
        if (part.Stylesheet is null)
        {
            part.Stylesheet = new Stylesheet(
                new Fonts(new Font()) { Count = 1 },
                new Fills(new Fill(new PatternFill { PatternType = PatternValues.None }),
                    new Fill(new PatternFill { PatternType = PatternValues.Gray125 })) { Count = 2 },
                new Borders(new Border()) { Count = 1 },
                new CellStyleFormats(new CellFormat()) { Count = 1 },
                new CellFormats(new CellFormat()) { Count = 1 },
                new CellStyles(new CellStyle { Name = "Normal", FormatId = 0, BuiltinId = 0 }) { Count = 1 });
        }
        part.Stylesheet.CellFormats ??= new CellFormats(new CellFormat()) { Count = 1 };
        var formats = part.Stylesheet.CellFormats;
        var original = (CellFormat)formats.ChildElements[(int)baseIndex];
        if (color is null && original.Alignment?.WrapText?.Value == true && original.ApplyAlignment?.Value != false)
            return baseIndex;

        var wrapped = (CellFormat)original.CloneNode(true);
        if (color is null)
        {
            wrapped.Alignment ??= new Alignment();
            wrapped.Alignment.WrapText = true;
            wrapped.ApplyAlignment = true;
        }
        else
        {
            part.Stylesheet.Fills ??= new Fills();
            var fills = part.Stylesheet.Fills;
            string rgb = "FF" + color;
            var existing = fills.Elements<Fill>().Select((fill, position) => (fill, position))
                .FirstOrDefault(item => item.fill.PatternFill?.PatternType?.Value == PatternValues.Solid
                    && item.fill.PatternFill.ForegroundColor?.Rgb?.Value == rgb);
            wrapped.FillId = existing.fill is not null ? (uint)existing.position : (uint)fills.ChildElements.Count;
            if (existing.fill is null)
            {
                fills.AppendChild(new Fill(new PatternFill(new ForegroundColor { Rgb = rgb },
                    new BackgroundColor { Indexed = 64 }) { PatternType = PatternValues.Solid }));
                fills.Count = (uint)fills.ChildElements.Count;
            }
            wrapped.ApplyFill = true;
        }
        index = (uint)formats.ChildElements.Count;
        formats.AppendChild(wrapped);
        formats.Count = index + 1;
        cache.Add((baseIndex, color), index);
        return index;
    }

    private static bool SetText(Row row, Dictionary<int, Cell> cells, int rowNumber, int column, string text, uint? baseStyle)
    {
        if (text.Length > MaxTextLength)
            throw new InvalidOperationException($"Строка {rowNumber}: список конфликтов превышает предел {MaxTextLength} символов в ячейке XLSX.");

        if (!cells.TryGetValue(column, out Cell? cell))
        {
            if (text.Length == 0)
                return false;
            cell = new Cell { CellReference = Address(column, rowNumber) };
            if (baseStyle is uint style)
                cell.StyleIndex = style;
            var nextCell = cells.Where(entry => entry.Key > column).OrderBy(entry => entry.Key).FirstOrDefault().Value;
            if (nextCell is not null)
                row.InsertBefore(cell, nextCell);
            else if (row.Elements<Cell>().LastOrDefault() is { } lastCell)
                row.InsertAfter(cell, lastCell);
            else
                row.PrependChild(cell);
            cells.Add(column, cell);
        }

        bool hadFormula = cell.CellFormula is not null;
        cell.CellFormula = null;
        cell.CellValue = null;
        cell.DataType = text.Length == 0 ? null : CellValues.InlineString;
        cell.InlineString = text.Length == 0 ? null :
            new InlineString(new Text(text) { Space = SpaceProcessingModeValues.Preserve });
        return hadFormula;
    }

    private static Dictionary<int, Row> ReadRows(SheetData data)
    {
        Dictionary<int, Row> rows = [];
        int index = 0;
        foreach (Row row in data.Elements<Row>())
        {
            index = row.RowIndex?.Value is uint explicitIndex ? (int)explicitIndex : index + 1;
            rows.Add(index, row);
        }
        return rows;
    }

    private static Dictionary<int, Cell> IndexCells(Row row)
    {
        Dictionary<int, Cell> cells = [];
        int index = 0;
        foreach (Cell cell in row.Elements<Cell>())
        {
            index = cell.CellReference?.Value is string address ? ParseAddress(address).Column : index + 1;
            cells.Add(index, cell);
        }
        return cells;
    }

    private static int[] LocateColumns(string[] headers, string title, ref int lastCol)
    {
        var matches = Enumerable.Range(0, headers.Length)
            .Where(index => string.Equals(headers[index], title, StringComparison.OrdinalIgnoreCase))
            .Select(index => index + 1).ToArray();
        return matches.Length == 0 ? [++lastCol] : matches;
    }

    private static string Address(int column, int row, bool absolute = false) => absolute
        ? $"${XLHelper.GetColumnLetterFromNumber(column)}${row}"
        : $"{XLHelper.GetColumnLetterFromNumber(column)}{row}";

    private static (int Column, int Row) ParseAddress(string address)
    {
        string value = address.Replace("$", "");
        int split = 0;
        while (split < value.Length && char.IsAsciiLetter(value[split]))
            split++;
        return (XLHelper.GetColumnNumberFromLetter(value[..split]),
            int.Parse(value.AsSpan(split), CultureInfo.InvariantCulture));
    }

    private readonly record struct RangeRef(int Left, int Top, int Right, int Bottom)
    {
        public static RangeRef Parse(string reference)
        {
            string[] ends = reference.Split(':', 2);
            var start = ParseAddress(ends[0]);
            var end = ParseAddress(ends[^1]);
            return new RangeRef(start.Column, start.Row, end.Column, end.Row);
        }

        public bool ContainsColumn(int column) => column >= Left && column <= Right;
        public bool Overlaps(RangeRef other) =>
            Left <= other.Right && other.Left <= Right && Top <= other.Bottom && other.Top <= Bottom;
        public override string ToString() => $"{Address(Left, Top)}:{Address(Right, Bottom)}";
    }
}
