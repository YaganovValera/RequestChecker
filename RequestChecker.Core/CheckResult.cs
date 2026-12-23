namespace RequestChecker.Core;

public sealed record CheckResult(
    RequestToCheck Request,
    CheckStatus Status,
    IReadOnlyList<string> Errors,
    IReadOnlyList<ConflictInfo> Conflicts,
    IReadOnlyList<ExistingRequestError> Warnings)
{
    public int SourceRowNumber => Request.SourceRowNumber;
    public string? RequestNumber { get; init; }

    public IReadOnlyDictionary<string, object?>? InvalidRowValues { get; init; }
    internal string? SourceStartDateFormat { get; init; }
    internal string? SourceEndDateFormat { get; init; }
}
