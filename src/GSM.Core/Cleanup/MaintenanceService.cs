using System.Text;
using GSM.Core.Execution;

namespace GSM.Core.Cleanup;

public sealed record MaintenanceTask(string Id, string Name, string Description, string Exe, string[] Args, Encoding Output, string? Confirm = null);

/// <summary>Windows' own repair tools (admin). Fixed commands only; output streamed line by line.</summary>
public sealed class MaintenanceService
{
    private static readonly string Sfc = Path.Combine(Environment.SystemDirectory, "sfc.exe");
    private static readonly string Dism = Path.Combine(Environment.SystemDirectory, "Dism.exe");
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(90);
    private readonly ProcessRunner _runner;

    public MaintenanceService(ProcessRunner runner)
    {
        _runner = runner;
        runner.Allow(Sfc);
        runner.Allow(Dism);
    }

    public static IReadOnlyList<MaintenanceTask> Tasks { get; } =
    [
        new("sfc", "Verificar arquivos do sistema (SFC)", "sfc /scannow — verifica e repara arquivos protegidos do Windows. Leva de 5 a 20 minutos.",
            Sfc, ["/scannow"], Encoding.Unicode), // sfc writes UTF-16 when redirected
        new("dism-scan", "Verificar imagem do Windows (DISM)", "DISM /ScanHealth — procura corrupção no repositório de componentes, sem alterar nada.",
            Dism, ["/Online", "/Cleanup-Image", "/ScanHealth"], ProcessRunner.OemEncoding),
        new("dism-restore", "Reparar imagem do Windows (DISM)", "DISM /RestoreHealth — repara o repositório usando o Windows Update. Rode antes do SFC se ele não conseguir reparar.",
            Dism, ["/Online", "/Cleanup-Image", "/RestoreHealth"], ProcessRunner.OemEncoding),
        new("dism-analyze", "Analisar arquivos de atualização antigos", "DISM /AnalyzeComponentStore — mostra quanto espaço versões antigas de componentes ocupam e se a limpeza é recomendada.",
            Dism, ["/Online", "/Cleanup-Image", "/AnalyzeComponentStore"], ProcessRunner.OemEncoding),
        new("dism-cleanup", "Limpar arquivos de atualização antigos", "DISM /StartComponentCleanup — remove versões substituídas de componentes. As atualizações instaladas continuam podendo ser desinstaladas.",
            Dism, ["/Online", "/Cleanup-Image", "/StartComponentCleanup"], ProcessRunner.OemEncoding,
            "Remover versões antigas de componentes do Windows Update? Pode levar vários minutos."),
    ];

    public Task<ProcessResult> RunAsync(MaintenanceTask t, Action<string> onLine, CancellationToken ct) =>
        Elevation.IsElevated
            ? _runner.RunAsync(t.Exe, t.Args, Timeout, ct, onLine, t.Output)
            : throw new UnauthorizedAccessException("Requer o modo administrador.");
}
