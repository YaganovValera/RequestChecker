using System.Windows;
using RequestChecker.Core;

namespace RequestChecker.App.Views;

public partial class FreeRequestNumbersWindow : Window
{
    private readonly FreeRequestNumberSearchResult result;

    public FreeRequestNumbersWindow(FreeRequestNumberSearchResult result)
    {
        this.result = result;
        InitializeComponent();
        DataContext = new FreeRequestNumbersView(result);
    }

    public string CopyText => result.CopyText;

    private void OnCopyAll(object sender, RoutedEventArgs args)
    {
        try
        {
            Clipboard.SetText(result.CopyText);
            if (DataContext is FreeRequestNumbersView view)
                view.CopyMessage = result.RequiresCompactDisplay
                    ? "Диапазоны скопированы."
                    : "Список скопирован.";
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            if (DataContext is FreeRequestNumbersView view)
                view.CopyMessage = "Не удалось скопировать список.";
        }
    }

    private void OnClose(object sender, RoutedEventArgs args) => Close();

    public sealed class FreeRequestNumbersView : ViewModels.ObservableObject
    {
        private string copyMessage = "";

        public FreeRequestNumbersView(FreeRequestNumberSearchResult result)
        {
            MinimumText = result.Minimum?.ToString() ?? "—";
            MaximumText = result.Maximum?.ToString() ?? "—";
            FreeCountText = result.HasValidNumbers ? result.FreeCount.ToString() : "—";
            DisplayItems = result.DisplayItems;
            StatusMessage = result.StatusMessage;
            HasStatusMessage = result.StatusMessage.Length > 0;
            WarningText = result.InvalidNumbersWarning;
            HasWarning = result.HasInvalidNumbers;
        }

        public string MinimumText { get; }
        public string MaximumText { get; }
        public string FreeCountText { get; }
        public IReadOnlyList<string> DisplayItems { get; }
        public string StatusMessage { get; }
        public bool HasStatusMessage { get; }
        public string WarningText { get; }
        public bool HasWarning { get; }

        public string CopyMessage
        {
            get => copyMessage;
            set => SetProperty(ref copyMessage, value);
        }
    }
}
