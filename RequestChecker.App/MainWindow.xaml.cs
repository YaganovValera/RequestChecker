using System.Windows;
using Microsoft.Win32;
using RequestChecker.App.ViewModels;

namespace RequestChecker.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContext = new MainViewModel(SelectExcelFile, SelectReportPath);
    }

    private string? SelectExcelFile()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Выберите файл Excel",
            Filter = "Книги Excel (*.xls;*.xlsx)|*.xls;*.xlsx",
            CheckFileExists = true
        };

        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    private string? SelectReportPath()
    {
        var dialog = new SaveFileDialog
        {
            Title = "Сохранить отчёт",
            Filter = "Отчёт Excel (*.xlsx)|*.xlsx",
            DefaultExt = ".xlsx",
            AddExtension = true,
            OverwritePrompt = true,
            FileName = "RequestChecker-отчёт.xlsx"
        };

        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }
}
