using GSM.Core.Tweaks;
using Microsoft.Win32;

namespace GSM.Core.Startup;

public sealed record StartupEntry(string Name, string Command, string Location, bool IsMachine, RegistrySetting Approved, bool IsEnabled);

/// <summary>
/// Programs started at logon (Run keys and Startup folders). Enabling/disabling uses the same
/// "StartupApproved" flags as Task Manager — the entry itself is never deleted — and goes through the
/// tweak journal, so every toggle is in the History and restorable.
/// </summary>
public static class StartupService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";
    public const string EnabledValue = "020000000000000000000000";

    public static List<StartupEntry> List()
    {
        var list = new List<StartupEntry>();
        ReadRun(list, RegistryHive.CurrentUser, RegistryView.Registry64, "Run", "Registro (usuário)");
        ReadRun(list, RegistryHive.LocalMachine, RegistryView.Registry64, "Run", "Registro (todos os usuários)");
        ReadRun(list, RegistryHive.LocalMachine, RegistryView.Registry32, "Run32", "Registro 32 bits (todos os usuários)");
        ReadFolder(list, Environment.GetFolderPath(Environment.SpecialFolder.Startup), RegistryHive.CurrentUser, "Pasta Inicializar (usuário)");
        ReadFolder(list, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), RegistryHive.LocalMachine, "Pasta Inicializar (todos os usuários)");
        return [.. list.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    private static void ReadRun(List<StartupEntry> list, RegistryHive hive, RegistryView view, string approvedSub, string location)
    {
        using var root = RegistryKey.OpenBaseKey(hive, view);
        using var run = root.OpenSubKey(RunKey);
        if (run is null) return;
        foreach (var name in run.GetValueNames().Where(n => n.Length > 0))
            list.Add(Entry(name, run.GetValue(name)?.ToString() ?? "", location, hive, approvedSub));
    }

    private static void ReadFolder(List<StartupEntry> list, string folder, RegistryHive hive, string location)
    {
        if (!Directory.Exists(folder)) return;
        foreach (var f in Directory.EnumerateFiles(folder).Where(f => !Path.GetFileName(f).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)))
            list.Add(Entry(Path.GetFileName(f), f, location, hive, "StartupFolder"));
    }

    private static StartupEntry Entry(string name, string command, string location, RegistryHive hive, string approvedSub)
    {
        var approved = new RegistrySetting(hive, ApprovedKey + approvedSub, name, RegKind.Binary);
        return new(name, command, location, hive == RegistryHive.LocalMachine, approved, IsEnabledFlag(approved.Read()));
    }

    /// <summary>Absent = enabled. Otherwise the first byte's low bit marks "disabled" (02/06 on, 03/07 off).</summary>
    public static bool IsEnabledFlag(string? hex) => hex is null || hex.Length < 2 || (Convert.ToByte(hex[..2], 16) & 1) == 0;

    /// <summary>Disabled flag + FILETIME of when it was disabled, as Task Manager writes it.</summary>
    public static string DisabledValue(DateTime when) => "03000000" + Convert.ToHexString(BitConverter.GetBytes(when.ToFileTimeUtc()));

    public static Tweak ToggleTweak(StartupEntry e, bool enable) => new()
    {
        Id = $"startup:{e.Location}:{e.Name}",
        Meta = new($"{(enable ? "Ativar" : "Desativar")} na inicialização: {e.Name}",
            e.Command, "Controlar o que abre junto com o Windows.", "Menos programas em segundo plano após o login.",
            "O programa deixa de abrir sozinho; abra-o manualmente se precisar.", "Windows 10 e 11.", false,
            "Mesmo mecanismo do Gerenciador de Tarefas > Inicializar (StartupApproved).",
            Evidence.Comprovado, TweakCategory.Sistema),
        RequiresAdmin = e.IsMachine,
        Values = () => [(e.Approved, enable ? EnabledValue : DisabledValue(DateTime.Now))],
    };
}
