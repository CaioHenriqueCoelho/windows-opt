using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace GSM.Core.Benchmark;

public sealed record SensorReading(string Sensor, string Label, string Unit, double Value);

/// <summary>
/// HWiNFO64 "Shared Memory Support" (Global\HWiNFO_SENS_SM2). The user enables it in HWiNFO's settings;
/// the free version keeps it on for 12 hours at a time. Read-only.
/// </summary>
public static class HwInfoReader
{
    private const string MapName = @"Global\HWiNFO_SENS_SM2";
    public const uint Signature = 0x48576953; // C constant 'HWiS'; bytes in memory read "SiWH" (an inactive block reads "DEAD")

    public static List<SensorReading>? TryRead()
    {
        try
        {
            using var mmf = MemoryMappedFile.OpenExisting(MapName, MemoryMappedFileRights.Read);
            using var view = mmf.CreateViewStream(0, 0, MemoryMappedFileAccess.Read);
            using var ms = new MemoryStream();
            view.CopyTo(ms);
            return Parse(ms.ToArray());
        }
        catch (Exception ex) when (ex is FileNotFoundException or IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Header and element layout from the HWiNFO shared memory SDK (packed structs).</summary>
    public static List<SensorReading> Parse(byte[] b)
    {
        if (b.Length < 44 || BitConverter.ToUInt32(b, 0) != Signature) throw new InvalidDataException("Memória compartilhada do HWiNFO inválida.");
        int sensorOff = BitConverter.ToInt32(b, 20), sensorSize = BitConverter.ToInt32(b, 24), sensorCount = BitConverter.ToInt32(b, 28);
        int readOff = BitConverter.ToInt32(b, 32), readSize = BitConverter.ToInt32(b, 36), readCount = BitConverter.ToInt32(b, 40);

        string Str(int off, int len) => Encoding.UTF8.GetString(b, off, len).Split('\0')[0];
        var sensors = Enumerable.Range(0, sensorCount).Select(i =>
        {
            var o = sensorOff + i * sensorSize;
            var user = Str(o + 136, 128);
            return user.Length > 0 ? user : Str(o + 8, 128);
        }).ToArray();

        var list = new List<SensorReading>(readCount);
        for (var i = 0; i < readCount; i++)
        {
            var o = readOff + i * readSize;
            if (o + 316 > b.Length) break;
            var sensorIdx = BitConverter.ToInt32(b, o + 4);
            var label = Str(o + 140, 128);
            list.Add(new(sensorIdx >= 0 && sensorIdx < sensors.Length ? sensors[sensorIdx] : "", label.Length > 0 ? label : Str(o + 12, 128),
                Str(o + 268, 16), BitConverter.ToDouble(b, o + 284)));
        }
        return list;
    }
}

/// <summary>
/// Samples sensors once per second during a capture. Uses HWiNFO when available; otherwise only total CPU usage
/// (from GetSystemTimes) — temperatures and GPU data need HWiNFO.
/// </summary>
public sealed class SensorSampler
{
    private static readonly (string Name, string Unit, Regex Label)[] Wanted =
    [
        ("Temperatura da CPU", "°C", new(@"^CPU \(Tctl/Tdie\)$|^CPU Package$|^CPU Die", RegexOptions.IgnoreCase)),
        ("Temperatura da GPU", "°C", new(@"^GPU Temperature$", RegexOptions.IgnoreCase)),
        ("Uso da CPU", "%", new(@"^Total CPU Usage$", RegexOptions.IgnoreCase)),
        ("Uso da GPU", "%", new(@"^GPU Core Load$|^GPU Utilization$", RegexOptions.IgnoreCase)),
        ("Clock da CPU", "MHz", new(@"^Core Clocks \(avg\)$|^Average Effective Clock$", RegexOptions.IgnoreCase)),
        ("Clock da GPU", "MHz", new(@"^GPU Clock$", RegexOptions.IgnoreCase)),
    ];

    private readonly Dictionary<string, List<double>> _samples = [];
    public bool UsedHwInfo { get; private set; }

    public async Task RunAsync(TimeSpan duration, CancellationToken ct)
    {
        var (idle0, total0) = SystemTimes();
        var end = DateTime.UtcNow + duration;
        while (DateTime.UtcNow < end && !ct.IsCancellationRequested)
        {
            try { await Task.Delay(1000, ct); } catch (OperationCanceledException) { break; }
            var (idle1, total1) = SystemTimes();
            var hw = HwInfoReader.TryRead();
            if (hw is not null)
            {
                UsedHwInfo = true;
                foreach (var (name, unit, rx) in Wanted)
                    if (hw.FirstOrDefault(r => rx.IsMatch(r.Label) && r.Unit.Contains(unit.TrimStart('°'))) is { } r) Add(name, r.Value);
            }
            if (hw is null || !_samples.ContainsKey("Uso da CPU"))
                if (total1 > total0) Add("Uso da CPU", 100.0 * (1 - (double)(idle1 - idle0) / (total1 - total0)));
            (idle0, total0) = (idle1, total1);
        }
    }

    private void Add(string name, double v) { if (!_samples.TryGetValue(name, out var l)) _samples[name] = l = []; l.Add(v); }

    public List<SensorSummary> Summaries() =>
        [.. _samples.Select(kv => new SensorSummary(kv.Key, Wanted.First(w => w.Name == kv.Key).Unit, kv.Value.Average(), kv.Value.Max()))];

    [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    private static (long idle, long total) SystemTimes() => GetSystemTimes(out var i, out var k, out var u) ? (i, k + u) : (0, 0); // kernel time includes idle
}
