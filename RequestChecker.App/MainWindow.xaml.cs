using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using RequestChecker.App.ViewModels;
using RequestChecker.App.Views;
using RequestChecker.Core;

namespace RequestChecker.App;

public partial class MainWindow : Window
{
    private FreeRequestNumbersWindow? freeNumbersWindow;

    public MainWindow()
    {
        InitializeComponent();
        var viewModel = new MainViewModel(SelectExcelFile, SelectResultPath, RequestPassword);
        viewModel.PropertyChanged += OnMainPropertyChanged;
        DataContext = viewModel;
    }

    internal void ShowFreeNumbersWindow(FreeRequestNumberSearchResult result)
    {
        if (freeNumbersWindow is { IsVisible: true })
        {
            freeNumbersWindow.Activate();
            return;
        }

        freeNumbersWindow = new FreeRequestNumbersWindow(result) { Owner = this };
        freeNumbersWindow.Closed += (_, _) => freeNumbersWindow = null;
        freeNumbersWindow.Show();
    }

    internal void CloseFreeNumbersWindow()
    {
        freeNumbersWindow?.Close();
        freeNumbersWindow = null;
    }

    private void OnMainPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(MainViewModel.Results) or nameof(MainViewModel.Report)
            && DataContext is MainViewModel { Results: null })
            CloseFreeNumbersWindow();
    }

    private string? RequestPassword(string fileName, bool incorrect)
    {
        var password = new PasswordBox { Margin = new Thickness(0, 10, 0, 12) };
        var panel = new StackPanel { Margin = new Thickness(16) };
        var dialog = new Window
        {
            Owner = this, Title = "Пароль книги Excel", Width = 390, SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false, Content = panel
        };
        panel.Children.Add(new TextBlock
        {
            Text = incorrect ? $"Неверный пароль. Повторите ввод для «{fileName}»." : $"Введите пароль для «{fileName}».",
            TextWrapping = TextWrapping.Wrap
        });
        System.Windows.Automation.AutomationProperties.SetName(password, "Пароль книги Excel");
        panel.Children.Add(password);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var open = new Button { Content = "Открыть", IsDefault = true, MinWidth = 85, Margin = new Thickness(0, 0, 8, 0) };
        open.Click += (_, _) => dialog.DialogResult = true;
        buttons.Children.Add(open);
        buttons.Children.Add(new Button { Content = "Отмена", IsCancel = true, MinWidth = 85 });
        panel.Children.Add(buttons);
        dialog.Loaded += (_, _) => password.Focus();
        string? value = dialog.ShowDialog() == true ? password.Password : null;
        password.Clear();
        return value;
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

    private string? SelectResultPath()
    {
        if (DataContext is MainViewModel { ExportsEncryptedWorkbook: true }
            && MessageBox.Show(this,
                "Результат будет сохранён без пароля. В выгрузку войдут значения и числовые форматы проверенного листа. Продолжить?",
                "Экспорт защищённой книги", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return null;

        var dialog = new SaveFileDialog
        {
            Title = "Скачать результат",
            Filter = "Отчёт Excel (*.xlsx)|*.xlsx",
            DefaultExt = ".xlsx",
            AddExtension = true,
            OverwritePrompt = true,
            FileName = "RequestChecker-результат.xlsx"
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
