using System.Globalization;
using System.Windows.Data;
using RequestChecker.Core;

namespace RequestChecker.App.ViewModels;

public sealed class CheckStatusLabelConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is CheckStatus status ? CheckReportViewModel.StatusLabel(status) : "";

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}
