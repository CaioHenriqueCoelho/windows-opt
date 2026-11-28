using System.Text;
using GSM.Core.Benchmark;

namespace GSM.Core.Tests;

public class BenchmarkTests
{
    [Fact]
    public void Metrics_from_frame_times()
    {
        // 990 frames at 10 ms + 10 frames at 50 ms: avg FPS from total time, lows from the tail.
        var ft = Enumerable.Repeat(10.0, 990).Concat(Enumerable.Repeat(50.0, 10)).ToList();
        var m = FrameMetrics.Compute(ft);
        Assert.Equal(1000, m.Frames);
        Assert.Equal(10.4, m.DurationSeconds, 3);
        Assert.Equal(1000 * 1000 / 10400.0, m.AvgFps, 3);
        Assert.Equal(100, m.Low1Fps!.Value, 3);   // P99 = 10 ms (990th of 1000)
        Assert.Equal(20, m.Low01Fps!.Value, 3);   // P99.9 = 50 ms
        Assert.Equal(50, m.MaxFrameTimeMs);
    }

    [Fact]
    public void Lows_are_not_reported_without_enough_frames()
    {
        var m = FrameMetrics.Compute(Enumerable.Repeat(16.6, 50).ToList());
        Assert.Null(m.Low1Fps);
        Assert.Null(m.Low01Fps);
        Assert.Throws<InvalidDataException>(() => FrameMetrics.Compute([]));
    }

    [Fact]
    public void Parses_presentmon_csv_picking_the_main_process()
    {
        const string csv = """
            Application,ProcessID,MsCPUBusy,MsGPUBusy,DisplayLatency,MsBetweenPresents
            game.exe,10,5.0,8.0,20.0,16.0
            game.exe,10,5.0,8.0,NA,17.0
            game.exe,10,5.0,8.0,22.0,15.0
            dwm.exe,20,1.0,1.0,5.0,7.0
            """;
        var d = CaptureParser.ParsePresentMonCsv(new StringReader(csv));
        Assert.Equal("game.exe", d.Application);
        Assert.Equal([16.0, 17.0, 15.0], d.FrameTimes);
        Assert.Equal(21.0, d.DisplayLatency); // "NA" (frame not displayed) is skipped
        Assert.Throws<InvalidDataException>(() => CaptureParser.ParsePresentMonCsv(new StringReader("a,b\n1,2\n")));
    }

    [Fact]
    public void Parses_capframex_json()
    {
        const string json = """{"Info":{"ProcessName":"cs2.exe"},"Runs":[{"CaptureData":{"TimeInSeconds":[0,0.01],"MsBetweenPresents":[10.0,12.5]}}]}""";
        var d = CaptureParser.ParseCapFrameX(json);
        Assert.Equal("cs2.exe", d.Application);
        Assert.Equal([10.0, 12.5], d.FrameTimes);
    }

    private static BenchmarkRun Run(double fps) => new() { Metrics = FrameMetrics.Compute(Enumerable.Repeat(1000 / fps, 200).ToList()) };

    [Fact]
    public void Comparison_does_not_invent_gains()
    {
        // One run per side: always inconclusive, however big the delta looks.
        var single = BenchmarkComparer.Compare([Run(100)], [Run(130)]).First();
        Assert.StartsWith("Inconclusivo", single.Verdict);

        // Noisy runs with a small delta: within variation.
        var noisy = BenchmarkComparer.Compare([Run(95), Run(100), Run(105)], [Run(97), Run(102), Run(107)]).First();
        Assert.Equal("Dentro da variação normal entre execuções", noisy.Verdict);

        // Tight runs with a clear delta: consistent improvement; frame time direction is inverted correctly.
        var cmp = BenchmarkComparer.Compare([Run(100), Run(101), Run(99)], [Run(120), Run(121), Run(119)]);
        Assert.Equal("Melhora consistente", cmp.Single(c => c.Metric == "FPS médio").Verdict);
        Assert.Equal("Melhora consistente", cmp.Single(c => c.Metric == "Frame time médio (ms)").Verdict);
        Assert.True(cmp.Single(c => c.Metric == "FPS médio").DeltaPercent > 15);
    }

    [Fact]
    public void Store_round_trip()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"gsm-bench-{Guid.NewGuid():N}");
        var store = new BenchmarkStore(dir);
        var r = Run(144);
        r.Group = "antes";
        store.Save(r);
        var back = store.List().Single();
        Assert.Equal("antes", back.Group);
        Assert.Equal(r.Metrics.AvgFps, back.Metrics.AvgFps, 6);
        store.Delete(back);
        Assert.Empty(store.List());
        Directory.Delete(dir, true);
    }

    [Fact]
    public void Parses_hwinfo_shared_memory_layout()
    {
        const int sensorOff = 44, sensorSize = 264, readOff = sensorOff + sensorSize, readSize = 316;
        var b = new byte[readOff + 2 * readSize];
        BitConverter.GetBytes(HwInfoReader.Signature).CopyTo(b, 0);
        foreach (var (off, v) in new[] { (20, sensorOff), (24, sensorSize), (28, 1), (32, readOff), (36, readSize), (40, 2) })
            BitConverter.GetBytes(v).CopyTo(b, off);
        Encoding.UTF8.GetBytes("CPU [#0]: AMD Ryzen 7 5800X3D").CopyTo(b, sensorOff + 8);
        void Reading(int i, string label, string unit, double value)
        {
            var o = readOff + i * readSize;
            Encoding.UTF8.GetBytes(label).CopyTo(b, o + 12);
            Encoding.UTF8.GetBytes(unit).CopyTo(b, o + 268);
            BitConverter.GetBytes(value).CopyTo(b, o + 284);
        }
        Reading(0, "CPU (Tctl/Tdie)", "°C", 71.5);
        Reading(1, "Total CPU Usage", "%", 43.0);

        var r = HwInfoReader.Parse(b);
        Assert.Equal(new SensorReading("CPU [#0]: AMD Ryzen 7 5800X3D", "CPU (Tctl/Tdie)", "°C", 71.5), r[0]);
        Assert.Equal(43.0, r[1].Value);
        Assert.Equal("SiWH", Encoding.ASCII.GetString(b, 0, 4)); // matches the SDK's in-memory signature
    }
}
