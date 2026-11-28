using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GSM.Core.Execution;
using GSM.Core.Hardware;
using Microsoft.Extensions.Logging;
using Wpf.Ui.Controls;

namespace GSM.App.ViewModels;

public sealed record RecommendationItem(Recommendation Rec)
{
    public SymbolRegular Icon => Rec.Severity switch
    {
        Severity.Critical => SymbolRegular.ErrorCircle24,
        Severity.Warning => SymbolRegular.Warning24,
        _ => SymbolRegular.Info24,
    };
    public string Color => Rec.Severity switch { Severity.Critical => "#FFFF6B6B", Severity.Warning => "#FFFFC857", _ => "#FF60CDFF" };
    public bool HasAction => Rec.ActionUri is not null;
}

public sealed partial class DashboardViewModel(HardwareService hardware, ILogger<DashboardViewModel> log) : ObservableObject
{
    public string ComputerName { get; } = Environment.MachineName;
    public string PrivilegeText { get; } = Elevation.IsElevated
        ? "Executando como administrador"
        : "Usuário comum — operações administrativas pedirão elevação";

    public ObservableCollection<RecommendationItem> Recommendations { get; } = [];

    [ObservableProperty] private string _cpuText = "…";
    [ObservableProperty] private string _gpuText = "…";
    [ObservableProperty] private string _ramText = "…";
    [ObservableProperty] private string _windowsText = "…";
    [ObservableProperty] private string _status = "Analisando o computador…";
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _allGood;

    public async Task LoadAsync(bool force = false)
    {
        IsLoading = true;
        try
        {
            var s = await hardware.GetAsync(force);
            CpuText = s.Cpu is { } c ? $"{c.Name}\n{c.Cores} núcleos / {c.Threads} threads" : "Não detectado";
            GpuText = s.Gpus.Count > 0 ? string.Join("\n", s.Gpus.Select(g => g.Name)) : "Não detectado";
            RamText = s.Memory.Count > 0
                ? $"{HardwareViewModel.Gb(s.TotalMemoryBytes)} · {s.Memory.Count} módulos\n{s.Memory.Min(m => m.ConfiguredMts)} MT/s"
                : "Não detectado";
            WindowsText = s.Windows is { } w ? $"{w.Name} {w.Edition} {w.DisplayVersion}\nBuild {w.Build}.{w.Ubr}" : "Não detectado";

            Recommendations.Clear();
            foreach (var r in Core.Hardware.Recommendations.Evaluate(s, DateTime.Now)) Recommendations.Add(new(r));
            AllGood = Recommendations.All(r => r.Rec.Severity == Severity.Info); // tips alone don't mean something is wrong
            var problems = Recommendations.Count(r => r.Rec.Severity != Severity.Info);
            Status = $"{problems} problema(s) e {Recommendations.Count - problems} dica(s).";
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Dashboard load failed");
            Status = $"Erro no diagnóstico: {ex.Message}";
        }
        finally { IsLoading = false; }
    }

    [RelayCommand]
    private Task RefreshAsync() => LoadAsync(force: true);

    [RelayCommand]
    private void OpenAction(string uri)
    {
        // Only Windows Settings pages and the one cited guide; recommendations never open arbitrary links.
        if (!uri.StartsWith("ms-settings:", StringComparison.Ordinal) && uri != Core.Hardware.Recommendations.BlurBustersGuide) return;
        Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
    }
}
