namespace RequestChecker.Core;

public sealed record ExistingRequestError(string RequestNumber, int SourceRowNumber, IReadOnlyList<string> Reasons)
{
    public string Location => string.IsNullOrWhiteSpace(RequestNumber)
        ? $"Строка {SourceRowNumber}"
        : $"Заявка № {RequestNumber}, строка {SourceRowNumber}";

    public IEnumerable<string> GetReasonsWithoutLocation()
    {
        string prefix = $"{Location}: ";
        return Reasons.Select(reason =>
            reason.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? reason[prefix.Length..] : reason);
    }
}

public sealed record RequestCheckReport(
    IReadOnlyList<CheckResult> Results,
    IReadOnlyList<ExistingRequestError> HistoryErrors)
{
    public RegistrySummary? Registry { get; init; }
    public FreeRequestNumberSearchResult? FreeRequestNumbers { get; init; }
}

public sealed record RegistrySummary(int CheckedRequests, int UsersWithConflicts);
