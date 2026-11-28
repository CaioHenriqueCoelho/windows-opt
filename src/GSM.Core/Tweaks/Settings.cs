using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace GSM.Core.Tweaks;

/// <summary>
/// A single system value. <see cref="Target"/> fully identifies it (including e.g. which power plan),
/// so a saved change can be reverted later — even from an imported journal — via <see cref="SettingFactory"/>.
/// Values are strings; <c>null</c> = absent.
/// </summary>
public interface ISetting
{
    string Target { get; }
    string? Read();
    void Write(string? value);
}

public enum RegKind { DWord, String, MultiString, Binary }

/// <summary>
/// For values whose absence means a known Windows default (e.g. missing "Enabled" = off).
/// Reads report the default, so an already-default system is not changed or journaled.
/// </summary>
public sealed class DefaultWhenAbsent(ISetting inner, string defaultValue) : ISetting
{
    public string Target => inner.Target;
    public string? Read() => inner.Read() ?? defaultValue;
    public void Write(string? value) => inner.Write(value);
}

/// <summary>reg:HKCU\path|name|DWord</summary>
public sealed class RegistrySetting(RegistryHive hive, string path, string name, RegKind kind) : ISetting
{
    public string Target => $"reg:{(hive == RegistryHive.LocalMachine ? "HKLM" : "HKCU")}\\{path}|{name}|{kind}";

    private RegistryKey Root() => RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);

    public string? Read()
    {
        using var root = Root();
        using var key = root.OpenSubKey(path);
        return key?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) switch
        {
            null => null,
            string[] multi => string.Join('\n', multi),
            byte[] bin => Convert.ToHexString(bin),
            int i => unchecked((uint)i).ToString(), // DWORDs are unsigned
            var v => v.ToString(),
        };
    }

    public void Write(string? value)
    {
        using var root = Root();
        if (value is null)
        {
            using var existing = root.OpenSubKey(path, writable: true);
            existing?.DeleteValue(name, throwOnMissingValue: false);
            return;
        }
        using var key = root.CreateSubKey(path, writable: true);
        switch (kind)
        {
            case RegKind.DWord: key.SetValue(name, unchecked((int)uint.Parse(value)), RegistryValueKind.DWord); break;
            case RegKind.MultiString: key.SetValue(name, value.Split('\n'), RegistryValueKind.MultiString); break;
            case RegKind.Binary: key.SetValue(name, Convert.FromHexString(value), RegistryValueKind.Binary); break;
            default: key.SetValue(name, value, RegistryValueKind.String); break;
        }
    }

    public static RegistrySetting Parse(string target)
    {
        var parts = target["reg:".Length..].Split('|');
        var hiveName = parts[0][..4];
        var hive = hiveName switch
        {
            "HKLM" => RegistryHive.LocalMachine,
            "HKCU" => RegistryHive.CurrentUser,
            _ => throw new FormatException($"Unsupported hive in {target}"),
        };
        return new(hive, parts[0][5..], parts[1], Enum.Parse<RegKind>(parts[2]));
    }
}

/// <summary>
/// dx:Key — one "Key=Value;" entry inside HKCU\...\DirectX\UserGpuPreferences\DirectXUserGlobalSettings,
/// which several Windows graphics toggles share. Only our key is touched, never the whole string.
/// </summary>
public sealed class DirectXGlobalSetting(string key) : ISetting
{
    private static readonly RegistrySetting Store =
        new(RegistryHive.CurrentUser, @"Software\Microsoft\DirectX\UserGpuPreferences", "DirectXUserGlobalSettings", RegKind.String);

    public string Target => $"dx:{key}";
    public string? Read() => ParseMap(Store.Read()).GetValueOrDefault(key);

    public void Write(string? value)
    {
        var map = ParseMap(Store.Read());
        if (value is null) map.Remove(key); else map[key] = value;
        Store.Write(map.Count == 0 ? null : Format(map));
    }

    public static Dictionary<string, string> ParseMap(string? s)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in (s ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var i = pair.IndexOf('=');
            if (i > 0) map[pair[..i]] = pair[(i + 1)..];
        }
        return map;
    }

    public static string Format(Dictionary<string, string> map) => string.Concat(map.Select(kv => $"{kv.Key}={kv.Value};"));
}

internal static class PowerApi
{
    [DllImport("powrprof.dll")] public static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr scheme);
    [DllImport("powrprof.dll")] public static extern uint PowerSetActiveScheme(IntPtr root, ref Guid scheme);
    [DllImport("powrprof.dll")] public static extern uint PowerReadACValueIndex(IntPtr root, ref Guid scheme, ref Guid sub, ref Guid setting, out uint value);
    [DllImport("powrprof.dll")] public static extern uint PowerWriteACValueIndex(IntPtr root, ref Guid scheme, ref Guid sub, ref Guid setting, uint value);
    [DllImport("powrprof.dll")] public static extern uint PowerReadFriendlyName(IntPtr root, ref Guid scheme, IntPtr sub, IntPtr setting, IntPtr buffer, ref uint size);
    [DllImport("kernel32.dll")] public static extern IntPtr LocalFree(IntPtr mem);

    public static Guid ActiveScheme()
    {
        Check(PowerGetActiveScheme(IntPtr.Zero, out var ptr), "PowerGetActiveScheme");
        try { return Marshal.PtrToStructure<Guid>(ptr); }
        finally { LocalFree(ptr); }
    }

    public static bool SchemeExists(Guid scheme)
    {
        uint size = 0;
        return PowerReadFriendlyName(IntPtr.Zero, ref scheme, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, ref size) == 0;
    }

    public static void Check(uint err, string api)
    {
        if (err != 0) throw new System.ComponentModel.Win32Exception((int)err, $"{api} falhou ({err}).");
    }
}

/// <summary>power:{scheme}:{subgroup}:{setting} — AC (plugged-in) value of one setting in one specific plan.</summary>
public sealed class PowerSetting(Guid scheme, Guid subgroup, Guid setting) : ISetting
{
    /// <summary>The setting in whichever plan is active right now (resolved when the tweak is evaluated).</summary>
    public static PowerSetting InActivePlan(Guid subgroup, Guid setting) => new(PowerApi.ActiveScheme(), subgroup, setting);

    public string Target => $"power:{scheme}:{subgroup}:{setting}";

    public string? Read()
    {
        Guid s = scheme, g = subgroup, k = setting;
        return PowerApi.PowerReadACValueIndex(IntPtr.Zero, ref s, ref g, ref k, out var v) == 0 ? v.ToString() : null;
    }

    public void Write(string? value)
    {
        if (value is null) return; // power settings can't be "absent"; nothing to restore
        Guid s = scheme, g = subgroup, k = setting;
        PowerApi.Check(PowerApi.PowerWriteACValueIndex(IntPtr.Zero, ref s, ref g, ref k, uint.Parse(value)), "PowerWriteACValueIndex");
        if (PowerApi.ActiveScheme() == scheme) PowerApi.Check(PowerApi.PowerSetActiveScheme(IntPtr.Zero, ref s), "PowerSetActiveScheme"); // re-apply so it takes effect now
    }

    public static PowerSetting Parse(string target)
    {
        var p = target.Split(':');
        return new(Guid.Parse(p[1]), Guid.Parse(p[2]), Guid.Parse(p[3]));
    }
}

/// <summary>powerplan:active — which power plan is active (value = scheme GUID).</summary>
public sealed class ActivePowerPlanSetting : ISetting
{
    public string Target => "powerplan:active";
    public string? Read() => PowerApi.ActiveScheme().ToString();

    public void Write(string? value)
    {
        if (value is null) return;
        var g = Guid.Parse(value);
        PowerApi.Check(PowerApi.PowerSetActiveScheme(IntPtr.Zero, ref g), "PowerSetActiveScheme");
    }
}

/// <summary>
/// mouse:acceleration — "threshold1,threshold2,acceleration" as SPI_GETMOUSE reports it. Windows' "Enhance pointer
/// precision" is acceleration ≠ 0 (default "6,10,1"). Written with SPI_SETMOUSE so it applies now and persists.
/// </summary>
public sealed class MouseAccelerationSetting : ISetting
{
    public const string Off = "0,0,0";
    private const uint SpiGetMouse = 0x0003, SpiSetMouse = 0x0004, SpifUpdateIniFile = 0x01, SpifSendChange = 0x02;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SystemParametersInfo(uint action, uint param, int[] values, uint winIni);

    public string Target => "mouse:acceleration";

    public string? Read()
    {
        var v = new int[3];
        if (!SystemParametersInfo(SpiGetMouse, 0, v, 0)) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        return string.Join(",", v);
    }

    public void Write(string? value)
    {
        var v = Parse(value ?? throw new ArgumentNullException(nameof(value)));
        if (!SystemParametersInfo(SpiSetMouse, 0, v, SpifUpdateIniFile | SpifSendChange))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
    }

    /// <summary>Three small non-negative integers (thresholds up to a few dozen, acceleration 0–2); anything else is refused.</summary>
    public static int[] Parse(string value)
    {
        var parts = value.Split(',');
        if (parts.Length != 3 || !parts.All(p => int.TryParse(p, out var n) && n is >= 0 and <= 100))
            throw new ArgumentException($"Valor inválido para aceleração do mouse: {value}");
        return [.. parts.Select(int.Parse)];
    }
}

public static class SettingFactory
{
    /// <summary>Recreates a setting from its target. BCD and DNS run tools, so they need the runner.</summary>
    public static ISetting FromTarget(string target, Execution.ProcessRunner? runner = null) => target switch
    {
        _ when target.StartsWith("reg:") => RegistrySetting.Parse(target),
        _ when target.StartsWith("dx:") => new DirectXGlobalSetting(target[3..]),
        _ when target.StartsWith("power:") => PowerSetting.Parse(target),
        "powerplan:active" => new ActivePowerPlanSetting(),
        "mouse:acceleration" => new MouseAccelerationSetting(),
        _ when target.StartsWith("bcd:") && runner is not null => new BcdSetting(target[4..], runner),
        _ when target.StartsWith("dns:") && runner is not null && Guid.TryParse(target[4..].Trim('{', '}'), out _) =>
            new Network.DnsSetting(target[4..], runner),
        _ when target.StartsWith("appx:") && runner is not null && Apps.AppxService.FamilyNamePattern().IsMatch(target[5..]) =>
            new Apps.AppxSetting(target[5..], new Apps.AppxService(runner)),
        "defender:scan-cpu-limit" when runner is not null => new Security.DefenderScanCpuLimitSetting(runner),
        "winupdate:pause" => new Security.WindowsUpdatePauseSetting(),
        _ => throw new FormatException($"Alvo desconhecido: {target}"),
    };
}
