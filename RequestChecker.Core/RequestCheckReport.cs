namespace RequestChecker.Core;

public sealed record ExistingRequestError(string RequestNumber, int SourceRowNumber, IReadOnlyList<string> Reasons)
{
    public string Location => string.IsNullOrWhiteSpace(RequestNumber)
        ? $"Строка {SourceRowNumber}"
        : $"Заявка № {RequestNumber}, строка {SourceRowNumber}";
}

public sealed record RequestCheckReport(
    IReadOnlyList<CheckResult> Results,
    IReadOnlyList<ExistingRequestError> HistoryErrors);
