using GSM.Core.Hardware;

namespace GSM.Core.Tweaks;

public enum Evidence { Comprovado, DependenteDeHardware, DependenteDeJogo, SemBeneficioConsistente, Desaconselhado }
public enum TweakCategory { Desempenho, Gaming, Sistema, Avancado, Aplicativos, Seguranca }

public sealed record TweakMetadata(
    string Name, string Description, string Goal, string Benefit, string SideEffects,
    string Compatibility, bool RequiresRestart, string Source, Evidence Evidence, TweakCategory Category);

public sealed record Compatibility(bool IsCompatible, string? Reason = null)
{
    public static readonly Compatibility Ok = new(true);
    public static Compatibility No(string reason) => new(false, reason);
}

public sealed record TweakState(string Current, string Recommended, bool IsApplied);

/// <summary>One value the app changed. <c>null</c> means "absent" (registry value didn't exist, BCD element not set).</summary>
public sealed record ValueChange(string Target, string? Original, string? New);

/// <summary>
/// One optimization, as data: the settings it touches and the value it wants for each.
/// State, apply, revert and drift detection are generic, so adding a tweak never needs new logic.
/// A tweak with no settings is informational: documented and classified, deliberately not applicable.
/// </summary>
public sealed class Tweak
{
    public required string Id { get; init; }
    public required TweakMetadata Meta { get; init; }
    public bool RequiresAdmin { get; init; }
    public string AppliedLabel { get; init; } = "Ativado";
    public string NotAppliedLabel { get; init; } = "Desativado";
    /// <summary>Settings and desired values. Built on demand because some depend on live state (e.g. the active power plan).</summary>
    public Func<IReadOnlyList<(ISetting Setting, string? Desired)>>? Values { get; init; }
    public Func<SystemSnapshot, Compatibility> Check { get; init; } = _ => Compatibility.Ok;
    /// <summary>Extra confirmation text for changes that reduce security or touch boot configuration.</summary>
    public string? DangerWarning { get; init; }

    public bool IsInformational => Values is null;

    public TweakState GetState()
    {
        if (Values is null) return new("—", "—", false);
        var applied = Values().All(v => v.Setting.Read() == v.Desired);
        return new(applied ? AppliedLabel : NotAppliedLabel, AppliedLabel, applied);
    }

    /// <summary>Writes the desired values; on failure rolls back what was already written and rethrows.</summary>
    public List<ValueChange> Apply()
    {
        var done = new List<(ISetting Setting, ValueChange Change)>();
        try
        {
            foreach (var (setting, desired) in Values!())
            {
                var original = setting.Read();
                if (original == desired) continue;
                setting.Write(desired);
                done.Add((setting, new(setting.Target, original, desired)));
            }
            return [.. done.Select(d => d.Change)];
        }
        catch
        {
            foreach (var (setting, change) in Enumerable.Reverse(done))
                try { setting.Write(change.Original); } catch { /* best effort; the original error is what matters */ }
            throw;
        }
    }
}
