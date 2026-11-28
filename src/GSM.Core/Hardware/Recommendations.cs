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

        // Blur Busters "G-SYNC 101" measurements: VRR + V-Sync on in the driver + FPS cap at least 3 below refresh.
        var highRefresh = s.Displays.Where(d => d.MaxHz >= 100).ToList();
        if (highRefresh.Count > 0 && s.Gpus.Any(g => IsDedicatedVendor(g.Vendor)))
        {
            var caps = string.Join("; ", highRefresh.Select(d => $"{d.Device} ({d.MaxHz} Hz): limite em {VrrFpsCap(d.MaxHz)} FPS"));
            list.Add(new(Severity.Info, "Ajuste recomendado para monitor G-SYNC/FreeSync",
                $"Se o monitor tem G-SYNC/FreeSync: ative-o no painel da placa de vídeo, deixe a Sincronização Vertical LIGADA no painel do driver " +
                $"(desligada nos jogos) e limite o FPS pelo menos 3 abaixo da frequência — {caps}. Use o limitador do jogo ou NVIDIA Reflex quando houver. " +
                "Testes de latência da Blur Busters mostram que assim não há tearing nem o atraso do V-Sync tradicional.",
                "Ver o guia da Blur Busters", BlurBustersGuide));
        }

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
            else if (g.ResizableBar == false)
                list.Add(new(Severity.Info, $"Resizable BAR desativado ({g.Name})",
                    "Ative \"Above 4G Decoding\" e \"Re-Size BAR Support\" na BIOS (CSM desligado). Em testes da TechPowerUp o ganho médio foi de 2–4%, " +
                    "chegando a ~20% em alguns jogos; o driver NVIDIA só usa nos jogos em que foi validado."));
            if (IsDedicatedVendor(g.Vendor) && g.DriverDate is { } date && (now - date).TotalDays > 180)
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

    public const string BlurBustersGuide = "https://blurbusters.com/gsync/gsync101-input-lag-tests-and-settings/14/";

    /// <summary>Blur Busters: cap at least 3 FPS below the maximum refresh rate to stay inside the VRR range.</summary>
    public static int VrrFpsCap(int refreshHz) => refreshHz - 3;

    private static bool IsDedicatedVendor(string vendor) =>
        vendor.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) ||
        vendor.Contains("Advanced Micro Devices", StringComparison.OrdinalIgnoreCase) ||
        vendor.Contains("AMD", StringComparison.OrdinalIgnoreCase);
}
