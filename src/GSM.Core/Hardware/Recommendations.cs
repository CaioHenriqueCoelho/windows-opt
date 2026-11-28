namespace GSM.Core.Hardware;

public enum Severity { Info, Warning, Critical }

public sealed record Recommendation(Severity Severity, string Title, string Detail, string? ActionLabel = null, string? ActionUri = null);

/// <summary>
/// Turns a snapshot into recommendations. Only things that are measurable and have a known effect;
/// when detection can't be certain (e.g. XMP), the text says so instead of claiming.
/// </summary>
public static class Recommendations
{
    public static List<Recommendation> Evaluate(SystemSnapshot s, DateTime now)
    {
        var list = new List<Recommendation>();

        foreach (var d in s.Displays.Where(d => d.MaxHz > d.CurrentHz + 1)) // 59 vs 60 Hz is the same mode
            list.Add(new(Severity.Warning, $"Monitor {d.Device} a {d.CurrentHz} Hz, mas suporta {d.MaxHz} Hz",
                $"{d.Monitor} ({d.Width}×{d.Height}) não está na frequência máxima. Ajuste em Configurações > Vídeo > Configurações avançadas de vídeo.",
                "Abrir configurações de vídeo", "ms-settings:display-advanced"));

        if (s.Memory.Count > 0)
        {
            var slow = s.Memory.FirstOrDefault(m => m.RatedMts > 0 && m.ConfiguredMts > 0 && m.ConfiguredMts < m.RatedMts * 0.95);
            var cfg = s.Memory.Min(m => m.ConfiguredMts);
            if (slow is not null)
                list.Add(new(Severity.Warning, $"Memória abaixo da velocidade nominal ({slow.ConfiguredMts} de {slow.RatedMts} MT/s)",
                    "A RAM está rodando mais devagar que o valor informado pelos módulos. Verifique o perfil XMP/EXPO na BIOS."));
            else if (s.Memory.All(m => m.SmbiosType == 26) && cfg is > 0 and <= 2666 || s.Memory.All(m => m.SmbiosType == 34) && cfg is > 0 and <= 4800)
                list.Add(new(Severity.Info, $"Memória na velocidade padrão JEDEC ({cfg} MT/s)",
                    "Se o seu kit é vendido com velocidade maior (XMP/EXPO), ative o perfil na BIOS. O Windows não informa a velocidade do perfil, então confira na caixa ou etiqueta do kit."));

            if (s.Memory.Count == 1)
                list.Add(new(Severity.Warning, "Apenas um módulo de memória (single channel)",
                    "Dois módulos iguais em dual channel dobram a largura de banda da RAM, o que aumenta FPS principalmente em jogos limitados pela CPU e em GPUs integradas."));
        }

        foreach (var g in s.Gpus)
        {
            if (g.Name.Contains("Microsoft Basic Display", StringComparison.OrdinalIgnoreCase))
                list.Add(new(Severity.Critical, "Driver de vídeo não instalado",
                    "O Windows está usando o driver genérico. Instale o driver do fabricante da GPU (veja Instalações)."));
            else if (IsDedicatedVendor(g.Vendor) && g.DriverDate is { } date && (now - date).TotalDays > 180)
                list.Add(new(Severity.Info, $"Driver de vídeo de {date:dd/MM/yyyy}",
                    $"{g.Name}: driver com mais de 6 meses. Drivers novos costumam trazer otimizações para jogos recentes."));
        }

        foreach (var d in s.Disks)
        {
            if (d.Health is "Crítico" or "Atenção")
                list.Add(new(d.Health == "Crítico" ? Severity.Critical : Severity.Warning, $"Disco {d.Name}: saúde \"{d.Health}\"",
                    "O Windows reporta problema neste disco. Faça backup dos dados importantes e verifique os detalhes SMART (CrystalDiskInfo)."));
            if (d.WearPercent >= 80)
                list.Add(new(Severity.Warning, $"SSD {d.Name} com {d.WearPercent}% de desgaste", "Planeje a substituição e mantenha backup."));
        }

        if (s.SystemDriveTotalBytes > 0 && s.SystemDriveFreeBytes < s.SystemDriveTotalBytes * 0.10)
            list.Add(new(Severity.Warning, $"Pouco espaço livre no disco do sistema ({s.SystemDriveFreeBytes / 1_073_741_824.0:0.#} GB)",
                "Menos de 10% livre prejudica atualizações, arquivo de paginação e o desempenho do SSD.", "Abrir Armazenamento", "ms-settings:storagesense"));

        if (s.Windows is { IsWindows11: false })
            list.Add(new(Severity.Info, "Windows 10 sem suporte desde 14/10/2025",
                "Sem atualizações de segurança. Alguns recursos de jogos (otimizações para jogos em janela, Auto HDR) só existem no Windows 11."));

        return [.. list.OrderByDescending(r => r.Severity)];
    }

    private static bool IsDedicatedVendor(string vendor) =>
        vendor.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) ||
        vendor.Contains("Advanced Micro Devices", StringComparison.OrdinalIgnoreCase) ||
        vendor.Contains("AMD", StringComparison.OrdinalIgnoreCase);
}
