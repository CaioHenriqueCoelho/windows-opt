using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using GSM.Core.Execution;
using GSM.Core.Tweaks;
using Microsoft.Extensions.Logging;

namespace GSM.Core.Security;

/// <summary><paramref name="QuickScanAgeDays"/>/<paramref name="FullScanAgeDays"/>: null = never scanned.</summary>
public sealed record DefenderStatus(bool RealTimeProtectionEnabled, bool IsTamperProtected, bool ServiceEnabled, int? QuickScanAgeDays, int? FullScanAgeDays)
{
    /// <summary>Sentinel the age fields carry when that scan type has never run.</summary>
    public const int NeverScanned = -1;
}

/// <summary>
/// Read-only Windows Defender status and CPU sampling, via the "Defender" PowerShell module (Get-MpComputerStatus).
/// This never touches protection state — nothing here can be used to turn Defender off.
/// </summary>
public sealed class DefenderService(ProcessRunner runner, ILogger<DefenderService> log)
{
    public DefenderStatus? GetStatus()
    {
        const string script = "$ProgressPreference='SilentlyContinue';" +
            "Get-MpComputerStatus | Select-Object RealTimeProtectionEnabled,IsTamperProtected,AMServiceEnabled,QuickScanAge,FullScanAge | ConvertTo-Json -Compress";
        string stdout;
        try { stdout = RunPowerShell.Run(runner, script); }
        catch (InvalidOperationException ex)
        {
            log.LogWarning(ex, "Get-MpComputerStatus failed (another antivirus may be in use)");
            return null;
        }
        return ParseStatus(stdout);
    }

    /// <summary>Parses Get-MpComputerStatus's JSON (selected fields). Null for empty input.</summary>
    public static DefenderStatus? ParseStatus(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        using var doc = JsonDocument.Parse(json);
        var e = doc.RootElement;
        return new(Bool(e, "RealTimeProtectionEnabled"), Bool(e, "IsTamperProtected"), Bool(e, "AMServiceEnabled"), Age(e, "QuickScanAge"), Age(e, "FullScanAge"));

        static bool Bool(JsonElement e, string p) => e.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.True;
        // Windows reports "never scanned" as uint.MaxValue; anything else out of a sane range we just can't make sense of.
        static int? Age(JsonElement e, string p)
        {
            if (!e.TryGetProperty(p, out var v) || !v.TryGetInt64(out var days)) return null;
            return days is >= 0 and <= 10_000 ? (int)days : DefenderStatus.NeverScanned;
        }
    }

    /// <summary>CPU used by the Defender engine process (MsMpEng) over the sampling window, as a percent of all cores.</summary>
    public static async Task<double?> GetCpuPercentAsync(TimeSpan window, CancellationToken ct)
    {
        using var p = Process.GetProcessesByName("MsMpEng").FirstOrDefault();
        if (p is null) return null;
        var before = p.TotalProcessorTime;
        await Task.Delay(window, ct);
        p.Refresh();
        return 100.0 * (p.TotalProcessorTime - before).TotalMilliseconds / (window.TotalMilliseconds * Environment.ProcessorCount);
    }
}

/// <summary>
/// defender:scan-cpu-limit — Set-MpPreference -ScanAvgCPULoadFactor (5–100, default 50). A performance limit on
/// scheduled scans only; it does not touch real-time protection and is unaffected by Tamper Protection.
/// </summary>
public sealed class DefenderScanCpuLimitSetting(ProcessRunner runner) : ISetting
{
    public const string DefaultValue = "50";
    public string Target => "defender:scan-cpu-limit";

    public string? Read() => RunPowerShell.Run(runner, "(Get-MpPreference).ScanAvgCPULoadFactor").Trim();

    public void Write(string? value)
    {
        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var pct) || pct is < 5 or > 100)
            throw new ArgumentException($"Percentual inválido para o limite de CPU do Defender: {value}");
        RunPowerShell.Run(runner, $"Set-MpPreference -ScanAvgCPULoadFactor {pct}");
    }
}

/// <summary>Shared "run one PowerShell script, return stdout" helper for the Security settings in this file and WindowsUpdatePauseSetting.</summary>
internal static class RunPowerShell
{
    public static string Run(ProcessRunner runner, string script)
    {
        runner.Allow(Apps.AppxService.PowerShell);
        var r = runner.RunAsync(Apps.AppxService.PowerShell, ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", script],
            TimeSpan.FromSeconds(30)).GetAwaiter().GetResult();
        if (r.ExitCode != 0) throw new InvalidOperationException($"PowerShell falhou: {(r.StdErr + r.StdOut).Trim()}");
        return r.StdOut;
    }
}
