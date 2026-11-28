using System.Windows.Controls;
using GSM.App.ViewModels;

namespace GSM.App.Views;

public partial class SecurityPage : Page
{
    public SecurityPage(SecurityViewModel vm)
    {
        DataContext = vm;
        InitializeComponent();
        Loaded += async (_, _) => await vm.LoadSecurityAsync();
    }
}
