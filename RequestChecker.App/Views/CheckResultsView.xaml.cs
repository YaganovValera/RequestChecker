using System.Windows;
using System.Windows.Controls;
using RequestChecker.App.ViewModels;

namespace RequestChecker.App.Views;

public partial class CheckResultsView : UserControl
{
    public CheckResultsView()
    {
        InitializeComponent();
        DataContextChanged += (_, args) =>
        {
            bool registry = args.NewValue is CheckReportViewModel { IsRegistry: true };
            RequestNumberColumn.Visibility = registry ? Visibility.Visible : Visibility.Collapsed;
            SourceRowColumn.Visibility = ResultStatusColumn.Visibility = registry ? Visibility.Collapsed : Visibility.Visible;
            RequestNumberColumn.DisplayIndex = registry ? 0 : 7;
            StatusPicker.Visibility = StatusPickerLabel.Visibility = registry ? Visibility.Collapsed : Visibility.Visible;
            StatusPickerColumn.Width = new GridLength(registry ? 0 : 178);
            if (!registry && Window.GetWindow(this) is MainWindow main)
                main.CloseFreeNumbersWindow();
        };
    }

    private void OnOpenFreeNumbers(object sender, RoutedEventArgs args)
    {
        if (DataContext is CheckReportViewModel { FreeRequestNumbers: { } result }
            && Window.GetWindow(this) is MainWindow main)
            main.ShowFreeNumbersWindow(result);
    }

    private void OnResultsSizeChanged(object sender, SizeChangedEventArgs args)
    {
        bool stacked = args.NewSize.Width < 1050 && args.NewSize.Height >= 235;
        MasterRow.Height = new GridLength(stacked ? 1.4 : 1, GridUnitType.Star);
        DetailsRow.Height = stacked ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        DetailsColumn.Width = new GridLength(stacked ? 0 : Math.Clamp(args.NewSize.Width * 0.36, 245, 342));
        Grid.SetColumn(DetailsPanel, stacked ? 0 : 1);
        Grid.SetRow(DetailsPanel, stacked ? 1 : 0);
        DetailsPanel.Margin = stacked ? new Thickness(0, 8, 0, 0) : new Thickness(10, 0, 0, 0);
    }
}
