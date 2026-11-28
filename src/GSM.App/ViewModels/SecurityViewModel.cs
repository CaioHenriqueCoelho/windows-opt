using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GSM.Core.Hardware;
using GSM.Core.Security;
using GSM.Core.Tweaks;
using Microsoft.Extensions.Logging;

namespace GSM.App.ViewModels;

/// <summary>
/// Segurança: desempenho e agendamento ao redor do antivírus, nunca a proteção em si. Reuses the generic
/// tweak grid (Groups, from the base class) for the one plain apply/restore item (scan CPU limit) and adds
/// bespoke sections for the Defender status/CPU monitor, pausing Windows Update, and the Windows Security shortcut.
/// </summary>
public sealed partial class SecurityViewModel : TweaksViewModel
{
    private readonly DefenderService _defender;
    private readonly TweakActions _actions;
    private readonly ILogger<SecurityViewModel> _log;

    public SecurityViewModel(TweakActions actions, HardwareService hardware, DefenderService defender, ILogger<SecurityViewModel> log)
        : base(actions, hardware, log, TweakCategory.Seguranca)
    {
        _defender = defender;
        _actions = actions;
        _log = log;
    }

    [ObservableProperty] private string _defenderStatusText = "Lendo o estado do Defender…";
    [ObservableProperty] private string _defenderCpuText = "";
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(MeasureDefenderCpuCommand))] private bool _isMeasuringCpu;
    [ObservableProperty] private string _pauseStatusText = "";
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(PauseCommand), nameof(ResumeUpdatesCommand))] private bool _isPauseBusy;

    public async Task LoadSecurityAsync()
    {
        await RefreshAsync(); // base: the scan-CPU-limit tweak's current state

        try
        {
            var st = await Task.Run(_defender.GetStatus);
            DefenderStatusText = st is null
                ? "Não foi possível ler o estado do Windows Defender (pode haver outro antivírus em uso)."
                : $"Proteção em tempo real: {(st.RealTimeProtectionEnabled ? "ativa" : "DESATIVADA")} · " +
                  $"Proteção contra Adulteração: {(st.IsTamperProtected ? "ativa" : "desativada")} · " +
                  $"Última varredura rápida: {DescribeAge(st.QuickScanAgeDays)} · última completa: {DescribeAge(st.FullScanAgeDays)}.";
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Defender status failed");
            DefenderStatusText = $"Erro ao ler o Defender: {ex.Message}";
        }

        var pause = _actions.Engine.LatestActive("security.pause-windows-update");
        PauseStatusText = pause is null ? "Windows Update não está pausado." : $"Pausado desde {pause.Timestamp:dd/MM/yyyy} por {pause.Changes[0].New} dia(s).";
    }

    private static string DescribeAge(int? days) => days switch
    {
        null => "desconhecida", DefenderStatus.NeverScanned => "nunca", 0 => "hoje", 1 => "há 1 dia", _ => $"há {days} dias",
    };

    private bool NotMeasuring => !IsMeasuringCpu;

    [RelayCommand(CanExecute = nameof(NotMeasuring))]
    private async Task MeasureDefenderCpuAsync()
    {
        IsMeasuringCpu = true;
        DefenderCpuText = "Medindo por 3 segundos…";
        try
        {
            var pct = await DefenderService.GetCpuPercentAsync(TimeSpan.FromSeconds(3), CancellationToken.None);
            DefenderCpuText = pct is null
                ? "O processo do Defender (MsMpEng) não está em execução agora."
                : $"{pct:0.#}% de uso de CPU (todos os núcleos) nos últimos 3 segundos.";
        }
        catch (Exception ex) { DefenderCpuText = $"Erro: {ex.Message}"; }
        finally { IsMeasuringCpu = false; }
    }

    private bool NotPauseBusy => !IsPauseBusy;

    [RelayCommand(CanExecute = nameof(NotPauseBusy))]
    private async Task PauseAsync(string daysText)
    {
        var days = int.Parse(daysText);
        IsPauseBusy = true;
        try
        {
            var msg = await _actions.ApplyAsync(WindowsUpdatePauseSetting.Tweak(days));
            await LoadSecurityAsync();
            PauseStatusText = msg.StartsWith("Cancelado") || msg.StartsWith("Falhou") || msg.StartsWith("Requer") ? msg : PauseStatusText;
        }
        finally { IsPauseBusy = false; }
    }

    [RelayCommand(CanExecute = nameof(NotPauseBusy))]
    private async Task ResumeUpdatesAsync()
    {
        var rec = _actions.Engine.LatestActive("security.pause-windows-update");
        if (rec is null) { PauseStatusText = "Já não está pausado."; return; }
        IsPauseBusy = true;
        try
        {
            var msg = await _actions.RestoreAsync(rec);
            await LoadSecurityAsync();
            PauseStatusText = msg.Contains("Restaurado") ? "Windows Update retomado." : msg;
        }
        finally { IsPauseBusy = false; }
    }

    [RelayCommand]
    private static void OpenWindowsSecurity() => Process.Start(new ProcessStartInfo("windowsdefender://") { UseShellExecute = true });
}
