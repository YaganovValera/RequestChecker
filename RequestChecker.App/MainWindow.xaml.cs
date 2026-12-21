using System.Windows;
using Microsoft.Win32;
using RequestChecker.App.ViewModels;

namespace RequestChecker.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContext = new MainViewModel(SelectExcelFile);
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
}
