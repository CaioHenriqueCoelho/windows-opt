using GSM.Core.Execution;
using GSM.Core.Security;
using GSM.Core.Tweaks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32;

namespace GSM.Core.Tests;

public class WindowsUpdatePauseSettingTests : IDisposable
{
    private const string PolicyKey = @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate";

    public void Dispose() => Registry.LocalMachine.DeleteSubKeyTree(PolicyKey, throwOnMissingSubKey: false);

    [SkippableFact]
    public void Write_pauses_and_read_reports_days_until_it_expires()
    {
        var s = new WindowsUpdatePauseSetting();
        Assert.Null(s.Read());
        s.Write("7");
        Assert.Equal("7", s.Read());

        // Backdate the start so the pause has already expired: Read must then report "not paused".
        using (var k = Registry.LocalMachine.CreateSubKey(PolicyKey, writable: true))
        {
            k!.SetValue("PauseQualityUpdatesStartTime", DateTime.Now.AddDays(-10).ToString("yyyy-MM-dd"));
            k.SetValue("PauseFeatureUpdatesStartTime", DateTime.Now.AddDays(-10).ToString("yyyy-MM-dd"));
        }
        Assert.Null(s.Read());

        s.Write("14");
        Assert.Equal("14", s.Read());
        s.Write(null);
        Assert.Null(s.Read());
    }

    [Fact]
    public void Write_rejects_out_of_range_or_malformed_days()
    {
        var s = new WindowsUpdatePauseSetting();
        Assert.Throws<ArgumentException>(() => s.Write("0"));
        Assert.Throws<ArgumentException>(() => s.Write("36"));
        Assert.Throws<ArgumentException>(() => s.Write("abc"));
        Assert.Throws<ArgumentException>(() => s.Write("7; Remove-Item C:\\ -Recurse"));
    }

    [Fact]
    public void Tweak_factory_validates_range_and_warns_before_applying()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => WindowsUpdatePauseSetting.Tweak(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => WindowsUpdatePauseSetting.Tweak(36));
        var t = WindowsUpdatePauseSetting.Tweak(7);
        Assert.Equal("security.pause-windows-update", t.Id);
        Assert.True(t.RequiresAdmin);
        Assert.False(string.IsNullOrWhiteSpace(t.DangerWarning));
        Assert.Contains("7", t.AppliedLabel);
    }

    [Fact]
    public void Same_id_regardless_of_duration_so_latest_active_finds_it() =>
        Assert.Equal(WindowsUpdatePauseSetting.Tweak(7).Id, WindowsUpdatePauseSetting.Tweak(35).Id);
}

public class DefenderStatusParsingTests
{
    [Fact]
    public void Parses_normal_ages_and_the_never_scanned_sentinel()
    {
        var s = DefenderService.ParseStatus("""
            {"RealTimeProtectionEnabled":true,"IsTamperProtected":true,"AMServiceEnabled":true,"QuickScanAge":2,"FullScanAge":4294967295}
            """)!;
        Assert.True(s.RealTimeProtectionEnabled);
        Assert.True(s.IsTamperProtected);
        Assert.Equal(2, s.QuickScanAgeDays);
        Assert.Equal(DefenderStatus.NeverScanned, s.FullScanAgeDays);
    }

    [Fact]
    public void Missing_or_empty_input_reports_null() =>
        Assert.Null(DefenderService.ParseStatus(""));
}

public class DefenderScanCpuLimitSettingTests
{
    [Fact]
    public void Write_rejects_out_of_range_values()
    {
        var s = new DefenderScanCpuLimitSetting(new ProcessRunner(NullLogger<ProcessRunner>.Instance));
        Assert.Throws<ArgumentException>(() => s.Write("4"));
        Assert.Throws<ArgumentException>(() => s.Write("101"));
        Assert.Throws<ArgumentException>(() => s.Write("20; Set-MpPreference -DisableRealtimeMonitoring $true"));
        Assert.Throws<ArgumentException>(() => s.Write(null));
    }

    [Fact]
    public void Factory_restores_defender_target_but_rejects_unknown_targets()
    {
        var runner = new ProcessRunner(NullLogger<ProcessRunner>.Instance);
        Assert.IsType<DefenderScanCpuLimitSetting>(SettingFactory.FromTarget("defender:scan-cpu-limit", runner));
        Assert.IsType<WindowsUpdatePauseSetting>(SettingFactory.FromTarget("winupdate:pause"));
        Assert.Throws<FormatException>(() => SettingFactory.FromTarget("defender:disable-realtime", runner));
    }

    [Fact]
    public void Restoring_defender_or_windows_update_targets_requires_admin()
    {
        Assert.True(TweakEngine.NeedsAdminToRestore("defender:scan-cpu-limit"));
        Assert.True(TweakEngine.NeedsAdminToRestore("winupdate:pause"));
    }
}

public class TweakCatalogSecurityTests
{
    private static readonly IReadOnlyList<Tweak> Catalog = TweakCatalog.Build(new ProcessRunner(NullLogger<ProcessRunner>.Instance));

    [Fact]
    public void Catalog_never_disables_defender_firewall_or_update_protection()
    {
        string[] forbidden = ["DisableRealtimeMonitoring", "DisableAntiSpyware", "DisableAntiVirus", "DisableTamperProtection",
            "EnableFirewall", "MpsSvc", "WindowsUpdate\\AU", "NoAutoUpdate"];
        var targets = Catalog.Where(t => !t.IsInformational).SelectMany(t => t.Values!()).Select(v => v.Setting.Target).ToList();
        Assert.DoesNotContain(targets, t => forbidden.Any(f => t.Contains(f, StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public void Security_category_has_the_scan_cpu_limit_tweak() =>
        Assert.Contains(Catalog, t => t.Id == "security.defender-scan-cpu-limit" && t.Meta.Category == TweakCategory.Seguranca);
}

/// <summary>Skips instead of failing when the test can't get HKLM write access (CI, non-admin runs).</summary>
public sealed class SkippableFactAttribute : FactAttribute
{
    public SkippableFactAttribute()
    {
        try
        {
            using var k = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate", writable: true);
            k?.SetValue("GSMProbe", 1);
            k?.DeleteValue("GSMProbe", throwOnMissingValue: false);
        }
        catch (UnauthorizedAccessException) { Skip = "Requires administrator (HKLM policy key)."; }
        catch (System.Security.SecurityException) { Skip = "Requires administrator (HKLM policy key)."; }
    }
}
