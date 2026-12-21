using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using RequestChecker.App.ViewModels;

namespace RequestChecker.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContext = new MainViewModel(SelectExcelFile, SelectReportPath, SelectResultPath);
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

    private string? SelectReportPath() =>
        SelectExportPath("Сохранить полный отчёт", "RequestChecker-отчёт.xlsx");

    private string? SelectResultPath() =>
        SelectExportPath("Скачать результат", "RequestChecker-результат.xlsx");

    private string? SelectExportPath(string title, string fileName)
    {
        var dialog = new SaveFileDialog
        {
            Title = title,
            Filter = "Отчёт Excel (*.xlsx)|*.xlsx",
            DefaultExt = ".xlsx",
            AddExtension = true,
            OverwritePrompt = true,
            FileName = fileName
        };

        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    private void OnHeaderSizeChanged(object sender, SizeChangedEventArgs args)
    {
        if (!args.WidthChanged)
            return;

        bool compact = args.NewSize.Width < 820;
        DockPanel.SetDock(HeaderActions, compact ? Dock.Bottom : Dock.Right);
        HeaderActions.Margin = compact ? new Thickness(0, 7, 0, 0) : new Thickness(10, 0, 0, 0);
    }
}
