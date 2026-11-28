using System.Text.Json;
using GSM.Core.Execution;
using Microsoft.Extensions.Logging;

namespace GSM.Core.Installation;

public enum InstallOutcome { Succeeded, AlreadyInstalled, NoUpdate, RebootRequired, NotFound, Failed, TimedOut }

public sealed record InstallResult(InstallOutcome Outcome, string Message);

/// <summary><paramref name="WingetTracked"/>: WinGet recognizes the installed copy, so "winget upgrade" can act on it.</summary>
public sealed record AppInstallState(bool Installed, bool WingetTracked);

/// <summary>WinGet CLI wrapper. Only the official "winget" source, only exact catalog IDs.</summary>
public sealed class WingetService
{
    // https://github.com/microsoft/winget-cli/blob/master/doc/windows/package-manager/winget/returnCodes.md
    private const int NoApplicationsFound = unchecked((int)0x8A150014);
    private const int UpdateNotApplicable = unchecked((int)0x8A15002B);
    private const int PackageAlreadyInstalled = unchecked((int)0x8A150061);
    private const int RebootRequiredToFinish = unchecked((int)0x8A150109);

    private static readonly TimeSpan InstallTimeout = TimeSpan.FromMinutes(45);
    private static readonly TimeSpan ListTimeout = TimeSpan.FromMinutes(3);

    private readonly ProcessRunner _runner;
    private readonly ILogger<WingetService> _log;

    public WingetService(ProcessRunner runner, ILogger<WingetService> log)
    {
        _runner = runner;
        _log = log;
        ExePath = Locate();
        if (ExePath is not null) _runner.Allow(ExePath);
        _log.LogInformation("WinGet: {Path}", ExePath ?? "not found");
    }

    public string? ExePath { get; }
    public bool IsAvailable => ExePath is not null;

    /// <summary>Store page of "App Installer", which ships WinGet.</summary>
    public const string AppInstallerStoreUri = "ms-windows-store://pdp/?productid=9NBLGGH4NNS1";

    private static string? Locate()
    {
        // App execution alias created by App Installer for the current user.
        var alias = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\winget.exe");
        if (File.Exists(alias)) return alias;
        return (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(d => Path.Combine(d.Trim(), "winget.exe"))
            .FirstOrDefault(p => Path.IsPathFullyQualified(p) && File.Exists(p));
    }

    /// <summary>IDs (winget source) of everything installed, via "winget export" — structured JSON, no table parsing.</summary>
    public async Task<HashSet<string>> GetInstalledIdsAsync(CancellationToken ct)
    {
        var file = Path.Combine(Path.GetTempPath(), $"gsm-winget-export-{Guid.NewGuid():N}.json");
        try
        {
            var r = await _runner.RunAsync(RequireExe(),
                ["export", "-o", file, "--source", "winget", "--accept-source-agreements", "--disable-interactivity"], ListTimeout, ct);
            // export returns non-zero when some installed apps are not in the source; the file is still valid.
            if (!File.Exists(file)) throw new InvalidOperationException($"winget export failed (exit {r.ExitCode}). {LastLine(r.StdErr + r.StdOut)}");
            return ParseExport(await File.ReadAllTextAsync(file, ct));
        }
        finally
        {
            File.Delete(file);
        }
    }

    /// <summary>
    /// Installed state of catalog apps: WinGet-tracked IDs plus "Programs and Features" names, so apps installed
    /// outside WinGet still count. If WinGet is missing or fails, falls back to the registry alone.
    /// </summary>
    public async Task<Dictionary<string, AppInstallState>> DetectAsync(IEnumerable<CatalogApp> apps, CancellationToken ct)
    {
        HashSet<string> ids = [];
        if (IsAvailable)
        {
            try { ids = await GetInstalledIdsAsync(ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogWarning(ex, "winget export failed; using registry only"); }
        }
        var arp = await Task.Run(InstalledPrograms.GetDisplayNames, ct);
        return apps.ToDictionary(a => a.Key, a =>
        {
            var tracked = a.WingetId is not null && ids.Contains(a.WingetId);
            return new AppInstallState(tracked || a.MatchesInstalledName(arp), tracked);
        });
    }

    public static HashSet<string> ParseExport(string json)
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var doc = JsonDocument.Parse(json);
        foreach (var src in doc.RootElement.GetProperty("Sources").EnumerateArray())
            foreach (var pkg in src.GetProperty("Packages").EnumerateArray())
                ids.Add(pkg.GetProperty("PackageIdentifier").GetString()!);
        return ids;
    }

    public Task<InstallResult> InstallAsync(CatalogApp app, Action<string>? onLine, CancellationToken ct) =>
        RunPackageCommandAsync("install", app, onLine, ct);

    public Task<InstallResult> UpgradeAsync(CatalogApp app, Action<string>? onLine, CancellationToken ct) =>
        RunPackageCommandAsync("upgrade", app, onLine, ct);

    private async Task<InstallResult> RunPackageCommandAsync(string verb, CatalogApp app, Action<string>? onLine, CancellationToken ct)
    {
        if (app.WingetId is null) throw new ArgumentException($"{app.Key} is not a WinGet package.");
        List<string> args = [verb, "--id", app.WingetId, "--exact", "--source", "winget",
            "--accept-source-agreements", "--accept-package-agreements", "--disable-interactivity"];
        if (!app.Interactive) args.Add("--silent"); // some installers have no reliable silent mode; let those show their UI

        var r = await _runner.RunAsync(RequireExe(), args, InstallTimeout, ct,
            line => { var l = CleanLine(line); if (l.Length > 0) onLine?.Invoke(l); });
        return Interpret(r);
    }

    public static InstallResult Interpret(ProcessResult r) => r switch
    {
        { TimedOut: true } => new(InstallOutcome.TimedOut, "Tempo limite excedido."),
        { ExitCode: 0 } => new(InstallOutcome.Succeeded, "Concluído."),
        { ExitCode: PackageAlreadyInstalled } => new(InstallOutcome.AlreadyInstalled, "Já instalado."),
        { ExitCode: UpdateNotApplicable } => new(InstallOutcome.NoUpdate, "Já está na versão mais recente."),
        { ExitCode: RebootRequiredToFinish } => new(InstallOutcome.RebootRequired, "Concluído — reinicie para finalizar."),
        { ExitCode: NoApplicationsFound } => new(InstallOutcome.NotFound, "Pacote não encontrado na origem winget."),
        _ => new(InstallOutcome.Failed, $"Falhou (código 0x{r.ExitCode:X8}). {LastLine(r.StdErr + r.StdOut)}".TrimEnd()),
    };

    private string RequireExe() => ExePath ?? throw new InvalidOperationException("WinGet não está instalado.");

    /// <summary>WinGet redraws progress with \r and spinner chars; keep only the last visible text.</summary>
    private static string CleanLine(string line)
    {
        var last = line.Split('\r', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "";
        return last.Trim().Trim('-', '\\', '|', '/').Trim();
    }

    private static string LastLine(string s) =>
        s.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(CleanLine).LastOrDefault(l => l.Length > 0) ?? "";
}
