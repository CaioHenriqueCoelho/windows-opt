using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GSM.Core.Benchmark;
using GSM.Core.Execution;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace GSM.App.ViewModels;

public sealed partial class RunViewModel(BenchmarkRun run) : ObservableObject
{
    public BenchmarkRun Run { get; } = run;
    public string Title => $"{Run.Label}  ·  {Run.Game}  ·  {Run.Timestamp:dd/MM HH:mm}" + (Run.Group.Length > 0 ? $"  ·  grupo \"{Run.Group}\"" : "");
    public string Summary => BenchmarkViewModel.Describe(Run);
}

public sealed partial class BenchmarkViewModel(PresentMonService presentMon, BenchmarkStore store, ILogger<BenchmarkViewModel> log) : ObservableObject
{
    public ObservableCollection<RunViewModel> Runs { get; } = [];
    public ObservableCollection<string> Groups { get; } = [];
    public ObservableCollection<string> Processes { get; } = [];
    public ObservableCollection<MetricComparison> Comparison { get; } = [];

    [ObservableProperty] private string _presentMonStatus = "";
    [ObservableProperty] private bool _presentMonMissing;
    [ObservableProperty] private string _hwInfoStatus = "";
    [ObservableProperty] private string _processName = "";
    [ObservableProperty] private int _durationSeconds = 60;
    [ObservableProperty] private string _label = "";
    [ObservableProperty] private string _group = "antes";
    [ObservableProperty] private string _captureStatus = "";
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(CaptureCommand), nameof(DownloadPresentMonCommand))] private bool _isBusy;
    [ObservableProperty] private string? _groupA;
    [ObservableProperty] private string? _groupB;
    [ObservableProperty] private string _comparisonNote = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ChartTitle))] private RunViewModel? _selectedRun;
    [ObservableProperty] private PointCollection _chartPoints = [];
    [ObservableProperty] private string _chartScale = "";

    public const double ChartWidth = 1000, ChartHeight = 180;
    public string ChartTitle => SelectedRun is null ? "Selecione uma execução para ver o frame time" : $"Frame time — {SelectedRun.Run.Label}";
    private bool NotBusy => !IsBusy;

    public void Load()
    {
        PresentMonMissing = !presentMon.IsInstalled;
        PresentMonStatus = PresentMonMissing
            ? $"PresentMon não instalado. Ele é baixado do GitHub oficial da Intel (GameTechDev), versão {PresentMonService.Version}, ~1 MB, e só é aceito se o SHA-256 conferir."
            : $"PresentMon {PresentMonService.Version} instalado e verificado.";
        var hw = HwInfoReader.TryRead();
        HwInfoStatus = hw is null
            ? "HWiNFO64 não detectado. Para registrar temperaturas, clocks e uso da GPU: abra o HWiNFO64 (modo Sensores) e ative Settings > \"Shared Memory Support\". Sem ele, só o uso de CPU é registrado."
            : $"HWiNFO64 detectado ({hw.Count} leituras de sensores disponíveis).";
        Processes.Clear();
        foreach (var name in Process.GetProcesses().Where(p => { try { return p.MainWindowHandle != IntPtr.Zero; } catch { return false; } })
                     .Select(p => p.ProcessName + ".exe").Distinct(StringComparer.OrdinalIgnoreCase).Order())
            Processes.Add(name);
        ReloadRuns();
    }

    private void ReloadRuns()
    {
        Runs.Clear();
        var selectedId = SelectedRun?.Run.Id;
        foreach (var r in store.List()) Runs.Add(new(r));
        SelectedRun = Runs.FirstOrDefault(r => r.Run.Id == selectedId) ?? Runs.FirstOrDefault(); // newest run's chart by default
        Groups.Clear();
        foreach (var g in Runs.Select(r => r.Run.Group).Where(g => g.Length > 0).Distinct().Order()) Groups.Add(g);
        GroupA ??= Groups.FirstOrDefault(g => g == "antes") ?? Groups.FirstOrDefault();
        GroupB ??= Groups.FirstOrDefault(g => g == "depois") ?? Groups.Skip(1).FirstOrDefault();
    }

    public static string Describe(BenchmarkRun r)
    {
        var m = r.Metrics;
        var sb = new StringBuilder($"FPS médio {m.AvgFps:0.0}");
        sb.Append(m.Low1Fps is { } l1 ? $"  ·  1% low {l1:0.0}" : "  ·  1% low: poucos quadros");
        if (m.Low01Fps is { } l01) sb.Append($"  ·  0,1% low {l01:0.0}");
        sb.Append($"\nFrame time médio {m.AvgFrameTimeMs:0.00} ms  ·  P99 {m.P99FrameTimeMs:0.00} ms  ·  máx {m.MaxFrameTimeMs:0.0} ms  ·  {m.Frames} quadros em {m.DurationSeconds:0} s");
        if (m.AvgCpuBusyMs is { } c) sb.Append($"\nCPU ocupada {c:0.00} ms/quadro");
        if (m.AvgGpuBusyMs is { } g) sb.Append($"  ·  GPU ocupada {g:0.00} ms/quadro");
        if (m.AvgDisplayLatencyMs is { } l) sb.Append($"  ·  latência até a tela {l:0.0} ms");
        if (r.Sensors.Count > 0) sb.Append("\n" + string.Join("  ·  ", r.Sensors.Select(s => $"{s.Name} média {s.Avg:0} {s.Unit} (máx {s.Max:0})")));
        return sb.ToString();
    }

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task DownloadPresentMonAsync()
    {
        if (MessageBox.Show($"Baixar PresentMon-{PresentMonService.Version}-x64.exe ({PresentMonService.SizeBytes / 1024} KB)\nde {PresentMonService.DownloadUrl}\n\n" +
                            "O arquivo só será usado se o SHA-256 conferir com o publicado pela Intel.", "Baixar PresentMon",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        IsBusy = true;
        try
        {
            PresentMonStatus = "Baixando…";
            await presentMon.DownloadAsync(CancellationToken.None);
            Load();
        }
        catch (Exception ex)
        {
            log.LogError(ex, "PresentMon download failed");
            PresentMonStatus = $"Falha no download: {ex.Message}";
        }
        finally { IsBusy = false; }
    }

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task CaptureAsync()
    {
        if (!TweakActions.EnsureAdmin()) return;
        var process = ProcessName.Trim();
        if (DurationSeconds is < 10 or > 600) { CaptureStatus = "Duração entre 10 e 600 segundos."; return; }
        IsBusy = true;
        try
        {
            CaptureStatus = $"Capturando {process} por {DurationSeconds} s… mantenha o jogo em primeiro plano e repita sempre o mesmo trecho.";
            var sampler = new SensorSampler();
            var sampling = sampler.RunAsync(TimeSpan.FromSeconds(DurationSeconds), CancellationToken.None);
            var csv = await presentMon.CaptureAsync(process, DurationSeconds, CancellationToken.None);
            await sampling;
            try { SaveRun(await Task.Run(() => { using var r = new StreamReader(csv); return CaptureParser.ParsePresentMonCsv(r, process); }), "PresentMon", sampler.Summaries()); }
            finally { File.Delete(csv); }
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Capture failed");
            CaptureStatus = $"Falhou: {ex.Message}";
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private void ImportPresentMonCsv() => Import("CSV do PresentMon|*.csv", f => { using var r = new StreamReader(f); return CaptureParser.ParsePresentMonCsv(r); }, "CSV importado");

    [RelayCommand]
    private void ImportCapFrameX() => Import("Captura do CapFrameX|*.json", f => CaptureParser.ParseCapFrameX(File.ReadAllText(f)), "CapFrameX");

    private void Import(string filter, Func<string, CaptureData> parse, string source)
    {
        var dlg = new OpenFileDialog { Filter = filter };
        if (dlg.ShowDialog() != true) return;
        try { SaveRun(parse(dlg.FileName), source, []); }
        catch (Exception ex) { CaptureStatus = $"Arquivo inválido: {ex.Message}"; }
    }

    private void SaveRun(CaptureData d, string source, List<SensorSummary> sensors)
    {
        var run = new BenchmarkRun
        {
            Label = Label.Trim().Length > 0 ? Label.Trim() : $"{d.Application} {DateTime.Now:HH:mm}",
            Group = Group.Trim(),
            Game = d.Application,
            Source = source,
            Metrics = FrameMetrics.Compute(d.FrameTimes, d.CpuBusy, d.GpuBusy, d.DisplayLatency),
            Sensors = sensors,
            FrameTimes = [.. d.FrameTimes.Select(x => (float)x)],
        };
        store.Save(run);
        CaptureStatus = $"Salvo: {run.Label}.";
        ReloadRuns();
        SelectedRun = Runs.FirstOrDefault(r => r.Run.Id == run.Id);
    }

    partial void OnSelectedRunChanged(RunViewModel? value)
    {
        var ft = value?.Run.FrameTimes ?? [];
        if (ft.Length == 0) { ChartPoints = []; ChartScale = ""; return; }
        // Keep the worst frame of each bucket so spikes (stutter) stay visible after downsampling.
        var buckets = Math.Min(ft.Length, (int)ChartWidth);
        var yMax = Math.Max(value!.Run.Metrics.P99FrameTimeMs * 2, value.Run.Metrics.AvgFrameTimeMs * 3);
        var pts = new PointCollection(buckets);
        for (var i = 0; i < buckets; i++)
        {
            int from = i * ft.Length / buckets, to = Math.Max(from + 1, (i + 1) * ft.Length / buckets);
            var worst = ft[from..to].Max();
            pts.Add(new Point(i * ChartWidth / buckets, ChartHeight - Math.Min(worst, yMax) / yMax * ChartHeight));
        }
        ChartPoints = pts;
        ChartScale = $"Escala: 0 a {yMax:0} ms (picos acima são cortados no topo). Linha mais baixa = mais fluido.";
    }

    [RelayCommand]
    private void Delete(RunViewModel r)
    {
        if (MessageBox.Show($"Excluir a execução \"{r.Run.Label}\"?", "Excluir", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        store.Delete(r.Run);
        if (SelectedRun == r) SelectedRun = null;
        ReloadRuns();
    }

    [RelayCommand]
    private void Compare()
    {
        Comparison.Clear();
        var a = Runs.Where(r => r.Run.Group == GroupA).Select(r => r.Run).ToList();
        var b = Runs.Where(r => r.Run.Group == GroupB).Select(r => r.Run).ToList();
        if (GroupA is null || GroupB is null || GroupA == GroupB || a.Count == 0 || b.Count == 0)
        {
            ComparisonNote = "Escolha dois grupos diferentes, cada um com pelo menos uma execução (ex.: \"antes\" e \"depois\").";
            return;
        }
        foreach (var c in BenchmarkComparer.Compare(a, b)) Comparison.Add(c);
        var games = a.Concat(b).Select(r => r.Game).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        ComparisonNote = $"\"{GroupA}\": {a.Count} execução(ões)  ·  \"{GroupB}\": {b.Count} execução(ões)." +
                         (games > 1 ? " ATENÇÃO: os grupos incluem jogos diferentes; a comparação não é válida." : "") +
                         " Diferenças só são chamadas de consistentes com 3+ execuções por lado e acima de ~2 erros-padrão.";
    }

    [RelayCommand]
    private void ExportReport()
    {
        if (Comparison.Count == 0) Compare();
        var dlg = new SaveFileDialog { FileName = $"benchmark-{DateTime.Now:yyyyMMdd-HHmm}.md", Filter = "Relatório Markdown|*.md" };
        if (dlg.ShowDialog() != true) return;
        var sb = new StringBuilder($"# Relatório de benchmark — {DateTime.Now:dd/MM/yyyy HH:mm}\n\n");
        sb.Append("Definições: 1% low = 1000 / percentil 99 do frame time; 0,1% low = 1000 / percentil 99,9. Captura: PresentMon.\n\n");
        if (Comparison.Count > 0)
        {
            sb.Append($"## Comparação: \"{GroupA}\" × \"{GroupB}\"\n\n{ComparisonNote}\n\n| Métrica | {GroupA} (média ± dp) | {GroupB} (média ± dp) | Δ | Veredito |\n|---|---|---|---|---|\n");
            foreach (var c in Comparison) sb.Append($"| {c.Metric} | {c.MeanA:0.00} ± {c.SdA:0.00} | {c.MeanB:0.00} ± {c.SdB:0.00} | {c.DeltaPercent:+0.0;-0.0}% | {c.Verdict} |\n");
            sb.Append('\n');
        }
        sb.Append("## Execuções\n\n");
        foreach (var r in Runs) sb.Append($"### {r.Title}\n\n{r.Summary.Replace("\n", "  \n")}\n\n");
        File.WriteAllText(dlg.FileName, sb.ToString(), Encoding.UTF8);
        CaptureStatus = $"Relatório salvo em {dlg.FileName}";
    }

    [RelayCommand]
    private void OpenLatencyMon() => Process.Start(new ProcessStartInfo("https://www.resplendence.com/latencymon") { UseShellExecute = true });
}
