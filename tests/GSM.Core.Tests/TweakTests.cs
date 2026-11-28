using GSM.Core.Execution;
using GSM.Core.Tweaks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32;

namespace GSM.Core.Tests;

/// <summary>Uses a throwaway HKCU key, so tests touch nothing real.</summary>
public sealed class TestKey : IDisposable
{
    public string Path { get; } = $@"Software\GamingSetupManagerTests\{Guid.NewGuid():N}";
    public RegistrySetting Setting(string name, RegKind kind = RegKind.DWord) => new(RegistryHive.CurrentUser, Path, name, kind);
    public void Dispose()
    {
        Registry.CurrentUser.DeleteSubKeyTree(Path, throwOnMissingSubKey: false);
        using var parent = Registry.CurrentUser.OpenSubKey(@"Software\GamingSetupManagerTests");
        if (parent is { SubKeyCount: 0 }) Registry.CurrentUser.DeleteSubKey(@"Software\GamingSetupManagerTests", throwOnMissingSubKey: false);
    }
}

public class RegistrySettingTests
{
    [Theory]
    [InlineData(RegKind.DWord, "4294967295")] // max DWORD survives the signed int round trip
    [InlineData(RegKind.String, "hello")]
    [InlineData(RegKind.MultiString, "a\nb")]
    [InlineData(RegKind.Binary, "9012038010000000")] // the "best performance" UserPreferencesMask value
    public void Round_trips_values_and_absence(RegKind kind, string value)
    {
        using var k = new TestKey();
        var s = k.Setting("v", kind);
        Assert.Null(s.Read());
        s.Write(value);
        Assert.Equal(value, s.Read());
        s.Write(null);
        Assert.Null(s.Read());
    }

    [Fact]
    public void Target_parses_back_to_the_same_setting()
    {
        using var k = new TestKey();
        var s = k.Setting("x", RegKind.MultiString);
        var parsed = SettingFactory.FromTarget(s.Target);
        Assert.Equal(s.Target, parsed.Target);
        Assert.Throws<FormatException>(() => SettingFactory.FromTarget("evil:rm -rf"));
    }

    [Fact]
    public void DirectX_map_keeps_other_keys()
    {
        var map = DirectXGlobalSetting.ParseMap("SwapEffectUpgradeEnable=1;AutoHDREnable=1;");
        map["VRROptimizeEnable"] = "1";
        var round = DirectXGlobalSetting.ParseMap(DirectXGlobalSetting.Format(map));
        Assert.Equal("1", round["SwapEffectUpgradeEnable"]);
        Assert.Equal("1", round["AutoHDREnable"]);
        Assert.Equal("1", round["VRROptimizeEnable"]);
        Assert.Empty(DirectXGlobalSetting.ParseMap(null));
    }

    [Fact]
    public void Mouse_acceleration_values_are_validated()
    {
        Assert.Equal([6, 10, 1], MouseAccelerationSetting.Parse("6,10,1"));
        Assert.Throws<ArgumentException>(() => MouseAccelerationSetting.Parse("1,2"));
        Assert.Throws<ArgumentException>(() => MouseAccelerationSetting.Parse("-1,0,0"));
        Assert.Throws<ArgumentException>(() => MouseAccelerationSetting.Parse("a,b,c"));
        Assert.Matches(@"^\d+,\d+,\d+$", new MouseAccelerationSetting().Read()!); // reads the live value without changing it
        Assert.IsType<MouseAccelerationSetting>(SettingFactory.FromTarget("mouse:acceleration"));
    }

    [Fact]
    public void Bcd_parsing()
    {
        const string output = "Carregador de Inicialização do Windows\r\n-------------------\r\nidentifier              {current}\r\nuseplatformclock        Sim\r\nnx                      OptIn\r\n";
        Assert.Equal("Sim", BcdSetting.ParseElement(output, "useplatformclock"));
        Assert.Null(BcdSetting.ParseElement(output, "disabledynamictick"));
        Assert.True(BcdSetting.IsYes("Sim"));
        Assert.True(BcdSetting.IsYes("Yes"));
        Assert.False(BcdSetting.IsYes("Não"));
    }
}

public class TweakEngineTests
{
    private sealed class Failing(string target) : ISetting
    {
        public string Target => target;
        public string? Read() => "a";
        public void Write(string? value) => throw new IOException("boom");
    }

    private static Tweak MakeTweak(params (ISetting, string?)[] values) => new()
    {
        Id = "test.tweak",
        Meta = new("Teste", "", "", "", "", "", false, "", Evidence.Comprovado, TweakCategory.Sistema),
        Values = () => values,
    };

    private static (TweakEngine engine, string journalPath) NewEngine()
    {
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"gsm-journal-{Guid.NewGuid():N}.json");
        return (new TweakEngine(new ProcessRunner(NullLogger<ProcessRunner>.Instance), new ChangeJournal(path), NullLogger<TweakEngine>.Instance), path);
    }

    [Fact]
    public void Apply_records_originals_skips_unchanged_and_revert_restores()
    {
        using var k = new TestKey();
        var a = k.Setting("a"); a.Write("5");
        var b = k.Setting("b"); // absent
        var c = k.Setting("c"); c.Write("1"); // already desired
        var t = MakeTweak((a, "0"), (b, "1"), (c, "1"));
        var (engine, path) = NewEngine();

        Assert.False(t.GetState().IsApplied);
        var rec = engine.Apply(t)!;
        Assert.True(rec.Success);
        Assert.Equal([new ValueChange(a.Target, "5", "0"), new ValueChange(b.Target, null, "1")], rec.Changes);
        Assert.True(t.GetState().IsApplied);
        Assert.Null(engine.Apply(t)); // nothing left to change → not journaled again

        Assert.Equal(RevertOutcome.Reverted, engine.Revert(rec, force: false).Outcome);
        Assert.Equal("5", a.Read());
        Assert.Null(b.Read()); // absent again, not "0"
        Assert.NotNull(new ChangeJournal(path).Records.Single().RevertedAt); // persisted
        File.Delete(path);
    }

    [Fact]
    public void Revert_detects_external_change_and_only_overwrites_when_forced()
    {
        using var k = new TestKey();
        var a = k.Setting("a"); a.Write("5");
        var (engine, path) = NewEngine();
        var rec = engine.Apply(MakeTweak((a, "0")))!;

        a.Write("7"); // someone else changed it
        var r = engine.Revert(rec, force: false);
        Assert.Equal(RevertOutcome.Drift, r.Outcome);
        Assert.Equal(new DriftItem(a.Target, "7", "0", "5"), r.Drift.Single());
        Assert.Equal("7", a.Read()); // untouched

        Assert.Equal(RevertOutcome.Reverted, engine.Revert(rec, force: true).Outcome);
        Assert.Equal("5", a.Read());
        File.Delete(path);
    }

    [Fact]
    public void Failed_apply_rolls_back_and_is_journaled_as_failure()
    {
        using var k = new TestKey();
        var a = k.Setting("a"); a.Write("5");
        var (engine, path) = NewEngine();
        var rec = engine.Apply(MakeTweak((a, "0"), (new Failing("reg:HKCU\\x|y|DWord"), "b")))!;
        Assert.False(rec.Success);
        Assert.Contains("boom", rec.Error);
        Assert.Equal("5", a.Read()); // first write was rolled back
        File.Delete(path);
    }

    [Fact]
    public void Import_merges_by_id_and_rejects_unknown_targets()
    {
        var (engine, path) = NewEngine();
        var good = System.IO.Path.GetTempFileName();
        var bad = System.IO.Path.GetTempFileName();
        var other = new ChangeJournal(System.IO.Path.GetTempFileName() + ".json");
        other.Add(new() { TweakId = "x", TweakName = "x", Success = true, Changes = [new("reg:HKCU\\a|b|DWord", "1", "0")] });
        other.Export(good);
        File.WriteAllText(bad, File.ReadAllText(good).Replace("reg:HKCU", "evil:HKCU"));

        Assert.Equal(1, engine.Journal.Import(good, engine.IsValidTarget));
        Assert.Equal(0, engine.Journal.Import(good, engine.IsValidTarget)); // same ids → nothing new
        Assert.Throws<InvalidDataException>(() => engine.Journal.Import(bad, engine.IsValidTarget));
        File.Delete(path);
    }
}

public class TweakCatalogTests
{
    private static readonly IReadOnlyList<Tweak> Catalog = TweakCatalog.Build(new ProcessRunner(NullLogger<ProcessRunner>.Instance));

    [Fact]
    public void Ids_are_unique() => Assert.Equal(Catalog.Count, Catalog.Select(t => t.Id).Distinct().Count());

    [Fact]
    public void Never_touches_security_update_or_services()
    {
        string[] forbidden = ["Windows Defender", "SharedAccess", "WindowsUpdate", @"CurrentControlSet\Services", "EnableLUA", "SmartScreen"];
        var targets = Catalog.Where(t => !t.IsInformational).SelectMany(t => t.Values!()).Select(v => v.Setting.Target).ToList();
        Assert.NotEmpty(targets);
        Assert.DoesNotContain(targets, t => forbidden.Any(f => t.Contains(f, StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public void Security_and_boot_changes_require_admin_and_explicit_warning()
    {
        foreach (var t in Catalog.Where(t => t.Id is "advanced.hvci-off" || t.Id.Contains("remove-")))
        {
            Assert.True(t.RequiresAdmin, t.Id);
            Assert.False(string.IsNullOrWhiteSpace(t.DangerWarning), t.Id);
        }
    }

    [Fact]
    public void Every_tweak_cites_a_source() => Assert.All(Catalog, t => Assert.False(string.IsNullOrWhiteSpace(t.Meta.Source), t.Id));

    [Fact]
    public void Dual_ccd_x3d_detection()
    {
        static Hardware.SystemSnapshot Cpu(string name, int cores) => new() { Cpu = new(name, "AMD", cores, cores * 2, 4000) };
        Assert.True(TweakCatalog.IsDualCcdX3D(Cpu("AMD Ryzen 9 7950X3D 16-Core Processor", 16)));
        Assert.False(TweakCatalog.IsDualCcdX3D(Cpu("AMD Ryzen 7 5800X3D 8-Core Processor", 8)));
        Assert.False(TweakCatalog.IsDualCcdX3D(Cpu("AMD Ryzen 9 7950X 16-Core Processor", 16)));
    }
}
