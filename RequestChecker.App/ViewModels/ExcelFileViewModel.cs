using System.IO;
using RequestChecker.Core;

namespace RequestChecker.App.ViewModels;

public sealed class ExcelFileViewModel<T> : ObservableObject
{
    private readonly Func<string?> selectFile;
    private readonly ExcelWorkbookReader reader;
    private readonly Func<string, string, CancellationToken, string?, SheetValidationResult<T>> validate;
    private readonly Func<string, bool, string?>? requestPassword;
    private string? password;
    private CancellationTokenSource? activeOperation;
    private string? filePath;
    private string status = "Ожидает загрузки";
    private bool isLoading;
    private IReadOnlyList<string> sheets = [];
    private string? selectedSheet;
    private SheetValidationResult<T>? validationResult;

    public ExcelFileViewModel(string title, Func<string?> selectFile, ExcelWorkbookReader reader,
        Func<string, string, CancellationToken, string?, SheetValidationResult<T>> validate,
        Func<string, bool, string?>? requestPassword)
    {
        Title = title;
        this.selectFile = selectFile;
        this.reader = reader;
        this.validate = validate;
        this.requestPassword = requestPassword;
        SelectFileCommand = new RelayCommand(SelectFile, () => true);
    }

    public string Title { get; }
    public RelayCommand SelectFileCommand { get; }

    public string? FilePath
    {
        get => filePath;
        private set
        {
            if (SetProperty(ref filePath, value))
                NotifyPropertyChanged(nameof(FileName));
        }
    }

    public string FileName => Path.GetFileName(FilePath) ?? "Файл не выбран";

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
                NotifyPropertyChanged(nameof(IsLoaded));
        }
    }

    public bool IsLoaded => !IsLoading && ValidationResult is { StructureErrors.Count: 0 };

    public IReadOnlyList<string> Sheets
    {
        get => sheets;
        private set
        {
            if (SetProperty(ref sheets, value))
                NotifyPropertyChanged(nameof(HasSheets));
        }
    }

    public bool HasSheets => Sheets.Count > 0;

    public string? SelectedSheet
    {
        get => selectedSheet;
        set
        {
            if (!SetProperty(ref selectedSheet, value))
                return;

            if (value is not null && FilePath is string path)
                _ = ValidateSheetAsync(path, value);
            else if (HasSheets)
            {
                CancelOperation();
                ValidationResult = null;
                Status = "Выберите лист Excel.";
                IsLoading = false;
            }
        }
    }

    public SheetValidationResult<T>? ValidationResult
    {
        get => validationResult;
        private set
        {
            if (!SetProperty(ref validationResult, value))
                return;

            NotifyPropertyChanged(nameof(RecordCount));
            NotifyPropertyChanged(nameof(ValidRecordCount));
            NotifyPropertyChanged(nameof(InvalidRecordCount));
            NotifyPropertyChanged(nameof(IsLoaded));
        }
    }

    public string RecordCount => ValidationResult?.TotalCount.ToString() ?? "—";
    public string ValidRecordCount =>
        ValidationResult is { StructureErrors.Count: 0 } result ? result.ValidCount.ToString() : "—";
    public string InvalidRecordCount =>
        ValidationResult is { StructureErrors.Count: 0 } result ? result.InvalidCount.ToString() : "—";

    public void Clear()
    {
        CancelOperation();
        password = null;
        ValidationResult = null;
        ResetSelection();
        FilePath = null;
        Status = "Ожидает загрузки";
        IsLoading = false;
    }

    private async void SelectFile()
    {
        string? path = selectFile();
        if (path is null)
            return;

        CancellationTokenSource operation = BeginOperation("Загрузка файла…");
        password = null;
        ResetSelection();
        FilePath = path;
        try
        {
            var names = await ReadWithPasswordAsync(path, operation,
                candidate => reader.ReadSheetNames(path, operation.Token, candidate));
            if (names is not null && ReferenceEquals(activeOperation, operation))
            {
                Sheets = names;
                SelectedSheet = names[0];
            }
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested)
        {
        }
        catch (ExcelReadException exception)
        {
            if (ReferenceEquals(activeOperation, operation))
                Status = exception.Message;
        }
        finally
        {
            FinishOperation(operation);
        }
    }

    private async Task ValidateSheetAsync(string path, string sheet)
    {
        CancellationTokenSource operation = BeginOperation("Проверка данных листа…");
        try
        {
            var result = await ReadWithPasswordAsync(path, operation,
                candidate => validate(path, sheet, operation.Token, candidate));
            if (result is not null && ReferenceEquals(activeOperation, operation))
            {
                ValidationResult = result;
                Status = result.StructureErrors.Count > 0
                    ? string.Join(Environment.NewLine, result.StructureErrors)
                    : "Лист загружен";
            }
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested)
        {
        }
        catch (ExcelReadException exception)
        {
            if (ReferenceEquals(activeOperation, operation))
                Status = exception.Message;
        }
        finally
        {
            FinishOperation(operation);
        }
    }

    private async Task<TResult?> ReadWithPasswordAsync<TResult>(string path, CancellationTokenSource operation,
        Func<string?, TResult> read) where TResult : class
    {
        string? candidate = password;
        while (ReferenceEquals(activeOperation, operation))
        {
            try
            {
                TResult result = await Task.Run(() => read(candidate), operation.Token);
                if (ReferenceEquals(activeOperation, operation))
                    password = candidate;
                return result;
            }
            catch (ExcelPasswordRequiredException exception) when (requestPassword is not null)
            {
                if (!ReferenceEquals(activeOperation, operation))
                    return null;

                password = null;
                candidate = requestPassword(Path.GetFileName(path), exception.IncorrectPassword);
                if (candidate is null)
                {
                    if (ReferenceEquals(activeOperation, operation))
                        Status = "Ввод пароля отменён.";
                    return null;
                }
            }
        }

        return null;
    }

    private void ResetSelection()
    {
        SetProperty(ref selectedSheet, null, nameof(SelectedSheet));
        Sheets = [];
    }

    private CancellationTokenSource BeginOperation(string message)
    {
        CancelOperation();
        var operation = new CancellationTokenSource();
        activeOperation = operation;
        IsLoading = true;
        ValidationResult = null;
        Status = message;
        return operation;
    }

    private void CancelOperation()
    {
        CancellationTokenSource? previous = activeOperation;
        activeOperation = null;
        previous?.Cancel();
    }

    private void FinishOperation(CancellationTokenSource operation)
    {
        if (ReferenceEquals(activeOperation, operation))
        {
            activeOperation = null;
            IsLoading = false;
        }
        operation.Dispose();
    }
}
