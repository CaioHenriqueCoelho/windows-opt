using System.Windows.Controls;
using GSM.App.ViewModels;

namespace GSM.App.Views;

public partial class AppsPage : Page
{
    public AppsPage(AppsViewModel vm)
    {
        DataContext = vm;
        InitializeComponent();
        Loaded += async (_, _) => { if (vm.Groups.Count == 0 && vm.RefreshCommand.CanExecute(null)) await vm.RefreshAsync(); };
    }
}
