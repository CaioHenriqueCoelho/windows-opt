using System.Diagnostics;
using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GSM.Core;
using GSM.Core.Execution;
using Microsoft.Extensions.Logging;

namespace GSM.App.ViewModels;

public sealed partial class SettingsViewModel(ILogger<SettingsViewModel> log) : ObservableObject
{
    public bool IsElevated => Elevation.IsElevated;
    public bool CanRelaunch => !Elevation.IsElevated;
    public string LogsDir => AppPaths.LogsDir;

    [ObservableProperty]
    private string _status = "";

    [RelayCommand]
    private void RelaunchAsAdmin()
    {
        var result = Elevation.RelaunchElevated();
        log.LogInformation("Relaunch as admin: {Result}", result);
        switch (result)
        {
            case RelaunchResult.Started: Application.Current.Shutdown(); break;
            case RelaunchResult.Cancelled: Status = "Elevação cancelada no UAC. O app continua como usuário comum."; break;
            default: Status = "Não foi possível reiniciar como administrador. Veja o log."; break;
        }
    }

    [RelayCommand]
    private void OpenLogsFolder()
    {
        Directory.CreateDirectory(AppPaths.LogsDir);
        Process.Start(new ProcessStartInfo(AppPaths.LogsDir) { UseShellExecute = true });
    }
}

