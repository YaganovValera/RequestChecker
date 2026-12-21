using System.ComponentModel;
using RequestChecker.Core;

namespace RequestChecker.App.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    private readonly RequestCheckService checkService = new();
    private CancellationTokenSource? activeCheck;
    private RequestCheckReport? report;
    private CheckReportViewModel? results;
    private string resultMessage = "Загрузите оба файла и выберите листы для проверки.";

    public MainViewModel(Func<string?> selectFile)
    {
        var reader = new ExcelWorkbookReader();
        var parser = new RequestSheetParser(reader);
        Requests = new ExcelFileViewModel<RequestToCheck>("Заявки для проверки", selectFile, reader, parser.ParseRequestsToCheck);
        History = new ExcelFileViewModel<ExistingRequest>("Ранее созданные заявки", selectFile, reader, parser.ParseExistingRequests);

        CheckCommand = new RelayCommand(CheckRequests, () => activeCheck is null && Requests.IsLoaded && History.IsLoaded);
        ClearCommand = new RelayCommand(Clear, () => true);

        Requests.PropertyChanged += OnFileChanged;
        History.PropertyChanged += OnFileChanged;
    }

    public ExcelFileViewModel<RequestToCheck> Requests { get; }
    public ExcelFileViewModel<ExistingRequest> History { get; }
    public RelayCommand CheckCommand { get; }
    public RelayCommand ClearCommand { get; }

    public RequestCheckReport? Report
    {
        get => report;
        private set => SetProperty(ref report, value);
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

    private void ResetCheck()
    {
        activeCheck?.Cancel();
        ClearReport();
        ResultMessage = "Загрузите оба файла и выберите листы для проверки.";
    }

    private void ClearReport()
    {
        Results = null;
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
            CheckCommand.NotifyCanExecuteChanged();
        }
    }
}
