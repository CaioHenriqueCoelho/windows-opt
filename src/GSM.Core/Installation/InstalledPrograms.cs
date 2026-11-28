using Microsoft.Win32;

namespace GSM.Core.Installation;

/// <summary>Reads "Programs and Features" (Uninstall registry keys) for the machine (64/32-bit) and the current user.</summary>
public static class InstalledPrograms
{
    private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    public static List<string> GetDisplayNames() => [.. GetPrograms().Select(p => p.Name)];

    public sealed record Program(string Name, long SizeKb, string? Publisher);

    /// <summary>Entries of "Programs and Features" with the size the installer reported (EstimatedSize, KB; often missing).</summary>
    public static List<Program> GetPrograms()
    {
        var names = new List<Program>();
        foreach (var (hive, view) in new[]
                 {
                     (RegistryHive.LocalMachine, RegistryView.Registry64), (RegistryHive.LocalMachine, RegistryView.Registry32),
                     (RegistryHive.CurrentUser, RegistryView.Registry64),
                 })
        {
            using var root = RegistryKey.OpenBaseKey(hive, view);
            using var key = root.OpenSubKey(UninstallKey);
            if (key is null) continue;
            foreach (var sub in key.GetSubKeyNames())
            {
                using var app = key.OpenSubKey(sub);
                if (app?.GetValue("DisplayName") is string n && n.Length > 0)
                    names.Add(new(n, app.GetValue("EstimatedSize") is int kb ? kb : 0, app.GetValue("Publisher") as string));
            }
        }
        return names;
    }
}
