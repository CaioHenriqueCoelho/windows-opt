using System.Windows.Controls;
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
