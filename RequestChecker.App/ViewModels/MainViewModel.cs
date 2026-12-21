using System.ComponentModel;
using System.IO;
using RequestChecker.Core;

namespace RequestChecker.App.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    private readonly RequestCheckService checkService = new();
    private readonly XlsxReportExporter exporter = new();
    private readonly Func<string?>? selectReportPath;
    private readonly Func<string?>? selectResultPath;
    private CancellationTokenSource? activeCheck;
    private CancellationTokenSource? activeSave;
    private RequestCheckReport? report;
    private ExcelSheetSnapshot? reportSource;
    private CheckReportViewModel? results;
    private string resultMessage = "Загрузите оба файла и выберите листы для проверки.";
    private string? saveMessage;

    public MainViewModel(Func<string?> selectFile, Func<string?>? selectReportPath = null,
        Func<string?>? selectResultPath = null)
    {
        this.selectReportPath = selectReportPath;
        this.selectResultPath = selectResultPath;
        var reader = new ExcelWorkbookReader();
        var parser = new RequestSheetParser(reader);
        Requests = new ExcelFileViewModel<RequestToCheck>("Заявки для проверки", selectFile, reader, parser.ParseRequestsToCheck);
        History = new ExcelFileViewModel<ExistingRequest>("Ранее созданные заявки", selectFile, reader, parser.ParseExistingRequests);

        CheckCommand = new RelayCommand(CheckRequests, () => activeCheck is null && Requests.IsLoaded && History.IsLoaded);
        SaveCommand = new RelayCommand(() => SaveReport(simplified: false),
            () => Report is not null && activeSave is null && selectReportPath is not null);
        DownloadCommand = new RelayCommand(() => SaveReport(simplified: true),
            () => Report is not null && reportSource is not null && activeSave is null && selectResultPath is not null);
        ClearCommand = new RelayCommand(Clear, () => true);

        Requests.PropertyChanged += OnFileChanged;
        History.PropertyChanged += OnFileChanged;
    }

    public ExcelFileViewModel<RequestToCheck> Requests { get; }
    public ExcelFileViewModel<ExistingRequest> History { get; }
    public RelayCommand CheckCommand { get; }
    public RelayCommand SaveCommand { get; }
    public RelayCommand DownloadCommand { get; }
    public RelayCommand ClearCommand { get; }

    public RequestCheckReport? Report
    {
        get => report;
        private set
        {
            if (SetProperty(ref report, value))
                NotifySaveCommands();
        }
    }

    public CheckReportViewModel? Results
    {
        get => results;
        private set => SetProperty(ref results, value);
    }

    public string ResultMessage
    {
        get => resultMessage;
        private set => SetProperty(ref resultMessage, value);
    }

    public string? SaveMessage
    {
        get => saveMessage;
        private set => SetProperty(ref saveMessage, value);
    }

    private void Clear()
    {
        ResetCheck();
        Requests.Clear();
        History.Clear();
    }

    private async void CheckRequests()
    {
        if (Requests.ValidationResult is not { } requests || History.ValidationResult is not { } history)
            return;

        using var operation = new CancellationTokenSource();
        activeCheck = operation;
        CheckCommand.NotifyCanExecuteChanged();
        ClearReport();
        ResultMessage = "Выполняется проверка заявок…";
        try
        {
            RequestCheckReport result = await Task.Run(
                () => checkService.Check(requests.Rows, history.Rows, operation.Token), operation.Token);
            if (!operation.IsCancellationRequested)
            {
                reportSource = requests.SourceSheet;
                Report = result;
                Results = new CheckReportViewModel(result);
                ResultMessage = "Проверка завершена.";
            }
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested)
        {
        }
        finally
        {
            activeCheck = null;
            if (Report is null && Requests.IsLoaded && History.IsLoaded)
                ResultMessage = "Файлы готовы к проверке.";
            CheckCommand.NotifyCanExecuteChanged();
        }
    }

    private async void SaveReport(bool simplified)
    {
        RequestCheckReport? snapshot = Report;
        ExcelSheetSnapshot? source = reportSource;
        Func<string?>? choosePath = simplified ? selectResultPath : selectReportPath;
        if (snapshot is null || (simplified && source is null)
            || choosePath?.Invoke() is not string path || !ReferenceEquals(snapshot, Report))
            return;

        string? requestsPath = Requests.FilePath;
        string? historyPath = History.FilePath;
        using var operation = new CancellationTokenSource();
        activeSave = operation;
        NotifySaveCommands();
        SaveMessage = "Сохранение отчёта…";
        try
        {
            await Task.Run(() =>
            {
                SourceWorkbookGuard.CheckDestination(path, requestsPath, historyPath);
                if (simplified)
                    exporter.SaveSimplified(snapshot, source!, path, operation.Token);
                else
                    exporter.Save(snapshot, path, operation.Token);
            }, operation.Token);
            if (!operation.IsCancellationRequested)
                SaveMessage = $"Отчёт сохранён: {Path.GetFileName(path)}.";
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested)
        {
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            if (!operation.IsCancellationRequested)
                SaveMessage = $"Не удалось сохранить отчёт. {exception.Message}";
        }
        finally
        {
            activeSave = null;
            NotifySaveCommands();
        }
    }

    private void ResetCheck()
    {
        activeCheck?.Cancel();
        ClearReport();
        ResultMessage = "Загрузите оба файла и выберите листы для проверки.";
    }

    private void ClearReport()
    {
        activeSave?.Cancel();
        SaveMessage = null;
        Results = null;
        reportSource = null;
        Report = null;
    }

    private void NotifySaveCommands()
    {
        SaveCommand.NotifyCanExecuteChanged();
        DownloadCommand.NotifyCanExecuteChanged();
    }

    private void OnFileChanged(object? sender, PropertyChangedEventArgs eventArgs)
    {
        if (eventArgs.PropertyName == nameof(ExcelFileViewModel<RequestToCheck>.IsLoaded))
        {
            if (!Requests.IsLoaded || !History.IsLoaded)
                ResetCheck();
            else if (activeCheck is null && Report is null)
                ResultMessage = "Файлы готовы к проверке.";
            CheckCommand.NotifyCanExecuteChanged();
        }
    }
}
