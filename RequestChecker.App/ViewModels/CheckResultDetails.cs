using System.Globalization;
using RequestChecker.Core;

namespace RequestChecker.App.ViewModels;

public sealed record RequestField(string Name, string Value);

public sealed class HistoryErrorDetails
{
    public HistoryErrorDetails(ExistingRequestError error)
    {
        RequestNumber = string.IsNullOrWhiteSpace(error.RequestNumber) ? "—" : error.RequestNumber;
        SourceRowNumber = error.SourceRowNumber;
        Location = error.Location;
        string prefix = $"{Location}: ";
        Reasons = string.Join(Environment.NewLine, error.Reasons.Select(reason =>
            reason.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? reason[prefix.Length..] : reason));
    }

    public string RequestNumber { get; }
    public int SourceRowNumber { get; }
    public string Location { get; }
    public string Reasons { get; }
}

public sealed class CheckResultDetails
{
    public CheckResultDetails(CheckResult result)
    {
        Result = result;
        RequestToCheck request = result.Request;
        Fields = [
            Field("Электронная почта пользователя", request.UserEmail),
            Field("Услуга", request.Service),
            Field("Дата и время начала предоставления доступа", request.StartDate),
            Field("Дата и время окончания предоставления доступа", request.EndDate),
            Field("Наименование ОИВ", request.ExecutiveAuthority),
            Field("Наименование подведомственной организации", request.SubordinateOrganization),
            Field("Инициатор", request.Initiator)
        ];
        Warnings = Array.AsReadOnly(result.Warnings.Select(warning => new HistoryErrorDetails(warning)).ToArray());

        RequestField Field(string name, object? parsed)
        {
            object? value = result.InvalidRowValues is { } raw && raw.TryGetValue(name, out object? original)
                ? original
                : parsed;
            string? text = value is DateTime date
                ? date.ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture)
                : Convert.ToString(value, CultureInfo.InvariantCulture);
            return new RequestField(name, string.IsNullOrWhiteSpace(text) ? "—" : text);
        }
    }

    public CheckResult Result { get; }
    public IReadOnlyList<RequestField> Fields { get; }
    public IReadOnlyList<HistoryErrorDetails> Warnings { get; }
}
