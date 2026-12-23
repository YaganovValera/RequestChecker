namespace RequestChecker.Core;

public sealed class RequestCheckService
{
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
            if (!users.TryGetValue(email, out var services))
            {
                services = new(StringComparer.OrdinalIgnoreCase);
                users.Add(email, services);
            }

            string status = request.Status.Trim();
            if (string.Equals(status, "Отклонена", StringComparison.OrdinalIgnoreCase)
                || string.Equals(status, "Отменена", StringComparison.OrdinalIgnoreCase))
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
                bool overlaps = request.StartDate <= end && start <= request.EndDate;
                if (match.Error is null)
                {
                    if (overlaps)
                        conflicts.Add(new ConflictInfo(existing.RequestNumber, existing.Service, start, end));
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
