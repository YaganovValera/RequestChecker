namespace RequestChecker.Core;

public sealed record ExcelRow(int SourceRowNumber, IReadOnlyList<object?> Cells)
{
    internal IReadOnlyDictionary<int, string>? NumberFormats { get; init; }
}

public sealed record ExcelSheetSnapshot(string Name, IReadOnlyList<ExcelRow> Rows);
