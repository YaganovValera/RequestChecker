using System.ComponentModel;
using System.Windows.Data;
using RequestChecker.Core;

namespace RequestChecker.App.ViewModels;

public sealed record CheckStatusOption(CheckStatus? Status, string Label);
public sealed record CheckStatusCount(CheckStatus? Status, string Label, long Count);

public sealed class CheckReportViewModel : ObservableObject
{
    private static readonly IReadOnlyList<CheckStatusOption> Options = Array.AsReadOnly(
        new[] { new CheckStatusOption(null, "Все статусы") }
            .Concat(Enum.GetValues<CheckStatus>().Select(status => new CheckStatusOption(status, CheckStatusText.Label(status))))
            .ToArray());

    private CheckStatusOption statusFilter = Options[0];
    private string searchText = "";
    private string searchTerm = "";
    private CheckResult? selectedResult;
    private CheckResultDetails? details;

    public CheckReportViewModel(RequestCheckReport report)
    {
        IsRegistry = report.Registry is not null;
        int[] counts = new int[Options.Count - 1];
        foreach (CheckResult result in report.Results)
            counts[(int)result.Status]++;

        FreeRequestNumbers = report.FreeRequestNumbers;
        Summary = report.Registry is { } registry
            ? [
                new(null, "Проверено заявок", registry.CheckedRequests),
                new(null, "Пользователей с конфликтами", registry.UsersWithConflicts),
                new(CheckStatus.ConflictFound, "Заявок с конфликтами", report.Results.Count),
                new(CheckStatus.InvalidData, "Ошибок данных", report.HistoryErrors.Count),
                new(null, "Свободных номеров", report.FreeRequestNumbers?.FreeCount ?? 0)
            ]
            : Array.AsReadOnly(new[] { new CheckStatusCount(null, "Всего проверено", report.Results.Count) }
                .Concat(Options.Skip(1).Select(option =>
                    new CheckStatusCount(option.Status, option.Label, counts[(int)option.Status!.Value])))
                .ToArray());
        HistoryErrors = Array.AsReadOnly(report.HistoryErrors.Select(error => new HistoryErrorDetails(error)).ToArray());
        ResultsView = new ListCollectionView(report.Results.ToArray()) { Filter = MatchesFilters };
    }

    public bool IsRegistry { get; }
    public FreeRequestNumberSearchResult? FreeRequestNumbers { get; }
    public IReadOnlyList<CheckStatusOption> StatusOptions => Options;
    public IReadOnlyList<CheckStatusCount> Summary { get; }
    public IReadOnlyList<HistoryErrorDetails> HistoryErrors { get; }
    public string HistoryHeading => $"Ошибки {(IsRegistry ? "реестра" : "второго файла")} ({HistoryErrors.Count})";
    public ICollectionView ResultsView { get; }
    public bool HasVisibleResults => !ResultsView.IsEmpty;

    public CheckStatusOption StatusFilter
    {
        get => statusFilter;
        set
        {
            if (SetProperty(ref statusFilter, value ?? Options[0]))
                RefreshResults();
        }
    }

    public string SearchText
    {
        get => searchText;
        set
        {
            if (SetProperty(ref searchText, value ?? ""))
            {
                searchTerm = searchText.Trim();
                RefreshResults();
            }
        }
    }

    public CheckResult? SelectedResult
    {
        get => selectedResult;
        set
        {
            if (!SetProperty(ref selectedResult, value))
                return;

            details = value is null ? null : new CheckResultDetails(value);
            NotifyPropertyChanged(nameof(Details));
        }
    }

    public CheckResultDetails? Details => details;

    private bool MatchesFilters(object item)
    {
        var result = (CheckResult)item;
        return (StatusFilter.Status is null || result.Status == StatusFilter.Status)
            && (searchTerm.Length == 0
                || result.Request.UserEmail.Contains(searchTerm, StringComparison.OrdinalIgnoreCase)
                || result.Request.Service.Contains(searchTerm, StringComparison.OrdinalIgnoreCase));
    }

    private void RefreshResults()
    {
        ResultsView.Refresh();
        if (SelectedResult is { } selected && !MatchesFilters(selected))
            SelectedResult = null;
        NotifyPropertyChanged(nameof(HasVisibleResults));
    }
}
