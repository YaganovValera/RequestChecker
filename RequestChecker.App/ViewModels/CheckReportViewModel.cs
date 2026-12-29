using System.ComponentModel;
using System.Windows;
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
    private int freeNumberColumns = 8;
    private IReadOnlyList<FreeNumberTableRow> freeNumberRows = [];
    private string? copyMessage;
    private bool includeFreeNumbersInReport;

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
        CopyAllFreeNumbersCommand = new RelayCommand(CopyAllFreeNumbers, () => CanCopyFreeNumbers);
        RebuildFreeNumberRows();
    }

    public bool IsRegistry { get; }
    public FreeRequestNumberSearchResult? FreeRequestNumbers { get; }
    public IReadOnlyList<CheckStatusOption> StatusOptions => Options;
    public IReadOnlyList<CheckStatusCount> Summary { get; }
    public IReadOnlyList<HistoryErrorDetails> HistoryErrors { get; }
    public string HistoryHeading => $"Ошибки {(IsRegistry ? "реестра" : "второго файла")} ({HistoryErrors.Count})";
    public string FreeNumbersHeading => $"Свободные номера ({FreeRequestNumbers?.FreeCount ?? 0})";
    public string FreeNumbersMinimumText => FreeRequestNumbers?.Minimum?.ToString() ?? "—";
    public string FreeNumbersMaximumText => FreeRequestNumbers?.Maximum?.ToString() ?? "—";
    public string FreeNumbersStatusMessage => FreeRequestNumbers?.StatusMessage ?? "";
    public bool HasFreeNumbersStatusMessage => FreeNumbersStatusMessage.Length > 0;
    public string FreeNumbersWarning => FreeRequestNumbers?.InvalidNumbersWarning ?? "";
    public bool HasFreeNumbersWarning => FreeRequestNumbers?.HasInvalidNumbers == true;
    public bool CanCopyFreeNumbers => FreeRequestNumbers is { FreeCount: > 0 };
    public bool HasFreeNumberRows => FreeNumberRows.Count > 0;
    public bool UsesCompactFreeNumbers => FreeRequestNumbers?.RequiresCompactDisplay == true;
    public int FreeNumberColumns => freeNumberColumns;
    public IReadOnlyList<FreeNumberTableRow> FreeNumberRows => freeNumberRows;
    public RelayCommand CopyAllFreeNumbersCommand { get; }
    public bool IncludeFreeNumbersInReport
    {
        get => includeFreeNumbersInReport;
        set => SetProperty(ref includeFreeNumbersInReport, value);
    }
    public ICollectionView ResultsView { get; }
    public bool HasVisibleResults => !ResultsView.IsEmpty;

    public string? CopyMessage
    {
        get => copyMessage;
        private set => SetProperty(ref copyMessage, value);
    }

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

    public void SetFreeNumberColumns(int columns)
    {
        columns = Math.Max(1, columns);
        if (freeNumberColumns == columns)
            return;

        freeNumberColumns = columns;
        RebuildFreeNumberRows();
        NotifyPropertyChanged(nameof(FreeNumberColumns));
    }

    public string FormatSelectedFreeNumbers(IEnumerable<string> selected)
    {
        string[] values = selected.Where(value => !string.IsNullOrWhiteSpace(value)).ToArray();
        if (values.Length == 0)
            return "";

        if (FreeRequestNumbers?.RequiresCompactDisplay == true)
        {
            var order = FreeRequestNumbers.DisplayItems
                .Select((value, index) => (value, index))
                .ToDictionary(item => item.value, item => item.index, StringComparer.Ordinal);
            return string.Join(Environment.NewLine, values
                .Distinct(StringComparer.Ordinal)
                .OrderBy(value => order.GetValueOrDefault(value, int.MaxValue)));
        }

        return string.Join(Environment.NewLine, values
            .Select(value => long.TryParse(value, out long number) ? number : (long?)null)
            .Where(number => number is not null)
            .Select(number => number!.Value)
            .Distinct()
            .OrderBy(number => number));
    }

    public bool TryCopyText(string text, string successMessage)
    {
        if (string.IsNullOrEmpty(text))
            return false;

        try
        {
            Clipboard.SetText(text);
            CopyMessage = successMessage;
            return true;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            CopyMessage = "Не удалось скопировать номера.";
            return false;
        }
    }

    private void CopyAllFreeNumbers()
    {
        if (FreeRequestNumbers is not { FreeCount: > 0 } result)
            return;

        TryCopyText(result.CopyText, "Свободные номера скопированы.");
    }

    private void RebuildFreeNumberRows()
    {
        IReadOnlyList<string> items = FreeRequestNumbers?.DisplayItems ?? [];
        if (items.Count == 0)
        {
            freeNumberRows = [];
        }
        else
        {
            int columns = freeNumberColumns;
            int rowCount = (items.Count + columns - 1) / columns;
            var rows = new FreeNumberTableRow[rowCount];
            for (int row = 0; row < rowCount; row++)
            {
                var cells = new string[columns];
                for (int column = 0; column < columns; column++)
                {
                    int index = row * columns + column;
                    cells[column] = index < items.Count ? items[index] : "";
                }

                rows[row] = new FreeNumberTableRow(cells);
            }

            freeNumberRows = Array.AsReadOnly(rows);
        }

        NotifyPropertyChanged(nameof(FreeNumberRows));
        NotifyPropertyChanged(nameof(HasFreeNumberRows));
    }
}
