using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using RequestChecker.App.ViewModels;

namespace RequestChecker.App.Views;

public partial class CheckResultsView : UserControl
{
    private readonly DispatcherTimer freeNumberResizeTimer;
    private int renderedFreeNumberColumns;
    private bool freeNumberTableReady;

    public CheckResultsView()
    {
        InitializeComponent();
        freeNumberResizeTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(120)
        };
        freeNumberResizeTimer.Tick += (_, _) =>
        {
            freeNumberResizeTimer.Stop();
            SyncFreeNumberTable();
        };
        Unloaded += (_, _) => freeNumberResizeTimer.Stop();
        DataContextChanged += (_, args) =>
        {
            freeNumberResizeTimer.Stop();
            bool registry = args.NewValue is CheckReportViewModel { IsRegistry: true };
            RequestNumberColumn.Visibility = registry ? Visibility.Visible : Visibility.Collapsed;
            SourceRowColumn.Visibility = ResultStatusColumn.Visibility = registry ? Visibility.Collapsed : Visibility.Visible;
            RequestNumberColumn.DisplayIndex = registry ? 0 : 7;
            StatusPicker.Visibility = StatusPickerLabel.Visibility = registry ? Visibility.Collapsed : Visibility.Visible;
            StatusPickerColumn.Width = new GridLength(registry ? 0 : 178);
            renderedFreeNumberColumns = 0;
            freeNumberTableReady = false;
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
        if (!args.WidthChanged)
            return;

        if (!freeNumberTableReady)
        {
            SyncFreeNumberTable();
            return;
        }

        freeNumberResizeTimer.Stop();
        freeNumberResizeTimer.Start();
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

        if (freeNumberTableReady
            && renderedFreeNumberColumns == columns
            && FreeNumbersGrid.Columns.Count == columns)
            return;

        string[] selected = SelectedFreeNumberValues().ToArray();
        model.SetFreeNumberColumns(columns);
        EnsureFreeNumberColumns(columns);
        RestoreFreeNumberSelection(model, selected);
        freeNumberTableReady = FreeNumbersGrid.Columns.Count > 0;
    }

    private void EnsureFreeNumberColumns(int columns)
    {
        if (renderedFreeNumberColumns == columns && FreeNumbersGrid.Columns.Count == columns)
            return;

        var textStyle = (Style)FindResource("FreeNumberGridText");
        while (FreeNumbersGrid.Columns.Count > columns)
            FreeNumbersGrid.Columns.RemoveAt(FreeNumbersGrid.Columns.Count - 1);

        for (int index = FreeNumbersGrid.Columns.Count; index < columns; index++)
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

    private void RestoreFreeNumberSelection(CheckReportViewModel model, IReadOnlyList<string> selected)
    {
        if (selected.Count == 0)
            return;

        FreeNumbersGrid.UpdateLayout();
        FreeNumbersGrid.SelectedCells.Clear();
        IReadOnlyList<string> items = model.FreeRequestNumbers?.DisplayItems ?? [];
        if (items.Count == 0 || model.FreeNumberColumns <= 0)
            return;

        var positions = new Dictionary<string, int>(items.Count, StringComparer.Ordinal);
        for (int index = 0; index < items.Count; index++)
            positions.TryAdd(items[index], index);

        int columns = model.FreeNumberColumns;
        foreach (string value in selected.Distinct(StringComparer.Ordinal))
        {
            if (!positions.TryGetValue(value, out int index))
                continue;

            int row = index / columns;
            int column = index % columns;
            if (row < FreeNumbersGrid.Items.Count && column < FreeNumbersGrid.Columns.Count)
                FreeNumbersGrid.SelectedCells.Add(new DataGridCellInfo(FreeNumbersGrid.Items[row], FreeNumbersGrid.Columns[column]));
        }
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
