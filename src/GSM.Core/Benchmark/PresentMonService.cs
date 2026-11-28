using System.Security.Cryptography;
using GSM.Core.Execution;
using Microsoft.Extensions.Logging;

namespace GSM.Core.Benchmark;

/// <summary>
/// PresentMon (Intel GameTechDev, MIT) console app. Downloaded only from the official GitHub release and
/// accepted only if its SHA-256 matches the pinned value. Capturing needs administrator (ETW).
/// </summary>
public sealed class PresentMonService(ProcessRunner runner, ILogger<PresentMonService> log)
{
    public const string Version = "2.6.0";
    public const string DownloadUrl = "https://github.com/GameTechDev/PresentMon/releases/download/v2.6.0/PresentMon-2.6.0-x64.exe";
    public const string Sha256 = "b2a706bc6ad475749e3b7e3409263aa1e6906d45bdcf993f6dbc0f660188f1af";
    public const long SizeBytes = 980_320;

    public static string ExePath { get; } = Path.Combine(AppPaths.DataDir, "tools", $"PresentMon-{Version}-x64.exe");

    /// <summary>Present and still matching the pinned hash (re-checked so a swapped file is never run).</summary>
    public bool IsInstalled => File.Exists(ExePath) && HashOf(ExePath) == Sha256;

    public async Task DownloadAsync(CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ExePath)!);
        var tmp = ExePath + ".download";
        using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) })
        {
            http.DefaultRequestHeaders.UserAgent.ParseAdd("GamingSetupManager");
            await using var src = await http.GetStreamAsync(DownloadUrl, ct);
            await using var dst = File.Create(tmp);
            await src.CopyToAsync(dst, ct);
        }
        var hash = HashOf(tmp);
        if (hash != Sha256)
        {
            File.Delete(tmp);
            throw new InvalidDataException($"O arquivo baixado não confere com o SHA-256 oficial (recebido {hash}). Nada foi instalado.");
        }
        File.Move(tmp, ExePath, overwrite: true);
        log.LogInformation("PresentMon {Version} downloaded and verified", Version);
    }

    /// <summary>Records frames of one process for a fixed time and returns the CSV path.</summary>
    public async Task<string> CaptureAsync(string processName, int seconds, CancellationToken ct)
    {
        if (!Elevation.IsElevated) throw new UnauthorizedAccessException("A captura com PresentMon requer o modo administrador.");
        if (!IsInstalled) throw new InvalidOperationException("PresentMon não instalado ou arquivo alterado.");
        if (processName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || !processName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Informe o nome do executável do jogo, por exemplo: game.exe");

        runner.Allow(ExePath);
        var csv = Path.Combine(Path.GetTempPath(), $"gsm-presentmon-{Guid.NewGuid():N}.csv");
        var r = await runner.RunAsync(ExePath,
            ["--process_name", processName, "--output_file", csv, "--timed", seconds.ToString(), "--terminate_after_timed",
             "--no_console_stats", "--stop_existing_session", "--session_name", "GamingSetupManager"],
            TimeSpan.FromSeconds(seconds + 60), ct);
        if (!File.Exists(csv))
            throw new InvalidOperationException($"PresentMon não gerou dados (código {r.ExitCode}). Confirme que o jogo está aberto e renderizando. {(r.StdErr + r.StdOut).Trim()}");
        return csv;
    }

    private static string HashOf(string file)
    {
        using var s = File.OpenRead(file);
        return Convert.ToHexStringLower(SHA256.HashData(s));
    }
}
