using System.Windows.Controls;
using GSM.App.ViewModels;

namespace GSM.App.Views;

public partial class CleanupPage : Page
{
    public CleanupPage(CleanupViewModel vm)
    {
        DataContext = vm;
        InitializeComponent();
        Loaded += (_, _) => vm.LoadStatic();
    }
}
