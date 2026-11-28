using System.Management;
using GSM.Core.Execution;
using Microsoft.Extensions.Logging;

namespace GSM.Core.Tweaks;

public sealed record DriftItem(string Target, string? Current, string? Applied, string? Original);
public enum RevertOutcome { Reverted, Drift, Failed }
public sealed record RevertResult(RevertOutcome Outcome, IReadOnlyList<DriftItem> Drift, string? Error = null);

/// <summary>Applies tweaks through the journal and reverts journal records, refusing silent overwrites of external changes.</summary>
public sealed class TweakEngine
{
    private readonly ProcessRunner _runner;
    private readonly ILogger<TweakEngine> _log;

    public TweakEngine(ProcessRunner runner, ChangeJournal journal, ILogger<TweakEngine> log)
    {
        _runner = runner;
        _log = log;
        Journal = journal;
        runner.Allow(BcdSetting.BcdEdit);
        Catalog = TweakCatalog.Build(runner);
    }

    public ChangeJournal Journal { get; }
    public IReadOnlyList<Tweak> Catalog { get; }

    public ISetting SettingFor(string target) => SettingFactory.FromTarget(target, _runner);

    public bool IsValidTarget(string target)
    {
        try { SettingFor(target); return true; }
        catch (FormatException) { return false; }
    }

    /// <summary>Applies and journals the tweak. Returns null when it was already in the recommended state (nothing written).</summary>
    public ChangeRecord? Apply(Tweak t)
    {
        if (t.RequiresAdmin && !Elevation.IsElevated) throw new UnauthorizedAccessException("Esta otimização requer o modo administrador.");
        ChangeRecord record;
        try
        {
            var changes = t.Apply();
            if (changes.Count == 0) return null;
            record = new() { TweakId = t.Id, TweakName = t.Meta.Name, Category = t.Meta.Category, Changes = changes, Success = true };
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Apply {Tweak} failed", t.Id);
            record = new() { TweakId = t.Id, TweakName = t.Meta.Name, Category = t.Meta.Category, Success = false, Error = ex.Message };
        }
        Journal.Add(record);
        _log.LogInformation("Apply {Tweak}: success={Success} {Changes}", t.Id, record.Success,
            string.Join("; ", record.Changes.Select(c => $"{c.Target}: {c.Original ?? "(ausente)"} -> {c.New ?? "(ausente)"}")));
        return record;
    }

    public static bool NeedsAdminToRestore(string target) =>
        target.StartsWith("reg:HKLM") || target.StartsWith("bcd:") || target.StartsWith("dns:") ||
        target.StartsWith("defender:") || target.StartsWith("winupdate:");

    public ChangeRecord? LatestActive(string tweakId) =>
        Journal.Records.LastOrDefault(r => r.TweakId == tweakId && r.IsActive);

    /// <summary>
    /// Restores the original values. If any value no longer matches what the app wrote (changed by the user,
    /// Windows or another tool), returns <see cref="RevertOutcome.Drift"/> unless <paramref name="force"/>.
    /// </summary>
    public RevertResult Revert(ChangeRecord r, bool force)
    {
        try
        {
            if (r.Changes.Any(c => NeedsAdminToRestore(c.Target))
                && !Elevation.IsElevated)
                throw new UnauthorizedAccessException("Restaurar esta alteração requer o modo administrador.");

            var drift = r.Changes
                .Select(c => (c, current: SettingFor(c.Target).Read()))
                .Where(x => x.current != x.c.New)
                .Select(x => new DriftItem(x.c.Target, x.current, x.c.New, x.c.Original))
                .ToList();
            if (drift.Count > 0 && !force) return new(RevertOutcome.Drift, drift);

            foreach (var c in Enumerable.Reverse(r.Changes)) SettingFor(c.Target).Write(c.Original);
            r.RevertedAt = DateTime.Now;
            Journal.Save();
            _log.LogInformation("Reverted {Tweak} ({Id}), forced={Force}, drift={Drift}", r.TweakId, r.Id, force, drift.Count);
            return new(RevertOutcome.Reverted, drift);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Revert {Tweak} ({Id}) failed", r.TweakId, r.Id);
            return new(RevertOutcome.Failed, [], ex.Message);
        }
    }

    /// <summary>System Restore point (admin). Windows silently skips it if another was created in the last 24 h.</summary>
    public string CreateRestorePoint(string description)
    {
        if (!Elevation.IsElevated) throw new UnauthorizedAccessException("Criar ponto de restauração requer o modo administrador.");
        using var cls = new ManagementClass(@"\\.\root\default", "SystemRestore", null);
        using var args = cls.GetMethodParameters("CreateRestorePoint");
        args["Description"] = description;
        args["RestorePointType"] = 12; // MODIFY_SETTINGS
        args["EventType"] = 100;       // BEGIN_SYSTEM_CHANGE
        using var result = cls.InvokeMethod("CreateRestorePoint", args, null);
        var code = Convert.ToUInt32(result["ReturnValue"]);
        _log.LogInformation("CreateRestorePoint returned {Code}", code);
        return code switch
        {
            0 => "Ponto de restauração solicitado. (O Windows ignora o pedido se já criou um nas últimas 24 horas.)",
            1058 => "A Proteção do Sistema está desativada no disco do Windows. Ative-a em Propriedades do Sistema > Proteção do Sistema.",
            _ => $"O Windows recusou criar o ponto de restauração (código {code}).",
        };
    }
}
