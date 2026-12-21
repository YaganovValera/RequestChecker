namespace RequestChecker.Core;

public sealed record ConflictInfo(string RequestNumber, string Service, DateTime StartDate, DateTime EndDate);
