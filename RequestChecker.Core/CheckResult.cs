namespace RequestChecker.Core;

public sealed record CheckResult(
    RequestToCheck Request,
    CheckStatus Status,
    IReadOnlyList<string> Errors,
    IReadOnlyList<ConflictInfo> Conflicts,
    IReadOnlyList<ExistingRequestError> Warnings)
{
    public int SourceRowNumber => Request.SourceRowNumber;
}
