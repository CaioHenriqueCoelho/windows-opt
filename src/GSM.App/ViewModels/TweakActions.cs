using System.Windows;
using GSM.Core.Execution;
using GSM.Core.Tweaks;

namespace GSM.App.ViewModels;

/// <summary>
/// The user-facing flow around the engine: admin prompts, risk confirmations and the
/// "changed externally" warning. Shared by the tweak pages and the history page.
/// </summary>
public sealed class TweakActions(TweakEngine engine)
{
    public TweakEngine Engine => engine;

    private static bool Ask(string text, string title, MessageBoxImage icon = MessageBoxImage.Question) =>
        MessageBox.Show(text, title, MessageBoxButton.YesNo, icon, MessageBoxResult.No) == MessageBoxResult.Yes;

    /// <summary>Returns false (and offers to relaunch elevated) when admin is needed but missing.</summary>
    public static bool EnsureAdmin()
    {
        if (Elevation.IsElevated) return true;
        if (Ask("Esta operação precisa do modo administrador.\n\nReabrir o Gaming Setup Manager como administrador agora?", "Administrador necessário")
            && Elevation.RelaunchElevated() == RelaunchResult.Started)
            Application.Current.Shutdown();
        return false;
    }

    /// <summary>Applies after the needed confirmations. Returns a message for the UI.</summary>
    public async Task<string> ApplyAsync(Tweak t)
    {
        if (t.RequiresAdmin && !EnsureAdmin()) return "Requer administrador.";

        if (t.Meta.Category == TweakCategory.Avancado || t.DangerWarning is not null)
        {
            var text = $"{t.Meta.Name}\n\n{t.DangerWarning ?? "Ajuste avançado."}\n\nEfeitos colaterais: {t.Meta.SideEffects}\n\n" +
                       $"Reverter: pelo botão Restaurar ou pela tela Histórico.{(t.Meta.RequiresRestart ? "\nRequer reinicialização." : "")}\n\nAplicar?";
            if (!Ask(text, "Confirmar ajuste avançado", MessageBoxImage.Warning)) return "Cancelado.";
        }

        var rec = await Task.Run(() => engine.Apply(t));
        return rec switch
        {
            null => "Já estava no estado recomendado — nada foi alterado.",
            { Success: true } => t.Meta.RequiresRestart ? "Aplicado. Reinicie o PC para ter efeito." : "Aplicado.",
            _ => $"Falhou: {rec.Error}",
        };
    }

    /// <summary>Reverts one journal record, warning before overwriting values changed outside the app.</summary>
    public async Task<string> RestoreAsync(ChangeRecord r)
    {
        var needsAdmin = r.Changes.Any(c => TweakEngine.NeedsAdminToRestore(c.Target));
        if (needsAdmin && !EnsureAdmin()) return "Requer administrador.";

        var result = await Task.Run(() => engine.Revert(r, force: false));
        if (result.Outcome == RevertOutcome.Drift)
        {
            var lines = string.Join("\n", result.Drift.Select(d =>
                $"• {d.Target}\n   atual: {d.Current ?? "(ausente)"} · o app aplicou: {d.Applied ?? "(ausente)"} · original: {d.Original ?? "(ausente)"}"));
            if (!Ask($"\"{r.TweakName}\" foi alterado fora do app depois de aplicado:\n\n{lines}\n\nRestaurar o valor original mesmo assim?",
                    "Alteração externa detectada", MessageBoxImage.Warning))
                return "Restauração cancelada (valor alterado externamente).";
            result = await Task.Run(() => engine.Revert(r, force: true));
        }
        return result.Outcome == RevertOutcome.Reverted ? "Restaurado." : $"Falhou: {result.Error}";
    }
}
