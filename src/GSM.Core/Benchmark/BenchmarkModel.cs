using System.Globalization;
using System.Text.Json;

namespace GSM.Core.Benchmark;

/// <summary>
/// Frame metrics from a list of frame times. Definitions (shown in the UI):
/// 1% low = 1000 / 99th-percentile frame time; 0.1% low = 1000 / 99.9th percentile.
/// 1% low needs ≥ 100 frames, 0.1% low ≥ 1000 frames — otherwise they are not reported.
/// </summary>
public sealed record FrameMetrics(int Frames, double DurationSeconds, double AvgFps, double? Low1Fps, double? Low01Fps,
    double AvgFrameTimeMs, double P99FrameTimeMs, double MaxFrameTimeMs, double? AvgCpuBusyMs = null, double? AvgGpuBusyMs = null,
    double? AvgDisplayLatencyMs = null)
{
    public static FrameMetrics Compute(IReadOnlyList<double> frameTimesMs, double? cpuBusy = null, double? gpuBusy = null, double? latency = null)
    {
        var ft = frameTimesMs.Where(x => x > 0 && double.IsFinite(x)).ToArray();
        if (ft.Length == 0) throw new InvalidDataException("A captura não contém quadros.");
        var sorted = ft.Order().ToArray();
        var total = ft.Sum();
        return new(ft.Length, total / 1000, 1000 * ft.Length / total,
            ft.Length >= 100 ? 1000 / Percentile(sorted, 99) : null,
            ft.Length >= 1000 ? 1000 / Percentile(sorted, 99.9) : null,
            total / ft.Length, Percentile(sorted, 99), sorted[^1], cpuBusy, gpuBusy, latency);
    }

    /// <summary>Nearest-rank percentile on an ascending array.</summary>
    public static double Percentile(double[] sorted, double p) =>
        sorted[Math.Clamp((int)Math.Ceiling(p / 100 * sorted.Length) - 1, 0, sorted.Length - 1)];
}

public sealed record SensorSummary(string Name, string Unit, double Avg, double Max);

public sealed class BenchmarkRun
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Label { get; set; } = "";
    /// <summary>Free text used to compare sets of runs, e.g. "antes" and "depois".</summary>
    public string Group { get; set; } = "";
    public string Game { get; init; } = "";
    public string Source { get; init; } = "";
    public DateTime Timestamp { get; init; } = DateTime.Now;
    public required FrameMetrics Metrics { get; init; }
    public List<SensorSummary> Sensors { get; init; } = [];
    public float[] FrameTimes { get; init; } = [];
}

/// <summary>Frame data read from a capture file.</summary>
public sealed record CaptureData(string Application, List<double> FrameTimes, double? CpuBusy, double? GpuBusy, double? DisplayLatency);

public static class CaptureParser
{
    /// <summary>PresentMon CSV (1.x/2.x columns). If several processes were captured, uses the one with most frames.</summary>
    public static CaptureData ParsePresentMonCsv(TextReader reader, string? process = null)
    {
        var header = (reader.ReadLine() ?? throw new InvalidDataException("CSV vazio.")).Split(',');
        int Col(params string[] names) => names.Select(n => Array.FindIndex(header, h => h.Trim().Equals(n, StringComparison.OrdinalIgnoreCase))).FirstOrDefault(i => i >= 0, -1);
        var app = Col("Application");
        var ft = Col("MsBetweenPresents", "FrameTime");
        if (ft < 0) throw new InvalidDataException("CSV sem coluna de frame time (MsBetweenPresents/FrameTime). Não parece ser do PresentMon.");
        var cpu = Col("MsCPUBusy", "CPUBusy");
        var gpu = Col("MsGPUBusy", "GPUBusy");
        var lat = Col("DisplayLatency", "MsDisplayLatency");

        var perApp = new Dictionary<string, (List<double> ft, List<double> cpu, List<double> gpu, List<double> lat)>(StringComparer.OrdinalIgnoreCase);
        static double? Num(string[] row, int i) => i >= 0 && i < row.Length && double.TryParse(row[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
        while (reader.ReadLine() is { } line)
        {
            var row = line.Split(',');
            var name = app >= 0 && app < row.Length ? row[app] : "?";
            if (process is not null && !name.Equals(process, StringComparison.OrdinalIgnoreCase)) continue;
            if (Num(row, ft) is not { } f) continue;
            if (!perApp.TryGetValue(name, out var d)) perApp[name] = d = ([], [], [], []);
            d.ft.Add(f);
            if (Num(row, cpu) is { } c) d.cpu.Add(c);
            if (Num(row, gpu) is { } g) d.gpu.Add(g);
            if (Num(row, lat) is { } l) d.lat.Add(l);
        }
        if (perApp.Count == 0) throw new InvalidDataException("Nenhum quadro encontrado no CSV" + (process is null ? "." : $" para {process}."));
        var (key, data) = perApp.MaxBy(kv => kv.Value.ft.Count);
        static double? Avg(List<double> v) => v.Count > 0 ? v.Average() : null;
        return new(key, data.ft, Avg(data.cpu), Avg(data.gpu), Avg(data.lat));
    }

    /// <summary>CapFrameX capture JSON: takes the first "MsBetweenPresents" array found.</summary>
    public static CaptureData ParseCapFrameX(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var arr = Find(doc.RootElement, "MsBetweenPresents") ?? throw new InvalidDataException("Arquivo sem dados de MsBetweenPresents. Não parece ser uma captura do CapFrameX.");
        var app = FindString(doc.RootElement, "ProcessName") ?? FindString(doc.RootElement, "GameName") ?? "CapFrameX";
        return new(app, [.. arr.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Number).Select(e => e.GetDouble())], null, null, null);
    }

    private static JsonElement? Find(JsonElement e, string name)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var p in e.EnumerateObject())
                {
                    if (p.Name == name && p.Value.ValueKind == JsonValueKind.Array) return p.Value;
                    if (Find(p.Value, name) is { } r) return r;
                }
                break;
            case JsonValueKind.Array:
                foreach (var i in e.EnumerateArray()) if (Find(i, name) is { } r) return r;
                break;
        }
        return null;
    }

    private static string? FindString(JsonElement e, string name)
    {
        if (e.ValueKind == JsonValueKind.Object)
            foreach (var p in e.EnumerateObject())
            {
                if (p.Name == name && p.Value.ValueKind == JsonValueKind.String) return p.Value.GetString();
                if (FindString(p.Value, name) is { } r) return r;
            }
        return null;
    }
}

public sealed record MetricComparison(string Metric, double MeanA, double SdA, double MeanB, double SdB, double DeltaPercent, string Verdict);

/// <summary>
/// Compares two groups of runs without inventing gains: with fewer than 3 runs per side it says "inconclusive";
/// otherwise a difference must exceed ~2 standard errors of the difference to be called consistent.
/// </summary>
public static class BenchmarkComparer
{
    private static readonly (string Name, Func<FrameMetrics, double?> Get, bool HigherIsBetter)[] Metrics =
    [
        ("FPS médio", m => m.AvgFps, true),
        ("1% low (FPS)", m => m.Low1Fps, true),
        ("0,1% low (FPS)", m => m.Low01Fps, true),
        ("Frame time médio (ms)", m => m.AvgFrameTimeMs, false),
        ("Frame time P99 (ms)", m => m.P99FrameTimeMs, false),
        ("Latência até a tela (ms)", m => m.AvgDisplayLatencyMs, false),
    ];

    public static List<MetricComparison> Compare(IReadOnlyList<BenchmarkRun> a, IReadOnlyList<BenchmarkRun> b)
    {
        var list = new List<MetricComparison>();
        foreach (var (name, get, higherBetter) in Metrics)
        {
            var va = a.Select(r => get(r.Metrics)).OfType<double>().ToArray();
            var vb = b.Select(r => get(r.Metrics)).OfType<double>().ToArray();
            if (va.Length == 0 || vb.Length == 0) continue;
            double ma = va.Average(), mb = vb.Average(), sa = Sd(va), sb = Sd(vb);
            var delta = ma == 0 ? 0 : (mb - ma) / ma * 100;
            string verdict;
            if (va.Length < 3 || vb.Length < 3) verdict = "Inconclusivo: faça pelo menos 3 execuções de cada lado";
            else if (Math.Abs(mb - ma) <= 2 * Math.Sqrt(sa * sa / va.Length + sb * sb / vb.Length)) verdict = "Dentro da variação normal entre execuções";
            else verdict = (mb > ma) == higherBetter ? "Melhora consistente" : "Piora consistente";
            list.Add(new(name, ma, sa, mb, sb, delta, verdict));
        }
        return list;
    }

    private static double Sd(double[] v) => v.Length < 2 ? 0 : Math.Sqrt(v.Sum(x => (x - v.Average()) * (x - v.Average())) / (v.Length - 1));
}

/// <summary>Runs as JSON files in %LOCALAPPDATA%\GamingSetupManager\benchmarks.</summary>
public sealed class BenchmarkStore(string? dir = null)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly string _dir = dir ?? Path.Combine(AppPaths.DataDir, "benchmarks");

    public List<BenchmarkRun> List() =>
        !Directory.Exists(_dir) ? [] :
        [.. Directory.EnumerateFiles(_dir, "*.json")
            .Select(f => { try { return JsonSerializer.Deserialize<BenchmarkRun>(File.ReadAllText(f), Json); } catch (JsonException) { return null; } })
            .OfType<BenchmarkRun>()
            .OrderByDescending(r => r.Timestamp)];

    public void Save(BenchmarkRun r)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, $"{r.Id:N}.json"), JsonSerializer.Serialize(r, Json));
    }

    public void Delete(BenchmarkRun r) => File.Delete(Path.Combine(_dir, $"{r.Id:N}.json"));
}
