using System.Text.Json;
using System.Text.Json.Serialization;
using GSM.Core.Installation;
using GSM.Core.Tweaks;
using Microsoft.Extensions.Logging;

namespace GSM.Core.Profiles;

/// <summary>
/// A setup to reproduce after formatting: catalog app keys, tweak ids and an optional DNS preset.
/// The schema has no field for anything sensitive, and imports are re-serialized from this schema only,
/// so unknown properties (passwords, tokens, anything) never survive an import.
/// </summary>
public sealed class SetupProfile
{
    public int SchemaVersion { get; set; } = 1;
    public string Name { get; set; } = "";
    public List<string> Apps { get; set; } = [];
    public List<string> Tweaks { get; set; } = [];
    /// <summary>Tweaks offered but unchecked by default (Extreme's advanced items).</summary>
    public List<string> OptInTweaks { get; set; } = [];
    /// <summary>Windows apps to remove (package names from the curated catalog), e.g. after a format.</summary>
    public List<string> RemoveApps { get; set; } = [];
    /// <summary>"cloudflare", "google" or null (don't touch DNS).</summary>
    public string? Dns { get; set; }
    public string? Description { get; set; }

    [JsonIgnore] public bool IsBuiltIn { get; init; }
}

public static class BuiltInProfiles
{
    private static readonly string[] Balanced = ["gaming.game-mode", "system.trim-enabled", "system.pagefile-auto"];
    private static readonly string[] Gaming =
    [
        .. Balanced, "gaming.background-recording-off", "gaming.windowed-optimizations", "gaming.hags", "gaming.vrr",
        "power.high-performance-plan", "system.usb-selective-suspend-off", "system.pcie-aspm-off",
    ];

    public static IReadOnlyList<SetupProfile> All { get; } =
    [
        new() { Name = "Balanced", IsBuiltIn = true, Tweaks = [.. Balanced],
            Description = "Equilíbrio entre desempenho, segurança e estabilidade. Só ajustes comprovados que não reduzem a segurança." },
        new() { Name = "Gaming", IsBuiltIn = true, Tweaks = [.. Gaming],
            Description = "Balanced + menos atividade em segundo plano e recursos gráficos do Windows para jogos. Itens incompatíveis com seu hardware são descartados automaticamente." },
        new() { Name = "Extreme", IsBuiltIn = true, Tweaks = [.. Gaming],
            OptInTweaks = ["power.processor-min-100", "advanced.hvci-off", "advanced.remove-useplatformclock", "advanced.remove-disabledynamictick"],
            Description = "Gaming + ajustes avançados e experimentais. Os avançados vêm DESMARCADOS: escolha um a um." },
    ];
}

public static class ProfileValidator
{
    public const int MaxFileBytes = 1 << 20;
    private static readonly string[] DnsPresets = ["cloudflare", "google"];

    /// <summary>Returns a clean copy containing only known apps/tweaks; throws on anything malformed.</summary>
    public static SetupProfile Validate(SetupProfile p, IReadOnlyList<CatalogApp> apps, IReadOnlyList<Tweak> tweaks)
    {
        if (p.SchemaVersion != 1) throw new InvalidDataException($"Versão de perfil não suportada: {p.SchemaVersion}.");
        var name = (p.Name ?? "").Trim();
        if (name.Length is 0 or > 80 || name.Any(char.IsControl)) throw new InvalidDataException("Nome do perfil inválido (1 a 80 caracteres).");

        var appKeys = apps.Select(a => a.Key).ToHashSet();
        var tweakIds = tweaks.Where(t => !t.IsInformational).Select(t => t.Id).ToHashSet();
        var badApp = p.Apps.FirstOrDefault(a => !appKeys.Contains(a));
        if (badApp is not null) throw new InvalidDataException($"Aplicativo desconhecido no perfil: {badApp}");
        var badTweak = p.Tweaks.Concat(p.OptInTweaks).FirstOrDefault(t => !tweakIds.Contains(t));
        if (badTweak is not null) throw new InvalidDataException($"Otimização desconhecida no perfil: {badTweak}");
        if (p.Dns is not null && !DnsPresets.Contains(p.Dns)) throw new InvalidDataException($"Preset de DNS desconhecido: {p.Dns}");
        var removable = Apps.BuiltInAppCatalog.Apps.Select(a => a.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var badRemove = (p.RemoveApps ??= []).FirstOrDefault(a => !removable.Contains(a));
        if (badRemove is not null) throw new InvalidDataException($"App do Windows desconhecido no perfil: {badRemove}");

        return new()
        {
            Name = name,
            Apps = [.. p.Apps.Distinct()],
            Tweaks = [.. p.Tweaks.Distinct()],
            OptInTweaks = [.. p.OptInTweaks.Distinct().Except(p.Tweaks)],
            RemoveApps = [.. p.RemoveApps.Distinct(StringComparer.OrdinalIgnoreCase)],
            Dns = p.Dns,
            Description = p.Description is { Length: > 0 } d ? d[..Math.Min(d.Length, 500)] : null,
        };
    }
}

/// <summary>Custom profiles as JSON files in %LOCALAPPDATA%\GamingSetupManager\profiles.</summary>
public sealed class ProfileStore(IReadOnlyList<CatalogApp> apps, IReadOnlyList<Tweak> tweaks, ILogger<ProfileStore> log, string? dir = null)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly string _dir = dir ?? Path.Combine(AppPaths.DataDir, "profiles");

    public List<SetupProfile> List()
    {
        if (!Directory.Exists(_dir)) return [];
        var list = new List<SetupProfile>();
        foreach (var f in Directory.EnumerateFiles(_dir, "*.json"))
        {
            try { list.Add(Load(f)); }
            catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException) { log.LogWarning(ex, "Skipping invalid profile {File}", f); }
        }
        return [.. list.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    public SetupProfile Load(string file)
    {
        if (new FileInfo(file).Length > ProfileValidator.MaxFileBytes) throw new InvalidDataException("Arquivo de perfil grande demais.");
        var p = JsonSerializer.Deserialize<SetupProfile>(File.ReadAllText(file), Json) ?? throw new InvalidDataException("Perfil vazio.");
        return ProfileValidator.Validate(p, apps, tweaks);
    }

    public SetupProfile Save(SetupProfile p)
    {
        var clean = ProfileValidator.Validate(p, apps, tweaks);
        Directory.CreateDirectory(_dir);
        File.WriteAllText(PathFor(clean.Name), JsonSerializer.Serialize(clean, Json));
        return clean;
    }

    public bool Exists(string name) => File.Exists(PathFor(name.Trim()));
    public void Delete(string name) => File.Delete(PathFor(name));
    public void Export(SetupProfile p, string file) => File.WriteAllText(file, JsonSerializer.Serialize(ProfileValidator.Validate(p, apps, tweaks), Json));
    public SetupProfile Import(string file) => Save(Load(file));

    public SetupProfile Duplicate(SetupProfile p)
    {
        var name = $"{p.Name} (cópia)";
        for (var i = 2; Exists(name); i++) name = $"{p.Name} (cópia {i})";
        return Save(new() { Name = name, Apps = [.. p.Apps], Tweaks = [.. p.Tweaks], OptInTweaks = [.. p.OptInTweaks], RemoveApps = [.. p.RemoveApps], Dns = p.Dns, Description = p.Description });
    }

    /// <summary>File name from the profile name, keeping it inside the folder whatever the name contains.</summary>
    private string PathFor(string name)
    {
        var safe = string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) || c == '.' ? '_' : c)).Trim();
        return Path.Combine(_dir, (safe.Length == 0 ? "perfil" : safe) + ".json");
    }
}
