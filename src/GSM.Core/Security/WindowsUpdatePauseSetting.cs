using Microsoft.Win32;
using GSM.Core.Tweaks;

namespace GSM.Core.Security;

/// <summary>
/// winupdate:pause — pauses quality and feature updates using the Policy CSP that Settings' own
/// "Pause updates" button writes (Update/PauseQualityUpdatesPeriod, Update/PauseFeatureUpdatesPeriod;
/// see Microsoft Learn's Policy CSP reference). Not a bypass: it is the same official mechanism, just
/// reached through the registry mirror of that policy instead of the Settings UI.
/// </summary>
public sealed class WindowsUpdatePauseSetting : ISetting
{
    public const int MaxDays = 35; // Windows' own limit for a pause
    private const string PolicyKey = @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate";

    private static RegistrySetting StartTime(string prefix) => new(RegistryHive.LocalMachine, PolicyKey, $"Pause{prefix}UpdatesStartTime", RegKind.String);
    private static RegistrySetting Period(string prefix) => new(RegistryHive.LocalMachine, PolicyKey, $"Pause{prefix}UpdatesPeriod", RegKind.DWord);
    private static readonly string[] Prefixes = ["Quality", "Feature"];

    public string Target => "winupdate:pause";

    public string? Read()
    {
        var start = StartTime("Quality").Read();
        var period = Period("Quality").Read();
        if (start is null || period is null) return null;
        if (!DateTime.TryParse(start, out var startDate) || !int.TryParse(period, out var days)) return null;
        return DateTime.Now < startDate.AddDays(days) ? days.ToString() : null; // expired: report as not paused
    }

    public void Write(string? value)
    {
        if (value is null)
        {
            foreach (var prefix in Prefixes) { StartTime(prefix).Write(null); Period(prefix).Write(null); }
            return;
        }
        if (!int.TryParse(value, out var days) || days is < 1 || days > MaxDays)
            throw new ArgumentException($"Dias inválidos para pausar o Windows Update (1–{MaxDays}): {value}");
        var today = DateTime.Now.ToString("yyyy-MM-dd");
        foreach (var prefix in Prefixes) { StartTime(prefix).Write(today); Period(prefix).Write(days.ToString()); }
    }

    public static Tweak Tweak(int days)
    {
        if (days is < 1 || days > MaxDays) throw new ArgumentOutOfRangeException(nameof(days));
        return new()
        {
            Id = "security.pause-windows-update",
            Meta = new($"Pausar o Windows Update por {days} dia(s)",
                "Adia atualizações de qualidade e de recursos pela política oficial do Windows Update — o mesmo mecanismo do botão \"Pausar atualizações\" em Configurações.",
                "Evitar que o Windows baixe ou instale uma atualização no meio de uma sessão de jogo.",
                "Nenhuma atualização chega, nem as de segurança, enquanto durar a pausa. O Windows retoma sozinho ao fim do prazo (máximo 35 dias).",
                "Fica sem atualizações de segurança pelo período escolhido.",
                "Windows 10 e 11. Requer administrador.", false,
                "Microsoft Learn — Policy CSP: Update/PauseQualityUpdatesPeriod e Update/PauseFeatureUpdatesPeriod.",
                Evidence.Comprovado, TweakCategory.Seguranca),
            RequiresAdmin = true,
            DangerWarning = $"Isto pausa TODAS as atualizações do Windows, inclusive as de segurança, por {days} dia(s). " +
                             "O Windows retoma sozinho ao fim do prazo, e você pode retomar antes a qualquer momento.",
            AppliedLabel = $"Pausado por {days} dia(s)", NotAppliedLabel = "Não pausado",
            Values = () => [(new WindowsUpdatePauseSetting(), days.ToString())],
        };
    }
}
