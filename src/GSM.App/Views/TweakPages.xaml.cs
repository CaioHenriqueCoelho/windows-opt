using System.Windows.Controls;
using GSM.App.ViewModels;

namespace GSM.App.Views;

public partial class WindowsTweaksPage : Page
{
    public WindowsTweaksPage(WindowsTweaksViewModel vm)
    {
        DataContext = vm;
        InitializeComponent();
        Loaded += async (_, _) => await vm.RefreshAsync(); // state may have changed elsewhere (History, other tools)
    }
}

public partial class AdvancedTweaksPage : Page
{
    public AdvancedTweaksPage(AdvancedTweaksViewModel vm)
    {
        DataContext = vm;
        InitializeComponent();
        Loaded += async (_, _) => await vm.RefreshAsync();
    }
}
