using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GSM.Core.Apps;
using GSM.Core.Execution;
using GSM.Core.Hardware;
using GSM.Core.Installation;
using GSM.Core.Network;
using GSM.Core.Profiles;
using GSM.Core.Tweaks;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace GSM.App.ViewModels;

/// <summary>One proposed change in a profile review: an app to install or a tweak to apply.</summary>
public sealed partial class PlanItemViewModel : ObservableObject
{
    public CatalogApp? App { get; init; }
    public Tweak? Tweak { get; init; }
    public required string Name { get; init; }
    public required string Detail { get; init; }
    public string? Risk { get; init; }
    public string Badges { get; init; } = "";
    /// <summary>Why it can't be selected (incompatible, already done, manual install). Null = selectable.</summary>
    public string? Blocked { get; init; }
    /// <summary>Already in the desired state — still part of the setup when saving it as a profile.</summary>
    public bool IsSatisfied { get; init; }
    public bool CanSelect => Blocked is null;
    /// <summary>For "remove Windows app" items: the catalog package name saved in profiles.</summary>
    public string? RemoveAppName { get; init; }
    public bool HasRisk => !string.IsNullOrEmpty(Risk);

    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private string _status = "";
}

public sealed partial class MySetupViewModel(
    ProfileStore store, TweakActions actions, WingetService winget, HardwareService hardware, NetworkService network,
    AppxService appx, ILogger<MySetupViewModel> log) : ObservableObject
{
    private static readonly IReadOnlyList<CatalogApp> Catalog = AppCatalog.Load();

    public IReadOnlyList<SetupProfile> BuiltIns => BuiltInProfiles.All;
    public ObservableCollection<SetupProfile> CustomProfiles { get; } = [];
    public ObservableCollection<PlanItemViewModel> PlanApps { get; } = [];
    public ObservableCollection<PlanItemViewModel> PlanTweaks { get; } = [];
    public ObservableCollection<PlanItemViewModel> PlanRemovals { get; } = [];

    [ObservableProperty] private string _status = "";
    [ObservableProperty] private string _newProfileName = "";
    [ObservableProperty] private bool _isReviewing;
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(ApplyPlanCommand), nameof(SaveSelectionCommand), nameof(CaptureCurrentCommand))]
    private bool _isBusy;
    [ObservableProperty] private string _reviewTitle = "";
    [ObservableProperty] private string _reviewStatus = "";

    private bool NotBusy => !IsBusy;

    public void Reload()
    {
        CustomProfiles.Clear();
        foreach (var p in store.List()) CustomProfiles.Add(p);
        if (!IsReviewing) Status = CustomProfiles.Count == 0
            ? "Nenhum perfil próprio ainda. Crie um a partir deste PC ou salve a seleção de uma revisão."
            : $"{CustomProfiles.Count} perfil(is) salvo(s).";
    }

    // ───────────── Review (diagnose → show changes, risks → let the user uncheck) ─────────────

    [RelayCommand]
    private async Task ReviewAsync(SetupProfile p)
    {
        IsReviewing = true;
        IsBusy = true;
        ReviewTitle = $"Revisão: {p.Name}";
        ReviewStatus = "Diagnosticando o computador (hardware, programas instalados, estado atual de cada ajuste)…";
        PlanApps.Clear();
        PlanTweaks.Clear();
        PlanRemovals.Clear();
        try
        {
            var snapshot = await hardware.GetAsync(refresh: true);
            var appStates = p.Apps.Count > 0 ? await winget.DetectAsync(Catalog.Where(a => p.Apps.Contains(a.Key)), CancellationToken.None) : [];
            var (apps, tweaks) = await Task.Run(() => BuildPlan(p, snapshot, appStates));
            var removals = p.RemoveApps.Count > 0 ? await Task.Run(() => BuildRemovals(p)) : [];
            foreach (var i in apps) PlanApps.Add(i);
            foreach (var i in tweaks) PlanTweaks.Add(i);
            foreach (var i in removals) PlanRemovals.Add(i);
            var sel = apps.Concat(tweaks).Concat(removals).Count(i => i.IsSelected);
            ReviewStatus = $"{sel} alteração(ões) proposta(s). Desmarque o que não quiser. Itens bloqueados mostram o motivo.";
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Profile review failed");
            ReviewStatus = $"Erro no diagnóstico: {ex.Message}";
        }
        finally { IsBusy = false; }
    }

    private (List<PlanItemViewModel>, List<PlanItemViewModel>) BuildPlan(SetupProfile p, SystemSnapshot s, Dictionary<string, AppInstallState> appStates)
    {
        var apps = Catalog.Where(a => p.Apps.Contains(a.Key)).Select(a =>
        {
            var installed = appStates.TryGetValue(a.Key, out var st) && st.Installed;
            var blocked = installed ? "Já instalado"
                : !a.AppliesTo(s) ? "Não se aplica a este hardware"
                : a.ManualUrl is not null ? "Instalação manual: use a tela Instalações > Página oficial" : null;
            return new PlanItemViewModel
            {
                App = a, Name = a.Name, Detail = a.WingetId ?? a.ManualUrl!, Blocked = blocked, IsSatisfied = installed,
                Badges = a.Interactive ? "Abre o instalador do fabricante" : "", IsSelected = blocked is null,
            };
        }).ToList();

        var tweaks = new List<PlanItemViewModel>();
        var engine = actions.Engine;
        foreach (var id in p.Tweaks.Concat(p.OptInTweaks))
            if (engine.Catalog.FirstOrDefault(t => t.Id == id) is { } t)
                tweaks.Add(TweakItem(t, s, optIn: p.OptInTweaks.Contains(id)));

        if (p.Dns is { } preset)
        {
            var servers = preset == "google" ? DnsPresets.Google : DnsPresets.Cloudflare;
            foreach (var a in NetworkService.GetAdapters().Where(a => a.Gateways.Count > 0))
                tweaks.Add(TweakItem(DnsSetting.Tweak(a, network.Dns(a.Id), servers, preset == "google" ? "Google" : "Cloudflare"), s, optIn: false));
        }
        return (apps, tweaks);
    }

    /// <summary>One listing of installed apps for all removals (each AppxSetting read would run PowerShell again).</summary>
    private List<PlanItemViewModel> BuildRemovals(SetupProfile p)
    {
        var installed = appx.List();
        var items = new List<PlanItemViewModel>();
        foreach (var name in p.RemoveApps)
        {
            if (BuiltInAppCatalog.Apps.FirstOrDefault(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is not { } app) continue;
            var matches = installed.Where(i => app.Matches(i.Name) && BuiltInAppCatalog.IsOffered(i)).ToList();
            if (matches.Count == 0)
                items.Add(new() { Name = $"Remover app: {app.FriendlyName}", Detail = app.Description, Blocked = "Já removido / não instalado", IsSatisfied = true, RemoveAppName = app.Name });
            foreach (var pkg in matches)
                items.Add(new()
                {
                    Tweak = AppxSetting.RemoveTweak(pkg, appx), RemoveAppName = app.Name,
                    Name = $"Remover app: {app.FriendlyName}", Detail = $"Instalado ({pkg.Version})  →  Removido",
                    Risk = app.Advice == AppAdvice.KeepForGaming ? "Jogos Xbox/Game Pass podem depender deste app." : null,
                    IsSelected = true,
                });
        }
        return items;
    }

    private static PlanItemViewModel TweakItem(Tweak t, SystemSnapshot s, bool optIn)
    {
        var compat = t.Check(s);
        TweakState? state = null;
        string? error = null;
        if (compat.IsCompatible)
        {
            try { state = t.GetState(); }
            catch (Exception ex) { error = ex.Message; }
        }
        var blocked = !compat.IsCompatible ? compat.Reason : error is not null ? $"Não foi possível ler: {error}" : state!.IsApplied ? "Já no estado recomendado" : null;
        return new PlanItemViewModel
        {
            Tweak = t,
            Name = t.Meta.Name,
            Detail = state is null ? "" : $"Atual: {state.Current}  →  Novo: {state.Recommended}",
            Risk = t.DangerWarning ?? (t.Meta.SideEffects is "—" ? null : $"Efeitos colaterais: {t.Meta.SideEffects}"),
            Badges = string.Join("  ·  ", new[]
            {
                TweakItemViewModel.EvidenceLabel(t.Meta.Evidence), t.Meta.RequiresRestart ? "requer reinício" : null, t.RequiresAdmin ? "requer administrador" : null,
                optIn ? "avançado: marque se quiser" : null,
            }.Where(x => x is not null)),
            Blocked = blocked,
            IsSatisfied = state?.IsApplied == true,
            IsSelected = blocked is null && !optIn,
        };
    }

    [RelayCommand]
    private void CloseReview()
    {
        IsReviewing = false;
        Reload();
    }

    // ───────────── Apply (admin check → confirm → restore point → item by item → report) ─────────────

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task ApplyPlanAsync()
    {
        var apps = PlanApps.Where(i => i.IsSelected && i.CanSelect).ToList();
        var tweaks = PlanTweaks.Concat(PlanRemovals).Where(i => i.IsSelected && i.CanSelect).ToList();
        if (apps.Count + tweaks.Count == 0) { ReviewStatus = "Nada selecionado."; return; }
        if (tweaks.Any(i => i.Tweak!.RequiresAdmin) && !TweakActions.EnsureAdmin()) return;

        var dangers = tweaks.Where(i => i.Tweak!.DangerWarning is not null).Select(i => $"• {i.Name}: {i.Tweak!.DangerWarning}").ToList();
        var restart = tweaks.Any(i => i.Tweak!.Meta.RequiresRestart);
        var text = $"Aplicar {tweaks.Count} otimização(ões) e instalar {apps.Count} programa(s)?\n\n" +
                   (Elevation.IsElevated ? "Antes, será solicitado um ponto de restauração do Windows. " : "") +
                   "Cada alteração é registrada no Histórico com o valor original e pode ser restaurada." +
                   (restart ? "\n\nAlgumas alterações exigem reiniciar o PC." : "") +
                   (dangers.Count > 0 ? "\n\nATENÇÃO:\n" + string.Join("\n", dangers) : "");
        if (MessageBox.Show(text, ReviewTitle, MessageBoxButton.YesNo, dangers.Count > 0 ? MessageBoxImage.Warning : MessageBoxImage.Question,
                MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        IsBusy = true;
        int ok = 0, failed = 0;
        try
        {
            if (Elevation.IsElevated)
            {
                ReviewStatus = "Criando ponto de restauração…";
                try { ReviewStatus = await Task.Run(() => actions.Engine.CreateRestorePoint($"Gaming Setup Manager: {ReviewTitle}")); }
                catch (Exception ex) { log.LogWarning(ex, "Restore point failed"); ReviewStatus = $"Ponto de restauração não criado ({ex.Message}); seguindo com o histórico do app."; }
            }

            foreach (var i in tweaks)
            {
                i.Status = "Aplicando…";
                var rec = await Task.Run(() => actions.Engine.Apply(i.Tweak!));
                (i.Status, ok, failed) = rec switch
                {
                    null => ("Já estava aplicado", ok + 1, failed),
                    { Success: true } => ("✓ Aplicado", ok + 1, failed),
                    _ => ($"✗ {rec.Error}", ok, failed + 1),
                };
                i.IsSelected = false;
            }
            foreach (var i in apps)
            {
                i.Status = "Instalando…";
                var r = await winget.InstallAsync(i.App!, l => i.Status = l, CancellationToken.None);
                var bad = r.Outcome is InstallOutcome.Failed or InstallOutcome.NotFound or InstallOutcome.TimedOut;
                i.Status = (bad ? "✗ " : "✓ ") + r.Message;
                if (bad) failed++; else ok++;
                i.IsSelected = false;
            }
            ReviewStatus = $"Concluído: {ok} ok, {failed} com erro." + (restart ? " Reinicie o PC para concluir." : "") + " Detalhes no Histórico e no log.";
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Profile apply failed");
            ReviewStatus = $"Erro: {ex.Message}";
        }
        finally { IsBusy = false; }
    }

    // ───────────── Saving / managing profiles ─────────────

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private void SaveSelection()
    {
        // The setup = what is selected + what is already in place (+ manual apps, so they stay as reminders).
        bool Wanted(PlanItemViewModel i) => i.IsSelected || i.IsSatisfied;
        var dnsItem = PlanTweaks.FirstOrDefault(i => Wanted(i) && i.Tweak!.Id.StartsWith("dns:"));
        var dnsServers = dnsItem?.Tweak!.Values!().Single().Desired;
        SaveProfile(new SetupProfile
        {
            Name = NewProfileName,
            Apps = [.. PlanApps.Where(i => Wanted(i) || i.App!.ManualUrl is not null).Select(i => i.App!.Key)],
            // Advanced items are active only if the user ticked them; ones merely already in place stay opt-in.
            Tweaks = [.. PlanTweaks.Where(i => Wanted(i) && !i.Tweak!.Id.StartsWith("dns:") && (i.IsSelected || !IsAdvanced(i.Tweak))).Select(i => i.Tweak!.Id)],
            OptInTweaks = [.. PlanTweaks.Where(i => i.IsSatisfied && !i.IsSelected && IsAdvanced(i.Tweak!)).Select(i => i.Tweak!.Id)],
            RemoveApps = [.. PlanRemovals.Where(Wanted).Select(i => i.RemoveAppName!).Distinct()],
            Dns = dnsServers == string.Join(",", DnsPresets.Google) ? "google" : dnsServers is null ? null : "cloudflare",
        });
    }

    /// <summary>Captures this PC: installed catalog apps, tweaks already in the recommended state, DNS preset in use.</summary>
    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task CaptureCurrentAsync()
    {
        IsBusy = true;
        Status = "Lendo programas instalados e o estado de cada otimização…";
        try
        {
            var snapshot = await hardware.GetAsync();
            var states = await winget.DetectAsync(Catalog, CancellationToken.None);
            var applied = await Task.Run(() => actions.Engine.Catalog
                .Where(t => !t.IsInformational && t.Check(snapshot).IsCompatible)
                .Where(t => { try { return t.GetState().IsApplied; } catch { return false; } })
                .ToList());
            var dns = NetworkService.GetAdapters().Where(a => a.Gateways.Count > 0).Select(a => string.Join(",", a.Dns)).FirstOrDefault();
            // Windows apps from the catalog that are absent here = removed on this PC; never the ones games need.
            var installedApps = await Task.Run(appx.List);
            var removeApps = BuiltInAppCatalog.Apps
                .Where(a => a.Advice != AppAdvice.KeepForGaming && !a.Name.EndsWith('*') && !installedApps.Any(i => a.Matches(i.Name)))
                .Select(a => a.Name).ToList();
            SaveProfile(new()
            {
                Name = NewProfileName,
                Apps = [.. Catalog.Where(a => states[a.Key].Installed).Select(a => a.Key)],
                // Advanced/security-related states found on this PC were not necessarily chosen: keep them opt-in.
                Tweaks = [.. applied.Where(t => !IsAdvanced(t)).Select(t => t.Id)],
                OptInTweaks = [.. applied.Where(IsAdvanced).Select(t => t.Id)],
                RemoveApps = removeApps,
                Dns = dns == string.Join(",", DnsPresets.Cloudflare) ? "cloudflare" : dns == string.Join(",", DnsPresets.Google) ? "google" : null,
            });
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Capture failed");
            Status = $"Erro: {ex.Message}";
        }
        finally { IsBusy = false; }
    }

    private static bool IsAdvanced(Tweak t) => t.Meta.Category == TweakCategory.Avancado;

    private void SaveProfile(SetupProfile p)
    {
        if (string.IsNullOrWhiteSpace(p.Name)) { Status = ReviewStatus = "Digite um nome para o perfil."; return; }
        if (store.Exists(p.Name) && MessageBox.Show($"Já existe um perfil \"{p.Name.Trim()}\". Substituir?", "Salvar perfil",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;
        try
        {
            var saved = store.Save(p);
            Status = ReviewStatus = $"Perfil \"{saved.Name}\" salvo: {saved.Apps.Count} programa(s), {saved.Tweaks.Count} otimização(ões){(saved.Dns is null ? "" : $", DNS {saved.Dns}")}.";
            NewProfileName = "";
            var keepReview = IsReviewing;
            Reload();
            if (keepReview) IsReviewing = true;
        }
        catch (Exception ex) { Status = ReviewStatus = $"Não foi possível salvar: {ex.Message}"; }
    }

    [RelayCommand]
    private void Duplicate(SetupProfile p)
    {
        var copy = store.Duplicate(p);
        Reload();
        Status = $"Criado \"{copy.Name}\".";
    }

    [RelayCommand]
    private void Delete(SetupProfile p)
    {
        if (MessageBox.Show($"Excluir o perfil \"{p.Name}\"? (Não desfaz nenhuma alteração já aplicada.)", "Excluir perfil",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        store.Delete(p.Name);
        Reload();
    }

    [RelayCommand]
    private void Export(SetupProfile p)
    {
        var dlg = new SaveFileDialog { FileName = $"{p.Name}.gsm-profile.json", Filter = "Perfil (JSON)|*.json" };
        if (dlg.ShowDialog() != true) return;
        store.Export(p, dlg.FileName);
        Status = $"Exportado para {dlg.FileName}. Guarde fora do SSD que será formatado.";
    }

    [RelayCommand]
    private void Import()
    {
        var dlg = new OpenFileDialog { Filter = "Perfil (JSON)|*.json" };
        if (dlg.ShowDialog() != true) return;
        try
        {
            var p = store.Import(dlg.FileName);
            Reload();
            Status = $"Perfil \"{p.Name}\" importado. Clique em Revisar para ver o que falta neste PC.";
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Profile import failed");
            Status = $"Perfil inválido: {ex.Message}";
        }
    }
}
