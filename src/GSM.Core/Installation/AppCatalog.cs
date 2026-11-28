using System.Text.Json;
using System.Text.RegularExpressions;

namespace GSM.Core.Installation;

/// <summary>An app the installer may offer. Either a WinGet package or an official vendor page (manual install).</summary>
public sealed record CatalogApp(
    string Key, string Name, string Category,
    string? WingetId = null, string? ManualUrl = null, bool Interactive = false, string? Note = null,
    string? ArpPattern = null, string? Vendor = null)
{
    public static readonly string[] Vendors = ["nvidia-gpu", "amd-gpu", "amd-cpu", "intel"];

    /// <summary>Vendor-specific apps (drivers/tools) only apply when that hardware is present.</summary>
    public bool AppliesTo(Hardware.SystemSnapshot s)
    {
        bool Gpu(string v) => s.Gpus.Any(g => g.Vendor.Contains(v, StringComparison.OrdinalIgnoreCase) || g.Name.Contains(v, StringComparison.OrdinalIgnoreCase));
        return Vendor switch
        {
            null => true,
            "nvidia-gpu" => Gpu("NVIDIA"),
            "amd-gpu" => Gpu("AMD") || Gpu("Advanced Micro Devices") || Gpu("Radeon"),
            "amd-cpu" => s.Cpu?.Manufacturer.Contains("AMD", StringComparison.OrdinalIgnoreCase) == true,
            "intel" => s.Cpu?.Manufacturer.Contains("Intel", StringComparison.OrdinalIgnoreCase) == true || Gpu("Intel") ||
                       s.Network.Any(n => n.Description.Contains("Intel", StringComparison.OrdinalIgnoreCase)),
            _ => true,
        };
    }

    /// <summary>True if any "Programs and Features" display name matches; catches apps installed outside WinGet.</summary>
    public bool MatchesInstalledName(IEnumerable<string> displayNames) =>
        ArpPattern is not null && displayNames.Any(n => Regex.IsMatch(n, ArpPattern, RegexOptions.IgnoreCase));
}

/// <summary>The embedded allowlist of apps. Nothing outside it is ever installed.</summary>
public static partial class AppCatalog
{
    private static readonly string[] AllowedManualHosts = ["www.nvidia.com", "www.amd.com"];

    public static IReadOnlyList<CatalogApp> Load()
    {
        using var s = typeof(AppCatalog).Assembly.GetManifestResourceStream("GSM.Core.Installation.apps.json")
            ?? throw new InvalidOperationException("Embedded app catalog not found.");
        var apps = JsonSerializer.Deserialize<List<CatalogApp>>(s, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            ?? throw new InvalidDataException("App catalog is empty.");
        Validate(apps);
        return apps;
    }

    public static void Validate(IReadOnlyList<CatalogApp> apps)
    {
        var dup = apps.GroupBy(a => a.Key).FirstOrDefault(g => g.Count() > 1);
        if (dup is not null) throw new InvalidDataException($"Duplicate catalog key: {dup.Key}");
        foreach (var a in apps)
        {
            if ((a.WingetId is null) == (a.ManualUrl is null))
                throw new InvalidDataException($"{a.Key}: needs exactly one of wingetId or manualUrl.");
            if (a.WingetId is not null && !WingetIdPattern().IsMatch(a.WingetId))
                throw new InvalidDataException($"{a.Key}: invalid WinGet id '{a.WingetId}'.");
            if (a.ManualUrl is not null &&
                (!Uri.TryCreate(a.ManualUrl, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps || !AllowedManualHosts.Contains(u.Host)))
                throw new InvalidDataException($"{a.Key}: manual URL must be https on an official vendor host.");
            if (a.Vendor is not null && !CatalogApp.Vendors.Contains(a.Vendor))
                throw new InvalidDataException($"{a.Key}: unknown vendor '{a.Vendor}'.");
            if (a.ArpPattern is not null)
            {
                try { _ = new Regex(a.ArpPattern); }
                catch (ArgumentException) { throw new InvalidDataException($"{a.Key}: invalid arpPattern."); }
            }
        }
    }

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9.+_-]*$")]
    private static partial Regex WingetIdPattern();
}
