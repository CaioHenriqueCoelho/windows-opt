using GSM.Core.Hardware;

namespace GSM.Core.Tests;

public class RecommendationsTests
{
    private static readonly DateTime Now = new(2026, 11, 28);
    private static MemoryModule Ram(int rated, int configured, int type = 26) => new("DIMM", 8L << 30, rated, configured, "", "", type);
    private static List<Recommendation> Eval(SystemSnapshot s) => Recommendations.Evaluate(s, Now);

    [Fact]
    public void Healthy_system_has_no_recommendations()
    {
        var s = new SystemSnapshot
        {
            Displays = [new("DISPLAY1", "Mon", "GPU", 2560, 1440, 165, 165, true)],
            Memory = [Ram(3600, 3600), Ram(3600, 3600)],
            Gpus = [new("NVIDIA GeForce RTX 4070", "NVIDIA", "32.0", Now.AddDays(-30), null)],
            Disks = [new("SSD", "SSD", "NVMe", 1L << 40, "Saudável")],
            Windows = new("Windows 11", "Pro", "25H2", 26200, 1),
            SystemDriveFreeBytes = 500, SystemDriveTotalBytes = 1000,
        };
        // A healthy high-refresh PC with a dedicated GPU gets only the VRR tip, never a problem.
        var tips = Eval(s);
        Assert.All(tips, r => Assert.Equal(Severity.Info, r.Severity));
        Assert.Contains(tips, r => r.Detail.Contains("162 FPS")); // 165 Hz → cap 3 below
    }

    [Fact]
    public void Vrr_tip_only_for_high_refresh_with_dedicated_gpu()
    {
        var nvidia = new GpuInfo("RTX", "NVIDIA", "32", Now, null);
        Assert.DoesNotContain(Eval(new() { Displays = [new("D1", "M", "G", 1920, 1080, 60, 60, true)], Gpus = [nvidia] }), r => r.Title.Contains("G-SYNC"));
        Assert.DoesNotContain(Eval(new() { Displays = [new("D1", "M", "G", 1920, 1080, 144, 144, true)] }), r => r.Title.Contains("G-SYNC"));
        Assert.Contains(Eval(new() { Displays = [new("D1", "M", "G", 1920, 1080, 360, 360, true)], Gpus = [nvidia] }), r => r.Detail.Contains("357 FPS"));
    }

    [Fact]
    public void Resizable_bar_off_is_flagged_but_unknown_is_not()
    {
        Assert.Contains(Eval(new() { Gpus = [new("RTX", "NVIDIA", "32", Now, null, ResizableBar: false)] }), r => r.Title.Contains("Resizable BAR"));
        Assert.DoesNotContain(Eval(new() { Gpus = [new("RTX", "NVIDIA", "32", Now, null, ResizableBar: true)] }), r => r.Title.Contains("Resizable BAR"));
        Assert.DoesNotContain(Eval(new() { Gpus = [new("RX", "AMD", "32", Now, null)] }), r => r.Title.Contains("Resizable BAR"));
    }

    [Theory]
    [InlineData("    BAR1 Memory Usage\r\n        Total                             : 8192 MiB\r\n        Used : 1 MiB\r\n", true)]
    [InlineData("    BAR1 Memory Usage\n        Total                             : 256 MiB\n", false)]
    [InlineData("no bar section here", null)]
    public void Parses_nvidia_smi_bar1(string output, bool? expected) =>
        Assert.Equal(expected, HardwareService.ResizableBarFromNvidiaSmi(output));

    [Fact]
    public void Flags_monitor_below_max_refresh_but_not_59_vs_60()
    {
        Assert.Contains(Eval(new() { Displays = [new("D1", "Mon", "GPU", 1920, 1080, 60, 144, true)] }), r => r.Title.Contains("144 Hz"));
        Assert.Empty(Eval(new() { Displays = [new("D1", "Mon", "GPU", 1920, 1080, 59, 60, true)] }));
    }

    [Fact]
    public void Memory_rules()
    {
        Assert.Contains(Eval(new() { Memory = [Ram(3200, 2133), Ram(3200, 2133)] }), r => r.Severity == Severity.Warning && r.Title.Contains("nominal"));
        Assert.Contains(Eval(new() { Memory = [Ram(2133, 2133), Ram(2133, 2133)] }), r => r.Severity == Severity.Info && r.Title.Contains("JEDEC"));
        Assert.Contains(Eval(new() { Memory = [Ram(4800, 4800, 34), Ram(4800, 4800, 34)] }), r => r.Title.Contains("JEDEC"));
        Assert.Empty(Eval(new() { Memory = [Ram(6000, 6000, 34), Ram(6000, 6000, 34)] }));
        Assert.Contains(Eval(new() { Memory = [Ram(3600, 3600)] }), r => r.Title.Contains("single channel"));
    }

    [Fact]
    public void Gpu_driver_rules()
    {
        Assert.Contains(Eval(new() { Gpus = [new("Microsoft Basic Display Adapter", "Microsoft", "10.0", Now, null)] }), r => r.Severity == Severity.Critical);
        Assert.Contains(Eval(new() { Gpus = [new("Radeon RX 7800 XT", "Advanced Micro Devices, Inc.", "31.0", Now.AddDays(-400), null)] }), r => r.Title.Contains("Driver de vídeo de"));
        Assert.Empty(Eval(new() { Gpus = [new("Intel UHD 770", "Intel Corporation", "31.0", Now.AddDays(-400), null)] })); // iGPU: no nag
    }

    [Fact]
    public void Disk_space_windows_and_ordering()
    {
        var r = Eval(new()
        {
            Disks = [new("Old SSD", "SSD", "SATA", 1, "Crítico", WearPercent: 90)],
            SystemDriveFreeBytes = 5, SystemDriveTotalBytes = 100,
            Windows = new("Windows 10", "Pro", "22H2", 19045, 1),
        });
        Assert.Equal(Severity.Critical, r[0].Severity); // most severe first
        Assert.Contains(r, x => x.Title.Contains("desgaste"));
        Assert.Contains(r, x => x.Title.Contains("espaço livre"));
        Assert.Contains(r, x => x.Title.Contains("Windows 10"));
    }
}
