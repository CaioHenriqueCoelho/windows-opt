using System.Windows.Controls;
using GSM.App.ViewModels;

namespace GSM.App.Views;

public partial class HistoryPage : Page
{
    public HistoryPage(HistoryViewModel vm)
    {
        DataContext = vm;
        InitializeComponent();
        Loaded += (_, _) => vm.Reload();
    }
}
