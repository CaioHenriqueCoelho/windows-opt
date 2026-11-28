using System.Windows.Controls;
using GSM.App.ViewModels;

namespace GSM.App.Views;

public partial class HardwarePage : Page
{
    public HardwarePage(HardwareViewModel vm)
    {
        DataContext = vm;
        InitializeComponent();
        Loaded += async (_, _) => { if (vm.Sections.Count == 0) await vm.RefreshAsync(); };
    }
}
