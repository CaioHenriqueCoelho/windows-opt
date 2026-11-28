using System.Globalization;
using System.Windows.Controls;
using System.Windows.Data;
using GSM.App.ViewModels;

namespace GSM.App.Views;

public partial class NetworkPage : Page
{
    public NetworkPage(NetworkViewModel vm)
    {
        DataContext = vm;
        InitializeComponent();
        Loaded += (_, _) => vm.Load();
    }
}

public sealed class BytesToMb : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) => value is long b ? b / (1024.0 * 1024.0) : 0.0;
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}
