using System.ComponentModel;
using System.IO;
using RequestChecker.Core;

namespace RequestChecker.App.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    private readonly RequestCheckService checkService = new();
    private readonly XlsxReportExporter exporter = new();
    private readonly Func<string?>? selectResultPath;
    private CancellationTokenSource? activeCheck;
    private CancellationTokenSource? activeSave;
    private RequestCheckReport? report;
    private ExcelSheetSnapshot? reportSource;
    private CheckReportViewModel? results;
    private string resultMessage = "Загрузите оба файла и выберите листы для проверки.";
    private string? saveMessage;

    public MainViewModel(Func<string?> selectFile, Func<string?>? selectResultPath = null,
        Func<string, bool, string?>? requestPassword = null)
    {
        this.selectResultPath = selectResultPath;
        var reader = new ExcelWorkbookReader();
        var parser = new RequestSheetParser(reader);
        Requests = new ExcelFileViewModel<RequestToCheck>("Заявки для проверки", selectFile, reader, parser.ParseRequestsToCheck, requestPassword);
        History = new ExcelFileViewModel<ExistingRequest>("Реестр заявок", selectFile, reader, parser.ParseExistingRequests, requestPassword);

        CheckCommand = new RelayCommand(CheckRequests, () => activeCheck is null && Requests.IsLoaded && History.IsLoaded);
        CheckRegistryCommand = new RelayCommand(() => CheckRequests(registry: true),
            () => activeCheck is null && History.IsLoaded);
        CancelCheckCommand = new RelayCommand(CancelCheck, () => activeCheck is { IsCancellationRequested: false });
        DownloadCommand = new RelayCommand(SaveResult,
            () => Report is not null && reportSource is not null && activeSave is null && selectResultPath is not null);
        ClearCommand = new RelayCommand(Clear, () => true);

        Requests.PropertyChanged += OnFileChanged;
        History.PropertyChanged += OnFileChanged;
    }

    public ExcelFileViewModel<RequestToCheck> Requests { get; }
    public ExcelFileViewModel<ExistingRequest> History { get; }
    public RelayCommand CheckCommand { get; }
    public RelayCommand CheckRegistryCommand { get; }
    public RelayCommand CancelCheckCommand { get; }
    public RelayCommand DownloadCommand { get; }
    public bool ExportsEncryptedWorkbook => reportSource?.IsEncrypted == true;
    public RelayCommand ClearCommand { get; }

    public RequestCheckReport? Report
    {
        get => report;
        private set
        {
            if (SetProperty(ref report, value))
                DownloadCommand.NotifyCanExecuteChanged();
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

    private void CheckRequests() => CheckRequests(registry: false);

    private void CancelCheck()
    {
        activeCheck?.Cancel();
        CancelCheckCommand.NotifyCanExecuteChanged();
    }

    private async void CheckRequests(bool registry)
    {
        var requests = Requests.ValidationResult;
        if (History.ValidationResult is not { } history || (!registry && requests is null))
            return;

        using var operation = new CancellationTokenSource();
        activeCheck = operation;
        NotifyCheckCommands();
        ClearReport();
        ResultMessage = registry ? "Выполняется проверка реестра…" : "Выполняется проверка заявок…";
        try
        {
            RequestCheckReport result = await Task.Run(
                () => registry ? checkService.CheckRegistry(history.Rows, operation.Token)
                    : checkService.Check(requests!.Rows, history.Rows, operation.Token), operation.Token);
            if (!operation.IsCancellationRequested)
            {
                reportSource = registry ? history.SourceSheet : requests!.SourceSheet;
                Report = result;
                Results = new CheckReportViewModel(result);
                ResultMessage = registry ? "Проверка реестра завершена." : "Проверка завершена.";
            }
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested)
        {
            if (History.IsLoaded)
                ResultMessage = "Проверка отменена.";
        }
        finally
        {
            activeCheck = null;
            NotifyCheckCommands();
        }
    }

    private async void SaveResult()
    {
        RequestCheckReport? snapshot = Report;
        ExcelSheetSnapshot? source = reportSource;
        if (snapshot is null || source is null
            || selectResultPath?.Invoke() is not string path || !ReferenceEquals(snapshot, Report))
            return;

        string? requestsPath = Requests.FilePath;
        string? historyPath = History.FilePath;
        bool includeFreeNumbers = Results is { IsRegistry: true, IncludeFreeNumbersInReport: true };
        using var operation = new CancellationTokenSource();
        activeSave = operation;
        DownloadCommand.NotifyCanExecuteChanged();
        SaveMessage = "Сохранение отчёта…";
        try
        {
            await Task.Run(() =>
            {
                SourceWorkbookGuard.CheckDestination(path, requestsPath, historyPath);
                exporter.SaveSimplified(snapshot, source, path, operation.Token, includeFreeNumbers);
            }, operation.Token);
            if (!operation.IsCancellationRequested)
                SaveMessage = $"Отчёт сохранён: {Path.GetFileName(path)}."
                    + (source.IsEncrypted ? " Выгрузка без пароля содержит значения и числовые форматы проверенного листа."
                        : source.IsLegacy ? " Для XLS перенесены значения и числовые форматы." : "");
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
            DownloadCommand.NotifyCanExecuteChanged();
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

    private void OnFileChanged(object? sender, PropertyChangedEventArgs eventArgs)
    {
        if (eventArgs.PropertyName == nameof(ExcelFileViewModel<RequestToCheck>.IsLoaded))
        {
            if (!Requests.IsLoaded || !History.IsLoaded)
                ResetCheck();
            else if (activeCheck is null && Report is null)
                ResultMessage = "Файлы готовы к проверке.";
            NotifyCheckCommands();
        }
    }

    private void NotifyCheckCommands()
    {
        CheckCommand.NotifyCanExecuteChanged();
        CheckRegistryCommand.NotifyCanExecuteChanged();
        CancelCheckCommand.NotifyCanExecuteChanged();
    }
}
