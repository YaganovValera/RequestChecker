namespace RequestChecker.Core;

public sealed record CheckResult(
    RequestToCheck Request,
    CheckStatus Status,
    IReadOnlyList<string> Errors,
    IReadOnlyList<ConflictInfo> Conflicts,
    IReadOnlyList<ExistingRequestError> Warnings)
{
    internal const int RequiredRegistryAccessDays = 30;
    public int SourceRowNumber => Request.SourceRowNumber;
    public string? RequestNumber { get; init; }
    public int? RegistryAccessDurationDays { get; init; }
    public int ConflictCount => Conflicts.Count + (HasInvalidRegistryAccessDuration ? 1 : 0);

    private bool HasInvalidRegistryAccessDuration =>
        RegistryAccessDurationDays is int days && days != RequiredRegistryAccessDays;

    public IEnumerable<string> GetRegistryConflictReasons()
    {
        if (RegistryAccessDurationDays is not int days)
            yield break;

        if (Conflicts.Count > 0)
            yield return "Пересечение периодов доступа.";
        if (!HasInvalidRegistryAccessDuration)
            yield break;

        string unit = (days % 100) is >= 11 and <= 14 ? "календарных дней" : (days % 10) switch
        {
            1 => "календарный день",
            2 or 3 or 4 => "календарных дня",
            _ => "календарных дней"
        };
        yield return $"Срок действия заявки составляет {days} {unit} вместо {RequiredRegistryAccessDays}.";
    }

    public IReadOnlyDictionary<string, object?>? InvalidRowValues { get; init; }
    internal string? SourceStartDateFormat { get; init; }
    internal string? SourceEndDateFormat { get; init; }
}
