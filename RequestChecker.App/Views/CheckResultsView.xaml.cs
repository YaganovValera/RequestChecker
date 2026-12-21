using System.Windows;
using System.Windows.Controls;

namespace RequestChecker.App.Views;

public partial class CheckResultsView : UserControl
{
    public CheckResultsView()
    {
        InitializeComponent();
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
