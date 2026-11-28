using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GSM.Core.Hardware;
using GSM.Core.Tweaks;
using Microsoft.Extensions.Logging;

namespace GSM.App.ViewModels;

public sealed partial class TweakItemViewModel(Tweak tweak, TweakActions actions, Action onChanged) : ObservableObject
{
    public Tweak Tweak { get; } = tweak;
    public TweakMetadata Meta => Tweak.Meta;
    public bool IsActionable => !Tweak.IsInformational;

    public string EvidenceText => EvidenceLabel(Meta.Evidence);

    public static string EvidenceLabel(Evidence e) => e switch
    {
        Evidence.Comprovado => "Comprovado",
        Evidence.DependenteDeHardware => "Dependente de hardware",
        Evidence.DependenteDeJogo => "Dependente de jogo",
        Evidence.SemBeneficioConsistente => "Sem benefício consistente",
        _ => "Desaconselhado",
    };
    public string EvidenceColor => Meta.Evidence switch
    {
        Evidence.Comprovado => "#FF2E7D32",
        Evidence.DependenteDeHardware or Evidence.DependenteDeJogo => "#FF1F5F99",
        Evidence.SemBeneficioConsistente => "#FF5F5F5F",
        _ => "#FFB3261E",
    };
    public string Badges => string.Join("  ·  ", new[]
    {
        Meta.RequiresRestart ? "Requer reinício" : null,
        Tweak.RequiresAdmin ? "Requer administrador" : null,
    }.Where(x => x is not null));

    [ObservableProperty] private string _current = "…";
    [ObservableProperty] private string _recommended = "";
    [ObservableProperty] private string? _incompatibleReason;
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(ApplyCommand))] private bool _isApplied;
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(ApplyCommand), nameof(RestoreCommand))] private bool _isBusy;
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(RestoreCommand))] private bool _hasActiveChange;
    [ObservableProperty] private string _message = "";

    public bool IsIncompatible => IncompatibleReason is not null;
    partial void OnIncompatibleReasonChanged(string? value) { OnPropertyChanged(nameof(IsIncompatible)); ApplyCommand.NotifyCanExecuteChanged(); }

    public sealed record Reading(Compatibility Compat, TweakState? State, string? Error, bool HasActiveChange);

    /// <summary>Reads system state; safe off the UI thread (touches no bound properties).</summary>
    public Reading Read(SystemSnapshot s)
    {
        var compat = Tweak.Check(s);
        var active = actions.Engine.LatestActive(Tweak.Id) is not null;
        if (!compat.IsCompatible) return new(compat, null, null, active); // e.g. BCD can't even be read without admin
        try { return new(compat, Tweak.GetState(), null, active); }
        catch (Exception ex) { return new(compat, null, ex.Message, active); }
    }

    /// <summary>Applies a reading; UI thread only (raises CanExecuteChanged).</summary>
    public void Show(Reading r)
    {
        IncompatibleReason = r.Compat.IsCompatible ? null : r.Compat.Reason;
        if (r.State is { } st) (Current, Recommended, IsApplied) = (st.Current, st.Recommended, st.IsApplied);
        else (Current, Recommended) = (r.Error is null ? "—" : $"Não foi possível ler: {r.Error}", "—");
        HasActiveChange = r.HasActiveChange;
    }

    private bool CanApply => IsActionable && !IsBusy && !IsApplied && !IsIncompatible;
    private bool CanRestore => !IsBusy && HasActiveChange;

    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ApplyAsync()
    {
        IsBusy = true;
        try { Message = await actions.ApplyAsync(Tweak); }
        finally { IsBusy = false; onChanged(); }
    }

    [RelayCommand(CanExecute = nameof(CanRestore))]
    private async Task RestoreAsync()
    {
        var rec = actions.Engine.LatestActive(Tweak.Id);
        if (rec is null) return;
        IsBusy = true;
        try { Message = await actions.RestoreAsync(rec); }
        finally { IsBusy = false; onChanged(); }
    }
}

public sealed record TweakGroup(string Name, IReadOnlyList<TweakItemViewModel> Items);

/// <summary>A page of tweaks for some categories. The Windows and Advanced pages are two instances.</summary>
public abstract partial class TweaksViewModel : ObservableObject
{
    private readonly HardwareService _hardware;
    private readonly ILogger _log;

    protected TweaksViewModel(TweakActions actions, HardwareService hardware, ILogger log, params TweakCategory[] categories)
    {
        _hardware = hardware;
        _log = log;
        Groups = [.. actions.Engine.Catalog
            .Where(t => categories.Contains(t.Meta.Category))
            .GroupBy(t => t.IsInformational ? "Classificados — não aplicáveis por falta de evidência ou por risco" : CategoryName(t.Meta.Category))
            .Select(g => new TweakGroup(g.Key, [.. g.Select(t => new TweakItemViewModel(t, actions, () => _ = RefreshAsync()))]))];
    }

    public ObservableCollection<TweakGroup> Groups { get; }
    [ObservableProperty] private string _status = "";

    private static string CategoryName(TweakCategory c) => c switch
    {
        TweakCategory.Desempenho => "Desempenho",
        TweakCategory.Gaming => "Gaming",
        TweakCategory.Sistema => "Sistema",
        TweakCategory.Seguranca => "Segurança",
        _ => "Ajustes avançados",
    };

    public async Task RefreshAsync()
    {
        try
        {
            var snapshot = await _hardware.GetAsync();
            var items = Groups.SelectMany(g => g.Items).Where(i => i.IsActionable).ToList();
            var readings = await Task.Run(() => items.Select(i => i.Read(snapshot)).ToList());
            for (var n = 0; n < items.Count; n++) items[n].Show(readings[n]);
            Status = $"{items.Count(i => i.IsApplied)} de {items.Count} no estado recomendado · {items.Count(i => i.IsIncompatible)} incompatíveis com este PC.";
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Tweak refresh failed");
            Status = $"Erro ao ler o estado: {ex.Message}";
        }
    }
}

public sealed class WindowsTweaksViewModel(TweakActions a, HardwareService h, ILogger<WindowsTweaksViewModel> l)
    : TweaksViewModel(a, h, l, TweakCategory.Desempenho, TweakCategory.Gaming, TweakCategory.Sistema);

public sealed class AdvancedTweaksViewModel(TweakActions a, HardwareService h, ILogger<AdvancedTweaksViewModel> l)
    : TweaksViewModel(a, h, l, TweakCategory.Avancado);
