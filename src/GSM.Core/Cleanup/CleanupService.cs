using Microsoft.Extensions.Logging;

namespace GSM.Core.Cleanup;

/// <summary>A folder set the user may clean. Only files under <see cref="Roots"/> are ever touched.</summary>
public sealed record CleanupTarget(string Id, string Name, string Description, IReadOnlyList<string> Roots,
    bool RequiresAdmin = false, string? Warning = null, TimeSpan? MinAge = null);

public sealed record CleanupScan(CleanupTarget Target, IReadOnlyList<string> Files, long Bytes)
{
    public int Count => Files.Count;
}

public sealed record CleanupResult(int Deleted, int Skipped, long FreedBytes);

/// <summary>
/// Scan first, then delete exactly the scanned list — never anything else. Reparse points (junctions/symlinks)
/// are not followed, so a link inside a cache folder can't lead outside it. Locked files are skipped.
/// </summary>
public sealed class CleanupService(ILogger<CleanupService> log)
{
    private static string Local(string p) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), p);
    private static string LocalLow(string p) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow", p);
    private static string Win(string p) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), p);

    private const string ShaderWarning = "Os jogos recompilam os shaders na próxima vez que abrirem: o primeiro carregamento pode demorar mais e ter travadas temporárias.";

    public static IReadOnlyList<CleanupTarget> Targets { get; } =
    [
        new("user-temp", "Temporários do usuário", "Arquivos temporários de programas (%TEMP%) com mais de 24 horas.",
            [Path.GetTempPath()], MinAge: TimeSpan.FromDays(1)),
        new("windows-temp", "Temporários do Windows", "C:\\Windows\\Temp, arquivos com mais de 24 horas.",
            [Win("Temp")], RequiresAdmin: true, MinAge: TimeSpan.FromDays(1)),
        new("update-download", "Downloads do Windows Update", "Instaladores de atualizações já baixados. O Windows baixa de novo se precisar.",
            [Win(@"SoftwareDistribution\Download")], RequiresAdmin: true),
        new("error-reports", "Relatórios de erro do Windows", "Relatórios de falha arquivados e na fila de envio.",
            [Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Microsoft\Windows\WER\ReportArchive"),
             Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Microsoft\Windows\WER\ReportQueue")],
            RequiresAdmin: true),
        new("shader-directx", "Cache de shaders do DirectX", "Shaders compilados pelo Windows (D3DSCache).",
            [Local("D3DSCache")], Warning: ShaderWarning),
        new("shader-nvidia", "Cache de shaders da NVIDIA", "DXCache, GLCache e cache por versão de driver.",
            [Local(@"NVIDIA\DXCache"), Local(@"NVIDIA\GLCache"), LocalLow(@"NVIDIA\PerDriverVersion\DXCache")], Warning: ShaderWarning),
        new("shader-amd", "Cache de shaders da AMD", "DxCache, DxcCache, VkCache e GLCache.",
            [Local(@"AMD\DxCache"), Local(@"AMD\DxcCache"), Local(@"AMD\VkCache"), Local(@"AMD\GLCache")], Warning: ShaderWarning),
    ];

    private static readonly EnumerationOptions Walk = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint, // don't follow junctions/symlinks out of the folder
    };

    public CleanupScan Scan(CleanupTarget t, CancellationToken ct = default)
    {
        var cutoff = t.MinAge is { } age ? DateTime.Now - age : DateTime.MaxValue;
        var files = new List<string>();
        long bytes = 0;
        foreach (var root in t.Roots.Where(Directory.Exists))
        {
            foreach (var f in new DirectoryInfo(root).EnumerateFiles("*", Walk))
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    if (f.LastWriteTime > cutoff) continue;
                    files.Add(f.FullName);
                    bytes += f.Length;
                }
                catch (IOException) { /* vanished while scanning */ }
            }
        }
        return new(t, files, bytes);
    }

    public CleanupResult Clean(CleanupScan scan, CancellationToken ct = default)
    {
        var roots = scan.Target.Roots.Select(r => Path.TrimEndingDirectorySeparator(Path.GetFullPath(r)) + Path.DirectorySeparatorChar).ToList();
        int deleted = 0, skipped = 0;
        long freed = 0;
        foreach (var path in scan.Files)
        {
            ct.ThrowIfCancellationRequested();
            var full = Path.GetFullPath(path);
            if (!roots.Any(r => full.StartsWith(r, StringComparison.OrdinalIgnoreCase))) { skipped++; continue; } // defense in depth
            try
            {
                var fi = new FileInfo(full);
                if (!fi.Exists || fi.Attributes.HasFlag(FileAttributes.ReparsePoint)) { skipped++; continue; }
                var len = fi.Length;
                if (fi.IsReadOnly) fi.IsReadOnly = false;
                fi.Delete();
                deleted++;
                freed += len;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { skipped++; } // in use / protected
        }
        foreach (var root in scan.Target.Roots.Where(Directory.Exists)) RemoveEmptyDirs(root, isRoot: true);
        log.LogInformation("Cleanup {Target}: deleted {Deleted}, skipped {Skipped}, freed {Bytes} bytes", scan.Target.Id, deleted, skipped, freed);
        return new(deleted, skipped, freed);
    }

    /// <summary>Removes empty subfolders bottom-up; never the root itself, never through reparse points.</summary>
    private static void RemoveEmptyDirs(string dir, bool isRoot)
    {
        try
        {
            foreach (var sub in Directory.EnumerateDirectories(dir))
                if (!new DirectoryInfo(sub).Attributes.HasFlag(FileAttributes.ReparsePoint)) RemoveEmptyDirs(sub, isRoot: false);
            if (!isRoot && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* in use or protected: leave it */ }
    }
}
