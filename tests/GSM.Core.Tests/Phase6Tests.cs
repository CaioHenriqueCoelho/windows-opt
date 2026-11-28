using System.Diagnostics;
using GSM.Core.Cleanup;
using GSM.Core.Execution;
using GSM.Core.Network;
using GSM.Core.Startup;
using GSM.Core.Tweaks;
using Microsoft.Extensions.Logging.Abstractions;

namespace GSM.Core.Tests;

public sealed class CleanupServiceTests : IDisposable
{
    private readonly string _base = Path.Combine(Path.GetTempPath(), $"gsm-clean-{Guid.NewGuid():N}");
    private readonly CleanupService _svc = new(NullLogger<CleanupService>.Instance);

    public CleanupServiceTests() => Directory.CreateDirectory(_base);

    public void Dispose()
    {
        // Remove the junction first so deleting the tree never walks into the "outside" folder through it.
        var link = Path.Combine(_base, "cache", "link");
        if (Directory.Exists(link)) Directory.Delete(link);
        Directory.Delete(_base, recursive: true);
    }

    private string File(string rel, DateTime? modified = null)
    {
        var p = Path.Combine(_base, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        System.IO.File.WriteAllText(p, "x");
        if (modified is { } m) System.IO.File.SetLastWriteTime(p, m);
        return p;
    }

    [Fact]
    public void Scan_lists_files_and_clean_deletes_exactly_them_without_following_junctions()
    {
        var root = Path.Combine(_base, "cache");
        var a = File(@"cache\a.bin");
        var b = File(@"cache\sub\b.bin");
        var outside = File(@"outside\keep.txt");
        // A junction inside the cache pointing outside it must not be followed.
        Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{Path.Combine(root, "link")}\" \"{Path.Combine(_base, "outside")}\"")
            { CreateNoWindow = true, UseShellExecute = false })!.WaitForExit();
        Assert.True(System.IO.File.Exists(Path.Combine(root, "link", "keep.txt"))); // junction really exists

        var target = new CleanupTarget("t", "t", "t", [root]);
        var scan = _svc.Scan(target);
        Assert.Equal([a, b], scan.Files.Order());
        Assert.Equal(2, scan.Bytes);

        var later = File(@"cache\later.bin"); // created after the preview: must survive
        var r = _svc.Clean(scan);
        Assert.Equal(2, r.Deleted);
        Assert.False(System.IO.File.Exists(a));
        Assert.True(System.IO.File.Exists(later));
        Assert.True(System.IO.File.Exists(outside));
        Assert.True(Directory.Exists(root));                         // root itself is kept
        Assert.False(Directory.Exists(Path.Combine(root, "sub")));   // emptied subfolder removed
    }

    [Fact]
    public void MinAge_keeps_recent_files()
    {
        var old = File(@"tmp\old.txt", DateTime.Now.AddDays(-3));
        File(@"tmp\new.txt");
        var scan = _svc.Scan(new CleanupTarget("t", "t", "t", [Path.Combine(_base, "tmp")], MinAge: TimeSpan.FromDays(1)));
        Assert.Equal([old], scan.Files);
    }

    [Fact]
    public void Clean_refuses_paths_outside_the_roots_even_if_listed()
    {
        var outside = File(@"outside\x.txt");
        var target = new CleanupTarget("t", "t", "t", [Path.Combine(_base, "cache")]);
        var r = _svc.Clean(new CleanupScan(target, [outside], 1));
        Assert.Equal(0, r.Deleted);
        Assert.True(System.IO.File.Exists(outside));
    }

    [Fact]
    public void Builtin_targets_never_point_at_personal_folders()
    {
        string[] personal = [Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Environment.GetFolderPath(Environment.SpecialFolder.Desktop), Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)];
        foreach (var root in CleanupService.Targets.SelectMany(t => t.Roots))
            Assert.DoesNotContain(personal, p => root.StartsWith(p, StringComparison.OrdinalIgnoreCase));
    }
}

public class StartupAndNetworkTests
{
    [Theory]
    [InlineData(null, true)]
    [InlineData("020000000000000000000000", true)]
    [InlineData("060000000000000000000000", true)]
    [InlineData("0300000066B2C2D5D2A3DA01", false)]
    [InlineData("0700000066B2C2D5D2A3DA01", false)]
    public void Startup_approved_flag(string? hex, bool enabled) => Assert.Equal(enabled, StartupService.IsEnabledFlag(hex));

    [Fact]
    public void Disabled_value_is_12_bytes_with_filetime()
    {
        var when = new DateTime(2026, 11, 28, 12, 0, 0, DateTimeKind.Local);
        var v = StartupService.DisabledValue(when);
        Assert.Equal(24, v.Length);
        Assert.StartsWith("03000000", v);
        Assert.Equal(when.ToFileTimeUtc(), BitConverter.ToInt64(Convert.FromHexString(v[8..])));
        Assert.False(StartupService.IsEnabledFlag(v));
    }

    [Fact]
    public void Binary_registry_round_trip()
    {
        using var k = new TestKey();
        var s = k.Setting("b", RegKind.Binary);
        s.Write(StartupService.EnabledValue);
        Assert.Equal(StartupService.EnabledValue, s.Read());
    }

    [Fact]
    public void Tcp_findings_flag_only_disabled_autotuning()
    {
        Assert.Single(NetworkService.TcpFindings("Receive Window Auto-Tuning Level    : disabled\n"));
        Assert.Single(NetworkService.TcpFindings("Nível de ajuste automático da janela de recepção : desabilitado\n"));
        Assert.Empty(NetworkService.TcpFindings("Receive Window Auto-Tuning Level    : normal\n"));
    }

    [Fact]
    public void Dns_setting_validates_addresses_before_running_anything()
    {
        var dns = new DnsSetting("{00000000-0000-0000-0000-000000000000}", new ProcessRunner(NullLogger<ProcessRunner>.Instance));
        Assert.Throws<ArgumentException>(() => dns.Write("1.1.1.1,& del C:\\"));
        Assert.Throws<ArgumentException>(() => dns.Write("::1"));
    }

    [Fact]
    public void Factory_restores_dns_targets_only_with_guid()
    {
        var runner = new ProcessRunner(NullLogger<ProcessRunner>.Instance);
        Assert.IsType<DnsSetting>(SettingFactory.FromTarget("dns:{6B29FC40-CA47-1067-B31D-00DD010662DA}", runner));
        Assert.Throws<FormatException>(() => SettingFactory.FromTarget("dns:Ethernet; whoami", runner));
    }

    [Fact]
    public async Task Top_cpu_processes_finds_a_process_actively_burning_cpu_and_respects_the_threshold()
    {
        // Spin a thread that is guaranteed to show up as CPU activity during the sampling window.
        using var cts = new System.Threading.CancellationTokenSource();
        var busy = Task.Run(() => { while (!cts.Token.IsCancellationRequested) { } }, cts.Token);
        try
        {
            var busyPid = Environment.ProcessId;
            var found = await NetworkService.TopCpuProcessesAsync(TimeSpan.FromMilliseconds(800), minPercent: 1, CancellationToken.None);
            Assert.Contains(found, p => p.Pid == busyPid);

            var strict = await NetworkService.TopCpuProcessesAsync(TimeSpan.FromMilliseconds(200), minPercent: 1_000_000, CancellationToken.None);
            Assert.Empty(strict);
        }
        finally { cts.Cancel(); await busy; }
    }
}
