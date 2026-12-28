using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using RequestChecker.App.ViewModels;

namespace RequestChecker.App.Views;

public partial class CheckResultsView : UserControl
{
    private int renderedFreeNumberColumns;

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
            renderedFreeNumberColumns = 0;
            FreeNumbersGrid.Columns.Clear();
            if (!registry)
                ResultsTabs.SelectedIndex = 0;
            else
                SyncFreeNumberTable();
        };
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

    private void OnFreeNumbersGridLoaded(object sender, RoutedEventArgs args) => SyncFreeNumberTable();

    private void OnFreeNumbersSizeChanged(object sender, SizeChangedEventArgs args)
    {
        if (args.WidthChanged)
            SyncFreeNumberTable();
    }

    private void SyncFreeNumberTable()
    {
        if (DataContext is not CheckReportViewModel model || !model.IsRegistry)
            return;

        double width = FreeNumbersGrid.ActualWidth;
        if (width <= 1)
            return;

        int minCell = model.UsesCompactFreeNumbers ? 156 : 76;
        int columns = Math.Max(1, (int)Math.Floor(width / minCell));
        int items = model.FreeRequestNumbers?.DisplayItems.Count ?? 0;
        if (items > 0)
            columns = Math.Min(columns, items);

        model.SetFreeNumberColumns(columns);
        if (renderedFreeNumberColumns == columns)
            return;

        FreeNumbersGrid.Columns.Clear();
        var textStyle = (Style)FindResource("FreeNumberGridText");
        for (int index = 0; index < columns; index++)
        {
            FreeNumbersGrid.Columns.Add(new DataGridTextColumn
            {
                Binding = new Binding($"[{index}]"),
                Width = new DataGridLength(1, DataGridLengthUnitType.Star),
                MinWidth = 48,
                ElementStyle = textStyle,
                IsReadOnly = true
            });
        }

        renderedFreeNumberColumns = columns;
    }

    private void OnCanCopySelectedFreeNumbers(object sender, CanExecuteRoutedEventArgs args)
    {
        args.CanExecute = SelectedFreeNumberValues().Any();
        args.Handled = true;
    }

    private void OnCopySelectedFreeNumbers(object sender, ExecutedRoutedEventArgs args)
    {
        CopySelectedFreeNumbers();
        args.Handled = true;
    }

    public void CopySelectedFreeNumbers()
    {
        if (DataContext is not CheckReportViewModel model)
            return;

        string text = model.FormatSelectedFreeNumbers(SelectedFreeNumberValues());
        if (text.Length == 0)
            return;

        model.TryCopyText(text, "Свободные номера скопированы.");
    }

    private IEnumerable<string> SelectedFreeNumberValues()
    {
        foreach (DataGridCellInfo cell in FreeNumbersGrid.SelectedCells)
        {
            if (cell.Item is not FreeNumberTableRow row || cell.Column is null)
                continue;

            int index = FreeNumbersGrid.Columns.IndexOf(cell.Column);
            if (index < 0)
                continue;

            string value = row[index];
            if (!string.IsNullOrWhiteSpace(value))
                yield return value;
        }
    }
}
