using System.IO;
using System.Windows;
using System.Windows.Threading;
using GSM.App.ViewModels;
using GSM.App.Views;
using GSM.Core;
using GSM.Core.Execution;
using GSM.Core.Benchmark;
using GSM.Core.Cleanup;
using GSM.Core.Hardware;
using GSM.Core.Network;
using GSM.Core.Profiles;
using Microsoft.Extensions.Logging;
using GSM.Core.Installation;
using GSM.Core.Tweaks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;

namespace GSM.App;

public partial class App : Application
{
    private IHost? _host;

    protected override void OnStartup(StartupEventArgs e)
    {
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Debug()
            .WriteTo.File(Path.Combine(AppPaths.LogsDir, "gsm-.log"),
                rollingInterval: RollingInterval.Day, retainedFileCountLimit: 14)
            .CreateLogger();
        Log.Information("Starting {Version} on {OS}, elevated={Elevated}",
            typeof(App).Assembly.GetName().Version, Environment.OSVersion, Elevation.IsElevated);

        // WPF formats bindings as en-US unless told otherwise; use the system culture (e.g. "134,36").
        var lang = System.Windows.Markup.XmlLanguage.GetLanguage(System.Globalization.CultureInfo.CurrentCulture.IetfLanguageTag);
        FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement), new FrameworkPropertyMetadata(lang));
        FrameworkContentElement.LanguageProperty.OverrideMetadata(typeof(System.Windows.Documents.TextElement), new FrameworkPropertyMetadata(lang)); // <Run>s

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, a) => Log.Fatal(a.ExceptionObject as Exception, "Unhandled exception");
        TaskScheduler.UnobservedTaskException += (_, a) => { Log.Error(a.Exception, "Unobserved task exception"); a.SetObserved(); };

        _host = Host.CreateDefaultBuilder()
            .UseSerilog()
            .ConfigureServices(s =>
            {
                s.AddSingleton<MainWindow>();
                s.AddSingleton<DashboardViewModel>();
                s.AddSingleton<SettingsViewModel>();
                s.AddSingleton<InstallViewModel>();
                s.AddSingleton<HardwareViewModel>();
                s.AddSingleton<HardwareService>();
                s.AddSingleton(_ => new ChangeJournal());
                s.AddSingleton<TweakEngine>();
                s.AddSingleton<TweakActions>();
                s.AddSingleton<WindowsTweaksViewModel>();
                s.AddSingleton<AdvancedTweaksViewModel>();
                s.AddSingleton<GSM.Core.Security.DefenderService>();
                s.AddSingleton<SecurityViewModel>();
                s.AddSingleton<HistoryViewModel>();
                s.AddSingleton<CleanupService>();
                s.AddSingleton<MaintenanceService>();
                s.AddSingleton<NetworkService>();
                s.AddSingleton<CleanupViewModel>();
                s.AddSingleton<NetworkViewModel>();
                s.AddSingleton(sp => new ProfileStore(AppCatalog.Load(), sp.GetRequiredService<TweakEngine>().Catalog,
                    sp.GetRequiredService<ILogger<ProfileStore>>()));
                s.AddSingleton<MySetupViewModel>();
                s.AddSingleton<GSM.Core.Apps.AppxService>();
                s.AddSingleton<AppsViewModel>();
                s.AddSingleton<PresentMonService>();
                s.AddSingleton(_ => new BenchmarkStore());
                s.AddSingleton<BenchmarkViewModel>();
                s.AddSingleton<ProcessRunner>();
                s.AddSingleton<WingetService>();
                foreach (var page in GSM.App.MainWindow.PageTypes) s.AddTransient(page);
            })
            .Build();
        _host.Start();

        var window = _host.Services.GetRequiredService<MainWindow>();
        MainWindow = window;
        window.Show();
        base.OnStartup(e);
    }

    private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error(e.Exception, "Unhandled UI exception");
        MessageBox.Show($"Ocorreu um erro inesperado:\n\n{e.Exception.Message}\n\nDetalhes no log: {AppPaths.LogsDir}",
            "Gaming Setup Manager", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true; // keep the app alive; each operation handles its own failure
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _host?.Dispose();
        Log.Information("Exit");
        Log.CloseAndFlush();
        base.OnExit(e);
    }
}

