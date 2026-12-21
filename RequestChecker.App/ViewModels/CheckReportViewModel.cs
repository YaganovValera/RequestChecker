using System.Globalization;
using System.Text;
using RequestChecker.Core;

namespace RequestChecker.App.ViewModels;

public sealed record CheckDisplayRow(string Heading, string Details);

public sealed record CheckReportViewModel(
    string Summary,
    IReadOnlyList<CheckDisplayRow> Rows,
    string HistoryHeading,
    IReadOnlyList<CheckDisplayRow> HistoryErrors)
{
    public static CheckReportViewModel Create(RequestCheckReport report, CancellationToken cancellationToken)
    {
        List<CheckDisplayRow> rows = new(report.Results.Count);
        int[] counts = new int[Enum.GetValues<CheckStatus>().Length];
        foreach (CheckResult result in report.Results)
        {
            cancellationToken.ThrowIfCancellationRequested();
            counts[(int)result.Status]++;
            StringBuilder details = new();
            foreach (ConflictInfo conflict in result.Conflicts)
            {
                cancellationToken.ThrowIfCancellationRequested();
                details.AppendLine($"Заявка № {conflict.RequestNumber}, {conflict.Service} • {FormatDate(conflict.StartDate)} — {FormatDate(conflict.EndDate)}");
            }
            foreach (string error in result.Errors)
                details.AppendLine(error);
            foreach (ExistingRequestError warning in result.Warnings)
                details.AppendLine($"Предупреждение — {warning.Location}: {string.Join(" ", warning.Reasons)}");

            rows.Add(new CheckDisplayRow($"Строка {result.SourceRowNumber} • {StatusText(result.Status)}",
                details.ToString().TrimEnd()));
        }

        List<CheckDisplayRow> historyErrors = new(report.HistoryErrors.Count);
        foreach (ExistingRequestError error in report.HistoryErrors)
        {
            cancellationToken.ThrowIfCancellationRequested();
            historyErrors.Add(new CheckDisplayRow(error.Location, string.Join(Environment.NewLine, error.Reasons)));
        }

        string summary = $"Проверено заявок: {rows.Count}{Environment.NewLine}"
            + string.Join("   •   ", Enum.GetValues<CheckStatus>().Select(status => $"{StatusText(status)}: {counts[(int)status]}"));
        return new CheckReportViewModel(summary, rows.AsReadOnly(), $"Ошибки второго файла ({historyErrors.Count})",
            historyErrors.AsReadOnly());
    }

    private static string FormatDate(DateTime date) => date.ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture);

    private static string StatusText(CheckStatus status) => status switch
    {
        CheckStatus.ConflictFound => "Конфликт найден",
        CheckStatus.NoConflict => "Конфликт не найден",
        CheckStatus.UserNotFound => "Пользователь не найден",
        CheckStatus.InvalidData => "Некорректные данные",
        _ => throw new ArgumentOutOfRangeException(nameof(status))
    };
}
