using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GSM.Core.Cleanup;
using GSM.Core.Execution;
using GSM.Core.Installation;
using GSM.Core.Startup;
using Microsoft.Extensions.Logging;

namespace GSM.App.ViewModels;

public sealed partial class CleanupTargetViewModel(CleanupTarget target) : ObservableObject
{
    public CleanupTarget Target { get; } = target;
    public bool HasWarning => Target.Warning is not null;
    public string AdminNote => Target.RequiresAdmin && !Elevation.IsElevated ? "Requer administrador para analisar e limpar" : "";

    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(SizeText), nameof(Preview))] private CleanupScan? _scan;

    public string SizeText => Scan is not null ? $"{Fmt.Bytes(Scan.Bytes)} · {Scan.Count} arquivo(s)"
        : Target.RequiresAdmin && !Elevation.IsElevated ? "analise como administrador" : "não analisado";
    public string Preview => Scan is null || Scan.Count == 0 ? "" :
        string.Join("\n", Scan.Files.Take(200)) + (Scan.Count > 200 ? $"\n… e mais {Scan.Count - 200} arquivo(s)" : "");
}

public sealed partial class StartupItemViewModel(StartupEntry entry) : ObservableObject
{
    public StartupEntry Entry { get; } = entry;
    public string State => Entry.IsEnabled ? "Ativado" : "Desativado";
    public string ToggleLabel => Entry.IsEnabled ? "Desativar" : "Ativar";
}

public sealed record DriveUsage(string Name, string Label, double Percent, string Text);
public sealed record ProgramSize(string Name, string Size, string Publisher);

public static class Fmt
{
    public static string Bytes(long b) => b switch
    {
        >= 1L << 30 => $"{b / (double)(1L << 30):0.##} GB",
        >= 1L << 20 => $"{b / (double)(1L << 20):0.#} MB",
        >= 1L << 10 => $"{b / 1024.0:0} KB",
        _ => $"{b} B",
    };
}

public sealed partial class CleanupViewModel(CleanupService cleanup, MaintenanceService maintenance, TweakActions actions,
    ILogger<CleanupViewModel> log) : ObservableObject
{
    public ObservableCollection<CleanupTargetViewModel> Targets { get; } = [.. CleanupService.Targets.Select(t => new CleanupTargetViewModel(t))];
    public ObservableCollection<StartupItemViewModel> Startup { get; } = [];
    public IReadOnlyList<MaintenanceTask> MaintenanceTasks => MaintenanceService.Tasks;
    public ObservableCollection<DriveUsage> Drives { get; } = [];
    public ObservableCollection<ProgramSize> LargestPrograms { get; } = [];

    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(ScanCommand), nameof(CleanCommand), nameof(RunMaintenanceCommand))]
    private bool _isBusy;
    [ObservableProperty] private string _cleanStatus = "Clique em Analisar para ver o que pode ser removido.";
    [ObservableProperty] private string _startupStatus = "";
    [ObservableProperty] private string _maintenanceOutput = "";

    private bool NotBusy => !IsBusy;

    public void LoadStatic()
    {
        Drives.Clear();
        foreach (var d in DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType == DriveType.Fixed))
        {
            var used = d.TotalSize - d.AvailableFreeSpace;
            Drives.Add(new(d.Name, d.VolumeLabel, 100.0 * used / d.TotalSize, $"{Fmt.Bytes(used)} usados de {Fmt.Bytes(d.TotalSize)} · {Fmt.Bytes(d.AvailableFreeSpace)} livres"));
        }
        LargestPrograms.Clear();
        foreach (var p in InstalledPrograms.GetPrograms().Where(p => p.SizeKb > 0).DistinctBy(p => p.Name).OrderByDescending(p => p.SizeKb).Take(15))
            LargestPrograms.Add(new(p.Name, Fmt.Bytes(p.SizeKb * 1024), p.Publisher ?? ""));
        ReloadStartup();
    }

    private void ReloadStartup()
    {
        Startup.Clear();
        foreach (var e in StartupService.List()) Startup.Add(new(e));
        StartupStatus = $"{Startup.Count(s => s.Entry.IsEnabled)} de {Startup.Count} ativados. Desativar não apaga nada: é o mesmo controle do Gerenciador de Tarefas, registrado no Histórico.";
    }

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task ScanAsync()
    {
        IsBusy = true;
        CleanStatus = "Analisando…";
        try
        {
            // Admin-only folders can't be fully read as a normal user; a partial count would be misleading.
            foreach (var t in Targets.Where(t => !t.Target.RequiresAdmin || Elevation.IsElevated))
                t.Scan = await Task.Run(() => cleanup.Scan(t.Target));
            CleanStatus = $"Total encontrado: {Fmt.Bytes(Targets.Sum(t => t.Scan?.Bytes ?? 0))}. Marque o que deseja remover e revise a lista de arquivos." +
                          (Elevation.IsElevated ? "" : " Itens do sistema só são analisados no modo administrador.");
        }
        catch (Exception ex) { log.LogError(ex, "Scan failed"); CleanStatus = $"Erro na análise: {ex.Message}"; }
        finally { IsBusy = false; }
    }

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task CleanAsync()
    {
        var chosen = Targets.Where(t => t.IsSelected && t.Scan is { Count: > 0 }).ToList();
        if (chosen.Count == 0) { CleanStatus = "Analise e marque pelo menos um item com arquivos."; return; }
        if (chosen.Any(t => t.Target.RequiresAdmin) && !TweakActions.EnsureAdmin()) return;

        var lines = string.Join("\n", chosen.Select(t => $"• {t.Target.Name}: {t.SizeText}"));
        var warnings = string.Join("\n", chosen.Where(t => t.HasWarning).Select(t => t.Target.Warning).Distinct());
        if (MessageBox.Show($"Serão removidos SOMENTE os arquivos listados na análise:\n\n{lines}\n\n{warnings}\n\nArquivos em uso serão ignorados. Continuar?",
                "Confirmar limpeza", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        IsBusy = true;
        try
        {
            long freed = 0; int skipped = 0;
            foreach (var t in chosen)
            {
                var r = await Task.Run(() => cleanup.Clean(t.Scan!));
                freed += r.FreedBytes; skipped += r.Skipped;
                t.Scan = await Task.Run(() => cleanup.Scan(t.Target));
                t.IsSelected = false;
            }
            CleanStatus = $"Liberado: {Fmt.Bytes(freed)}." + (skipped > 0 ? $" {skipped} arquivo(s) em uso ou protegidos foram mantidos." : "");
            LoadStatic();
        }
        catch (Exception ex) { log.LogError(ex, "Clean failed"); CleanStatus = $"Erro: {ex.Message}"; }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task ToggleStartupAsync(StartupItemViewModel item)
    {
        StartupStatus = $"{item.Entry.Name}: {await actions.ApplyAsync(StartupService.ToggleTweak(item.Entry, enable: !item.Entry.IsEnabled))}";
        var msg = StartupStatus;
        ReloadStartup();
        StartupStatus = msg;
    }

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task RunMaintenanceAsync(MaintenanceTask t)
    {
        if (!TweakActions.EnsureAdmin()) return;
        if (t.Confirm is not null && MessageBox.Show(t.Confirm, t.Name, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        IsBusy = true;
        MaintenanceOutput = $"{t.Name}…\n";
        var lines = new List<string>();
        try
        {
            var r = await maintenance.RunAsync(t, line =>
            {
                lock (lines) { lines.Add(line); if (lines.Count > 400) lines.RemoveAt(0); MaintenanceOutput = string.Join("\n", lines); }
            }, CancellationToken.None);
            MaintenanceOutput += $"\n\n— Finalizado (código {r.ExitCode}{(r.TimedOut ? ", tempo esgotado" : "")}).";
        }
        catch (Exception ex) { MaintenanceOutput += $"\nErro: {ex.Message}"; }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private void OpenAppsSettings() => Process.Start(new ProcessStartInfo("ms-settings:appsfeatures") { UseShellExecute = true });
}
