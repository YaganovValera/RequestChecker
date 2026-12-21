namespace RequestChecker.Core;

public sealed record ExcelRow(int SourceRowNumber, IReadOnlyList<object?> Cells)
{
    internal IReadOnlyDictionary<int, string>? DateFormats { get; init; }
}
