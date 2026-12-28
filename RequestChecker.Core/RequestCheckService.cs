namespace RequestChecker.Core;

public sealed class RequestCheckService
{
    private static readonly StringComparer MatchComparer = StringComparer.OrdinalIgnoreCase;

    public RequestCheckReport CheckRegistry(IReadOnlyList<ValidatedRow<ExistingRequest>> rows,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var users = new Dictionary<string, Dictionary<string, List<ExistingRequest>>>(MatchComparer);
        var durations = new Dictionary<int, int>();
        List<ExistingRequestError> errors = [];
        foreach (var row in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ExistingRequest request = row.Record;
            if (row.Errors.Count > 0)
            {
                errors.Add(new(request.RegistryNumber, request.SourceRowNumber, row.Errors));
                continue;
            }
            if (IsRejected(request))
                continue;
            if (request.StartDate is not DateTime start || request.EndDate is not DateTime end || end < start)
            {
                errors.Add(new(request.RegistryNumber, request.SourceRowNumber, ["Некорректный период доступа."]));
                continue;
            }

            var services = GetServices(users, request.UserEmail);
            string key = request.Service.Trim();
            if (!services.TryGetValue(key, out var group))
                services.Add(key, group = []);
            group.Add(request);
            durations.Add(request.SourceRowNumber, (end.Date - start.Date).Days + 1);
        }

        var conflicts = new Dictionary<int, List<ExistingRequest>>();
        foreach (var group in users.Values.SelectMany(services => services.Values))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var active = new Dictionary<int, ExistingRequest>();
            var ends = new PriorityQueue<int, DateTime>();
            foreach (var request in group.OrderBy(item => item.StartDate))
            {
                cancellationToken.ThrowIfCancellationRequested();
                while (ends.TryPeek(out int expired, out DateTime end) && EndsBefore(end, request.StartDate))
                {
                    ends.Dequeue();
                    active.Remove(expired);
                }

                foreach (var other in active.Values)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (MatchComparer.Equals(request.RequestNumber.Trim(), other.RequestNumber.Trim()))
                        continue;

                    // The sweep removes expired intervals before enumerating matches.
                    AddConflict(request, other);
                    AddConflict(other, request);
                }
                active.Add(request.SourceRowNumber, request);
                ends.Enqueue(request.SourceRowNumber, request.EndDate!.Value);
            }
        }

        List<CheckResult> results = [];
        var affected = new HashSet<string>(MatchComparer);
        foreach (var row in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ExistingRequest request = row.Record;
            if (!durations.TryGetValue(request.SourceRowNumber, out int duration))
                continue;
            conflicts.TryGetValue(request.SourceRowNumber, out var matches);
            if (matches is null && duration == CheckResult.RequiredRegistryAccessDays)
                continue;
            affected.Add(request.UserEmail.Trim());
            var display = new RequestToCheck(request.Service, request.StartDate, request.EndDate, "", "", "",
                request.UserEmail, request.SourceRowNumber);
            results.Add(new CheckResult(display, CheckStatus.ConflictFound, [],
                matches?.OrderBy(match => match.SourceRowNumber)
                    .Select(match => CreateConflict(match, match.StartDate!.Value, match.EndDate!.Value, match.RegistryNumber)).ToArray() ?? [], [])
            {
                RequestNumber = request.RegistryNumber,
                RegistryAccessDurationDays = duration
            });
        }
        return new(results.AsReadOnly(), errors.AsReadOnly())
        {
            Registry = new(durations.Count, affected.Count),
            FreeRequestNumbers = FreeRequestNumberFinder.Find(rows, cancellationToken)
        };

        void AddConflict(ExistingRequest request, ExistingRequest other)
        {
            if (!conflicts.TryGetValue(request.SourceRowNumber, out var matches))
                conflicts.Add(request.SourceRowNumber, matches = []);
            matches.Add(other);
        }
    }

    public RequestCheckReport Check(IReadOnlyList<ValidatedRow<RequestToCheck>> requests,
        IReadOnlyList<ValidatedRow<ExistingRequest>> history, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var users = new Dictionary<string, Dictionary<string, List<IndexedRequest>>>(StringComparer.OrdinalIgnoreCase);
        List<ExistingRequestError> historyErrors = [];
        foreach (ValidatedRow<ExistingRequest> row in history)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ExistingRequest request = row.Record;
            ExistingRequestError? error = null;
            if (row.Errors.Count > 0)
            {
                error = new ExistingRequestError(request.RequestNumber, request.SourceRowNumber, row.Errors);
                historyErrors.Add(error);
            }

            string email = request.UserEmail.Trim();
            if (email.Length == 0)
                continue;
            var services = GetServices(users, email);
            if (IsRejected(request))
                continue;

            string service = request.Service.Trim();
            if (!services.TryGetValue(service, out var matches))
            {
                matches = [];
                services.Add(service, matches);
            }
            matches.Add(new IndexedRequest(request, error));
        }

        List<CheckResult> results = new(requests.Count);
        foreach (ValidatedRow<RequestToCheck> row in requests)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RequestToCheck request = row.Record;
            if (row.Errors.Count > 0)
                results.Add(new CheckResult(request, CheckStatus.InvalidData, row.Errors, [], [])
                {
                    InvalidRowValues = row.InvalidRowValues,
                    SourceStartDateFormat = row.SourceStartDateFormat,
                    SourceEndDateFormat = row.SourceEndDateFormat
                });
            else if (!users.TryGetValue(request.UserEmail.Trim(), out var services))
                results.Add(new CheckResult(request, CheckStatus.UserNotFound, [], [], []));
            else
                results.Add(CheckUserRequests(request, services, cancellationToken));
        }

        return new RequestCheckReport(results.AsReadOnly(), historyErrors.AsReadOnly());
    }

    private static CheckResult CheckUserRequests(RequestToCheck request, Dictionary<string, List<IndexedRequest>> services,
        CancellationToken cancellationToken)
    {
        List<ConflictInfo> conflicts = [];
        List<ExistingRequestError> warnings = [];
        List<string> errors = [];
        foreach (IndexedRequest match in RelevantRequests(services, request.Service.Trim()))
        {
            cancellationToken.ThrowIfCancellationRequested();
            ExistingRequest existing = match.Request;
            if (existing.StartDate is DateTime start && existing.EndDate is DateTime end && start <= end)
            {
                bool overlaps = Overlaps(request.StartDate, request.EndDate, start, end);
                if (match.Error is null)
                {
                    if (overlaps)
                        conflicts.Add(CreateConflict(existing, start, end));
                    continue;
                }

                if (!overlaps)
                {
                    warnings.Add(match.Error);
                    continue;
                }
            }

            if (match.Error is ExistingRequestError error)
            {
                warnings.Add(error);
                foreach (string reason in error.Reasons)
                    errors.Add(reason.StartsWith(error.Location + ":", StringComparison.Ordinal)
                        ? reason
                        : $"{error.Location}: {reason}");
            }
        }

        if (conflicts.Count > 0)
            return new CheckResult(request, CheckStatus.ConflictFound, [], conflicts.AsReadOnly(), warnings.AsReadOnly());
        if (errors.Count > 0)
            return new CheckResult(request, CheckStatus.InvalidData, errors.AsReadOnly(), [], []);
        return new CheckResult(request, CheckStatus.NoConflict, [], [], warnings.AsReadOnly());
    }

    private static bool IsRejected(ExistingRequest request) => MatchComparer.Equals(request.Status.Trim(), "Отклонена");

    private static bool Overlaps(DateTime? start, DateTime? end, DateTime otherStart, DateTime otherEnd) =>
        start.HasValue && end.HasValue && !EndsBefore(otherEnd, start) && !EndsBefore(end, otherStart);

    private static bool EndsBefore(DateTime? end, DateTime? start) => end < start;

    private static ConflictInfo CreateConflict(ExistingRequest request, DateTime start, DateTime end, string? displayNumber = null) =>
        new(displayNumber ?? request.RequestNumber, request.Service, start, end);

    private static Dictionary<string, List<T>> GetServices<T>(Dictionary<string, Dictionary<string, List<T>>> users, string email)
    {
        string key = email.Trim();
        if (!users.TryGetValue(key, out var services))
            users.Add(key, services = new(MatchComparer));
        return services;
    }

    private static IEnumerable<IndexedRequest> RelevantRequests(Dictionary<string, List<IndexedRequest>> services, string service)
    {
        if (services.TryGetValue(service, out var matches))
        {
            foreach (IndexedRequest match in matches)
                yield return match;
        }

        // A missing service cannot rule out a match for the same user.
        if (service.Length > 0 && services.TryGetValue("", out var unknownService))
        {
            foreach (IndexedRequest match in unknownService)
                yield return match;
        }
    }

    private sealed record IndexedRequest(ExistingRequest Request, ExistingRequestError? Error);
}
