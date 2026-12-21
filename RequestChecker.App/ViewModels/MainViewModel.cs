using System.ComponentModel;
using RequestChecker.Core;

namespace RequestChecker.App.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    private const string InitialMessage = "Здесь будут показаны результаты проверки.";
    private string resultMessage = InitialMessage;

    public MainViewModel(Func<string?> selectFile)
    {
        var reader = new ExcelWorkbookReader();
        Requests = new ExcelFileViewModel("Заявки для проверки", selectFile, reader);
        History = new ExcelFileViewModel("Ранее созданные заявки", selectFile, reader);

        CheckCommand = new RelayCommand(
            () => ResultMessage = "Проверка заявок пока не реализована.",
            () => Requests.IsLoaded && History.IsLoaded);
        ClearCommand = new RelayCommand(Clear, () => !Requests.IsLoading && !History.IsLoading);

        Requests.PropertyChanged += OnFileChanged;
        History.PropertyChanged += OnFileChanged;
    }

    public ExcelFileViewModel Requests { get; }
    public ExcelFileViewModel History { get; }
    public RelayCommand CheckCommand { get; }
    public RelayCommand ClearCommand { get; }

    public string ResultMessage
    {
        get => resultMessage;
        private set => SetProperty(ref resultMessage, value);
    }

    private void Clear()
    {
        Requests.Clear();
        History.Clear();
        ResultMessage = InitialMessage;
    }

    private void OnFileChanged(object? sender, PropertyChangedEventArgs eventArgs)
    {
        if (eventArgs.PropertyName == nameof(ExcelFileViewModel.IsLoading))
            ClearCommand.NotifyCanExecuteChanged();

        if (eventArgs.PropertyName == nameof(ExcelFileViewModel.IsLoaded))
            CheckCommand.NotifyCanExecuteChanged();

        if (eventArgs.PropertyName == nameof(ExcelFileViewModel.IsLoading)
            && sender is ExcelFileViewModel { IsLoading: true })
            ResultMessage = InitialMessage;
    }
}
