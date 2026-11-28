using GSM.Core.Execution;

namespace GSM.Core.Tweaks;

/// <summary>
/// bcd:element — one boolean element of the current boot entry ({current}), via bcdedit (admin only).
/// Before any write the whole BCD store is exported to the app data folder.
/// </summary>
public sealed class BcdSetting(string element, ProcessRunner runner) : ISetting
{
    public static readonly string BcdEdit = Path.Combine(Environment.SystemDirectory, "bcdedit.exe");
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    public string Target => $"bcd:{element}";

    public string? Read()
    {
        var r = Run("/enum", "{current}");
        return ParseElement(r.StdOut, element);
    }

    public void Write(string? value)
    {
        Directory.CreateDirectory(AppPaths.DataDir);
        var backup = Path.Combine(AppPaths.DataDir, $"bcd-backup-{DateTime.Now:yyyyMMdd-HHmmss}");
        Run("/export", backup);
        if (value is null) Run("/deletevalue", "{current}", element);
        else Run("/set", "{current}", element, IsYes(value) ? "yes" : "no");
    }

    /// <summary>Element names are not localized in bcdedit output; boolean values are ("Yes"/"Sim").</summary>
    public static string? ParseElement(string enumOutput, string element) =>
        enumOutput.Split('\n')
            .Select(l => l.TrimEnd('\r'))
            .Where(l => l.StartsWith(element + " ", StringComparison.OrdinalIgnoreCase))
            .Select(l => l[element.Length..].Trim())
            .FirstOrDefault();

    // shortcut: covers EN/PT/ES/FR/DE/IT "yes"; other display languages restore as "no" — upgrade by reading BCD via WMI (BcdStore) if needed.
    public static bool IsYes(string v) => v.Trim().ToLowerInvariant() is "yes" or "sim" or "sí" or "si" or "oui" or "ja" or "true" or "1";

    private ProcessResult Run(params string[] args)
    {
        var r = runner.RunAsync(BcdEdit, args, Timeout, outputEncoding: ProcessRunner.OemEncoding).GetAwaiter().GetResult();
        if (r.ExitCode != 0) throw new InvalidOperationException($"bcdedit {string.Join(' ', args)} falhou: {(r.StdOut + r.StdErr).Trim()}");
        return r;
    }
}
