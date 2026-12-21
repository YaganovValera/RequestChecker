using System.ComponentModel;
using RequestChecker.Core;

namespace RequestChecker.App.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    private const string InitialMessage = "Здесь будут показаны результаты проверки.";
    private readonly RequestCheckService checkService = new();
    private CancellationTokenSource? activeCheck;
    private CheckReportViewModel? report;
    private string resultMessage = InitialMessage;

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

    public CheckReportViewModel? Report
    {
        get => report;
        private set => SetProperty(ref report, value);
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
        Report = null;
        ResultMessage = "Выполняется проверка заявок…";
        try
        {
            CheckReportViewModel result = await Task.Run(() =>
            {
                RequestCheckReport checkedRequests = checkService.Check(requests.Rows, history.Rows, operation.Token);
                return CheckReportViewModel.Create(checkedRequests, operation.Token);
            }, operation.Token);
            if (!operation.IsCancellationRequested)
            {
                Report = result;
                ResultMessage = "Проверка завершена.";
            }
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested)
        {
        }
        finally
        {
            activeCheck = null;
            CheckCommand.NotifyCanExecuteChanged();
        }
    }

    private void ResetCheck()
    {
        activeCheck?.Cancel();
        Report = null;
        ResultMessage = InitialMessage;
    }

    private void OnFileChanged(object? sender, PropertyChangedEventArgs eventArgs)
    {
        if (eventArgs.PropertyName == nameof(ExcelFileViewModel<RequestToCheck>.IsLoaded))
        {
            if (!Requests.IsLoaded || !History.IsLoaded)
                ResetCheck();
            CheckCommand.NotifyCanExecuteChanged();
        }
    }
}
