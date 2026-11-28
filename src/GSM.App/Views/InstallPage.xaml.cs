using System.Windows.Controls;
using GSM.App.ViewModels;

namespace GSM.App.Views;

public partial class InstallPage : Page
{
    public InstallPage(InstallViewModel vm)
    {
        DataContext = vm;
        InitializeComponent();
        // First visit with WinGet present: show what is already installed.
        Loaded += (_, _) => { if (string.IsNullOrEmpty(vm.Summary) && vm.RefreshCommand.CanExecute(null)) vm.RefreshCommand.Execute(null); };
    }
}
