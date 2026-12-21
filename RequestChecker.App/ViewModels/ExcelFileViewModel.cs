using System.IO;
using RequestChecker.Core;

namespace RequestChecker.App.ViewModels;

public sealed class ExcelFileViewModel : ObservableObject
{
    private readonly Func<string?> selectFile;
    private readonly ExcelWorkbookReader reader;
    private string fileName = "Файл не выбран";
    private string status = "Ожидает загрузки";
    private bool isLoading;
    private IReadOnlyList<ExcelSheet> sheets = [];
    private ExcelSheet? selectedSheet;

    public ExcelFileViewModel(string title, Func<string?> selectFile, ExcelWorkbookReader reader)
    {
        Title = title;
        this.selectFile = selectFile;
        this.reader = reader;
        SelectFileCommand = new RelayCommand(SelectFile, () => !IsLoading);
    }

    public string Title { get; }
    public RelayCommand SelectFileCommand { get; }

    public string FileName
    {
        get => fileName;
        private set => SetProperty(ref fileName, value);
    }

    public string Status
    {
        get => status;
        private set => SetProperty(ref status, value);
    }

    public bool IsLoading
    {
        get => isLoading;
        private set
        {
            if (SetProperty(ref isLoading, value))
            {
                SelectFileCommand.NotifyCanExecuteChanged();
                NotifyPropertyChanged(nameof(IsLoaded));
            }
        }
    }

    public bool IsLoaded => !IsLoading && Sheets.Count > 0;

    public IReadOnlyList<ExcelSheet> Sheets
    {
        get => sheets;
        private set
        {
            if (SetProperty(ref sheets, value))
                NotifyPropertyChanged(nameof(IsLoaded));
        }
    }

    public ExcelSheet? SelectedSheet
    {
        get => selectedSheet;
        set
        {
            if (SetProperty(ref selectedSheet, value))
                NotifyPropertyChanged(nameof(SelectedRowCount));
        }
    }

    public string SelectedRowCount => SelectedSheet?.RowCount.ToString() ?? "—";

    public void Clear()
    {
        FileName = "Файл не выбран";
        Status = "Ожидает загрузки";
        SelectedSheet = null;
        Sheets = [];
    }

    private async void SelectFile()
    {
        string? path = selectFile();
        if (path is null)
            return;

        IsLoading = true;
        FileName = Path.GetFileName(path);
        Status = "Загрузка…";
        SelectedSheet = null;
        Sheets = [];

        try
        {
            Sheets = await Task.Run(() => reader.Read(path));
            SelectedSheet = Sheets[0];
            Status = "Файл загружен";
        }
        catch (ExcelReadException exception)
        {
            Status = exception.Message;
        }
        finally
        {
            IsLoading = false;
        }
    }
}
