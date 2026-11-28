using System.Windows.Controls;
using GSM.App.ViewModels;

namespace GSM.App.Views;

public partial class BenchmarkPage : Page
{
    public BenchmarkPage(BenchmarkViewModel vm)
    {
        DataContext = vm;
        InitializeComponent();
        Loaded += (_, _) => vm.Load();
    }
}
