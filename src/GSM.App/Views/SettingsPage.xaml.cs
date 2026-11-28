using System.Windows.Controls;
using GSM.App.ViewModels;

namespace GSM.App.Views;

public partial class SettingsPage : Page
{
    public SettingsPage(SettingsViewModel vm)
    {
        DataContext = vm;
        InitializeComponent();
    }
}
