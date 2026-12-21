namespace RequestChecker.Core;

public sealed record ValidatedRow<T>(
    T Record,
    IReadOnlyList<string> Errors,
    IReadOnlyDictionary<string, object?>? InvalidRowValues)
{
    internal string? SourceStartDateFormat { get; init; }
    internal string? SourceEndDateFormat { get; init; }
}

public sealed class SheetValidationResult<T>
{
    internal SheetValidationResult(int totalCount, IReadOnlyList<ValidatedRow<T>> rows, IReadOnlyList<string> structureErrors)
    {
        TotalCount = totalCount;
        Rows = rows;
        StructureErrors = structureErrors;
        InvalidCount = rows.Count(row => row.Errors.Count > 0);
    }

    public int TotalCount { get; }
    public IReadOnlyList<ValidatedRow<T>> Rows { get; }
    public IReadOnlyList<string> StructureErrors { get; }
    public ExcelSheetSnapshot? SourceSheet { get; internal init; }
    public int InvalidCount { get; }
    public int ValidCount => Rows.Count - InvalidCount;
}
