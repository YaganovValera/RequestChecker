namespace RequestChecker.Core;

public sealed record ExistingRequest(
    string RequestNumber,
    string Service,
    DateTime? StartDate,
    DateTime? EndDate,
    string Status,
    string UserEmail,
    int SourceRowNumber)
{
    internal string? FormattedRequestNumber { get; init; }
    internal string RegistryNumber => FormattedRequestNumber ?? RequestNumber;
}
