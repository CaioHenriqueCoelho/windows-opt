using GSM.Core.Execution;
using GSM.Core.Installation;
using Microsoft.Extensions.Logging.Abstractions;

namespace GSM.Core.Tests;

public class AppCatalogTests
{
    [Fact]
    public void Embedded_catalog_loads_and_covers_every_category()
    {
        var apps = AppCatalog.Load();
        Assert.Equal(apps.Count, apps.Select(a => a.Key).Distinct().Count());
        Assert.Equal(["Comunicação", "Navegadores", "Gaming", "Drivers e periféricos", "Ferramentas", "Componentes"],
            apps.Select(a => a.Category).Distinct());
    }

    [Theory]
    [InlineData("Valve.Steam; rm -rf", null)]          // injection-looking id
    [InlineData("Valve Steam", null)]                   // space
    [InlineData(null, "http://www.amd.com/x")]          // not https
    [InlineData(null, "https://evil.example.com/x")]    // not a vendor host
    [InlineData(null, null)]                            // neither
    [InlineData("Valve.Steam", "https://www.amd.com/x")] // both
    public void Validate_rejects_bad_entries(string? wingetId, string? url) =>
        Assert.Throws<InvalidDataException>(() => AppCatalog.Validate([new CatalogApp("k", "n", "c", wingetId, url)]));

    [Fact]
    public void Validate_rejects_invalid_arp_pattern() =>
        Assert.Throws<InvalidDataException>(() => AppCatalog.Validate([new CatalogApp("k", "n", "c", "A.A", ArpPattern: "(")]));

    [Theory]
    [InlineData("discord", "Discord", true)]
    [InlineData("discord", "Discord PTB", false)]
    [InlineData("chrome", "Google Chrome", true)]
    [InlineData("vcredist-x64", "Microsoft Visual C++ 2015-2022 Redistributable (x64) - 14.40.33810", true)]
    [InlineData("vcredist-x64", "Microsoft Visual C++ v14 Redistributable (x64) - 14.52.37029", true)]
    [InlineData("vcredist-x64", "Microsoft Visual C++ 2015-2022 Redistributable (x86) - 14.40.33810", false)]
    [InlineData("dotnet-desktop-8", "Microsoft Windows Desktop Runtime - 8.0.11 (x64)", true)]
    [InlineData("dotnet-desktop-8", "Microsoft Windows Desktop Runtime - 10.0.1 (x64)", false)]
    [InlineData("nvidia-app", "NVIDIA App 11.0.9.251", true)]
    [InlineData("nvidia-app", "NVIDIA Container", false)]
    [InlineData("directx","DirectX End-User Runtime", false)] // no ARP entry exists for it, so no pattern
    public void Arp_patterns_match_real_display_names(string key, string displayName, bool expected) =>
        Assert.Equal(expected, AppCatalog.Load().Single(a => a.Key == key).MatchesInstalledName([displayName]));

    [Fact]
    public void Vendor_apps_apply_only_to_matching_hardware()
    {
        var apps = AppCatalog.Load();
        var thisPc = new Hardware.SystemSnapshot
        {
            Cpu = new("AMD Ryzen 7 5800X3D", "AuthenticAMD", 8, 16, 3400),
            Gpus = [new("NVIDIA GeForce RTX 5060", "NVIDIA", "32", null, null)],
            Network = [new("Ethernet", "Realtek Gaming GbE", "Ethernet", 1_000_000_000, true)],
        };
        bool Applies(string key) => apps.Single(a => a.Key == key).AppliesTo(thisPc);
        Assert.True(Applies("nvidia-app"));
        Assert.True(Applies("amd-chipset"));
        Assert.False(Applies("amd-software"));
        Assert.False(Applies("intel-dsa"));
        Assert.True(Applies("steam"));
        Assert.Throws<InvalidDataException>(() => AppCatalog.Validate([new CatalogApp("k", "n", "c", "A.A", Vendor: "via")]));
    }

    [Fact]
    public void Validate_rejects_duplicate_keys() =>
        Assert.Throws<InvalidDataException>(() => AppCatalog.Validate(
            [new CatalogApp("k", "a", "c", "A.A"), new CatalogApp("k", "b", "c", "B.B")]));
}

public class WingetServiceTests
{
    [Fact]
    public void ParseExport_reads_ids_from_all_sources()
    {
        const string json = """
            { "Sources": [ { "Packages": [ { "PackageIdentifier": "Valve.Steam" }, { "PackageIdentifier": "Discord.Discord" } ],
                             "SourceDetails": { "Name": "winget" } } ] }
            """;
        var ids = WingetService.ParseExport(json);
        Assert.True(ids.SetEquals(["Valve.Steam", "Discord.Discord"]));
        Assert.Contains("valve.steam", ids); // case-insensitive
    }

    [Theory]
    [InlineData(0, false, InstallOutcome.Succeeded)]
    [InlineData(unchecked((int)0x8A150061), false, InstallOutcome.AlreadyInstalled)]
    [InlineData(unchecked((int)0x8A15002B), false, InstallOutcome.NoUpdate)]
    [InlineData(unchecked((int)0x8A150109), false, InstallOutcome.RebootRequired)]
    [InlineData(unchecked((int)0x8A150014), false, InstallOutcome.NotFound)]
    [InlineData(1603, false, InstallOutcome.Failed)]
    [InlineData(-1, true, InstallOutcome.TimedOut)]
    public void Interpret_maps_exit_codes(int code, bool timedOut, InstallOutcome expected) =>
        Assert.Equal(expected, WingetService.Interpret(new ProcessResult(code, "", "", timedOut)).Outcome);
}

public class ProcessRunnerTests
{
    private static readonly string Cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
    private static readonly string Ping = Path.Combine(Environment.SystemDirectory, "PING.EXE");

    private static ProcessRunner NewRunner()
    {
        var r = new ProcessRunner(NullLogger<ProcessRunner>.Instance);
        r.Allow(Cmd);
        r.Allow(Ping);
        return r;
    }

    [Fact]
    public async Task Refuses_executables_not_allowed()
    {
        var r = new ProcessRunner(NullLogger<ProcessRunner>.Instance);
        await Assert.ThrowsAsync<InvalidOperationException>(() => r.RunAsync(Cmd, ["/c", "echo hi"], TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task Captures_output_and_exit_code()
    {
        var res = await NewRunner().RunAsync(Cmd, ["/c", "echo hello & echo oops 1>&2 & exit 3"], TimeSpan.FromSeconds(10));
        Assert.Equal(3, res.ExitCode);
        Assert.Contains("hello", res.StdOut);
        Assert.Contains("oops", res.StdErr);
        Assert.False(res.TimedOut);
    }

    [Fact]
    public async Task Decodes_oem_console_output()
    {
        // cmd's built-in echo writes in the console (OEM) code page, like bcdedit/sfc.
        var res = await NewRunner().RunAsync(Cmd, ["/c", "echo Parâmetro"], TimeSpan.FromSeconds(10), outputEncoding: ProcessRunner.OemEncoding);
        Assert.Contains("Parâmetro", res.StdOut);
    }

    [Fact]
    public async Task Kills_process_on_timeout()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var res = await NewRunner().RunAsync(Ping, ["-n", "30", "127.0.0.1"], TimeSpan.FromSeconds(1));
        Assert.True(res.TimedOut);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10));
    }
}
