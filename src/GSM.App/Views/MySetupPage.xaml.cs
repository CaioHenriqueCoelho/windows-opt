using System.Windows.Controls;
using GSM.App.ViewModels;

namespace GSM.App.Views;

public partial class MySetupPage : Page
{
    public MySetupPage(MySetupViewModel vm)
    {
        DataContext = vm;
        InitializeComponent();
        Loaded += (_, _) => vm.Reload();
    }
}
