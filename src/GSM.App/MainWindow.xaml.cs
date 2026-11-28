using GSM.App.Views;
using GSM.Core.Execution;
using Wpf.Ui.Controls;

namespace GSM.App;

public partial class MainWindow : FluentWindow
{
    /// <summary>Every page reachable from the sidebar; registered in DI so pages can take services.</summary>
    public static readonly Type[] PageTypes =
    [
        typeof(DashboardPage), typeof(HardwarePage), typeof(InstallPage), typeof(AppsPage), typeof(WindowsTweaksPage),
        typeof(AdvancedTweaksPage), typeof(SecurityPage), typeof(NetworkPage), typeof(CleanupPage), typeof(BenchmarkPage),
        typeof(MySetupPage), typeof(HistoryPage), typeof(SettingsPage),
    ];

    public MainWindow(IServiceProvider services)
    {
        InitializeComponent();
        if (Elevation.IsElevated) TitleBar.Title += "  (Administrador)";
        RootNavigation.SetServiceProvider(services);
        // "--page InstallPage" opens straight on a page (used for shortcuts and click-free UI checks).
        var args = Environment.GetCommandLineArgs();
        var i = Array.IndexOf(args, "--page");
        var start = i >= 0 && i + 1 < args.Length ? PageTypes.FirstOrDefault(t => t.Name == args[i + 1]) : null;
        Loaded += (_, _) => RootNavigation.Navigate(start ?? typeof(DashboardPage));
    }
}
