using System.Windows.Controls;
using GSM.App.ViewModels;

namespace GSM.App.Views;

public partial class DashboardPage : Page
{
    public DashboardPage(DashboardViewModel vm)
    {
        DataContext = vm;
        InitializeComponent();
        Loaded += async (_, _) => { if (vm.CpuText == "…") await vm.LoadAsync(); };
    }
}
