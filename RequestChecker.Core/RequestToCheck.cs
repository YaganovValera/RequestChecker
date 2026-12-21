namespace RequestChecker.Core;

public sealed record RequestToCheck(
    string Service,
    DateTime? StartDate,
    DateTime? EndDate,
    string ExecutiveAuthority,
    string SubordinateOrganization,
    string Initiator,
    string UserEmail,
    int SourceRowNumber);
