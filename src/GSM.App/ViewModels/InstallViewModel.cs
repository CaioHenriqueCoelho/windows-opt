using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GSM.Core.Hardware;
using GSM.Core.Installation;
using Microsoft.Extensions.Logging;

namespace GSM.App.ViewModels;

public sealed partial class AppItemViewModel(CatalogApp app) : ObservableObject
{
    public CatalogApp App { get; } = app;
    public bool IsManual => App.ManualUrl is not null;
    public bool IsWinget => !IsManual;
    public string Subtitle => App.Note ?? App.WingetId ?? "";

    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanSelect))] private bool _isApplicable = true;
    public bool CanSelect => IsWinget && IsApplicable;
    partial void OnIsApplicableChanged(bool value) { if (!value) IsSelected = false; }
    [ObservableProperty] private bool _isInstalled;
    /// <summary>WinGet itself recognizes the installed copy, so "winget upgrade" can act on it.</summary>
    public bool IsWingetTracked { get; set; }
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _hasError;
    [ObservableProperty] private string _status = app.ManualUrl is null ? "" : "Instalação manual";
}

public sealed partial class CategoryViewModel : ObservableObject
{
    public CategoryViewModel(string name, IEnumerable<AppItemViewModel> items)
    {
        Name = name;
        Items = [.. items];
        foreach (var i in Items)
            i.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(AppItemViewModel.IsSelected)) OnPropertyChanged(nameof(AllSelected)); };
    }

    public string Name { get; }
    public IReadOnlyList<AppItemViewModel> Items { get; }
    public bool HasSelectable => Items.Any(i => i.IsWinget);

    /// <summary>"Select all" for the category; manual-install items are never selectable.</summary>
    public bool AllSelected
    {
        get => Items.Where(i => i.CanSelect).All(i => i.IsSelected);
        set { foreach (var i in Items.Where(i => i.CanSelect)) i.IsSelected = value; }
    }
}

public sealed partial class InstallViewModel : ObservableObject
{
    private readonly WingetService _winget;
    private readonly ILogger<InstallViewModel> _log;
    private CancellationTokenSource? _cts;

    private readonly HardwareService _hardware;

    public InstallViewModel(WingetService winget, HardwareService hardware, ILogger<InstallViewModel> log)
    {
        _winget = winget;
        _hardware = hardware;
        _log = log;
        Categories = [.. AppCatalog.Load().Select(a => new AppItemViewModel(a)).GroupBy(i => i.App.Category)
            .Select(g => new CategoryViewModel(g.Key, g))];
    }

    public ObservableCollection<CategoryViewModel> Categories { get; }
    public bool WingetMissing => !_winget.IsAvailable;
    private IEnumerable<AppItemViewModel> AllItems => Categories.SelectMany(c => c.Items);

    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(InstallSelectedCommand), nameof(UpdateSelectedCommand), nameof(RefreshCommand), nameof(CancelCommand))]
    private bool _isRunning;
    [ObservableProperty] private double _progress;
    [ObservableProperty] private string _summary = "";

    private bool CanStart => !IsRunning && _winget.IsAvailable;

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task RefreshAsync()
    {
        IsRunning = true;
        Summary = "Verificando programas instalados…";
        try
        {
            await RefreshInstalledAsync(CancellationToken.None);
            Summary = $"{AllItems.Count(i => i.IsInstalled)} de {AllItems.Count()} programas do catálogo já instalados.";
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Installed check failed");
            Summary = $"Não foi possível verificar os instalados: {ex.Message}";
        }
        finally { IsRunning = false; }
    }

    private async Task RefreshInstalledAsync(CancellationToken ct)
    {
        var states = await _winget.DetectAsync(AllItems.Select(i => i.App), ct);
        var snapshot = await _hardware.GetAsync();
        foreach (var i in AllItems)
        {
            (i.IsInstalled, i.IsWingetTracked) = (states[i.App.Key].Installed, states[i.App.Key].WingetTracked);
            i.IsApplicable = i.App.AppliesTo(snapshot);
            if (i.IsBusy || i.HasError) continue;
            i.Status = (i.IsInstalled, i.IsWingetTracked, i.IsManual) switch
            {
                (false, _, _) when !i.IsApplicable => "Não se aplica a este hardware",
                (true, true, _) => "Instalado",
                (true, false, false) => "Instalado (fora do WinGet)",
                (true, false, true) => "Instalado",
                (false, _, true) => "Instalação manual",
                _ => "Não instalado",
            };
        }
    }

    [RelayCommand(CanExecute = nameof(CanStart))]
    private Task InstallSelectedAsync() => RunQueueAsync(upgrade: false);

    [RelayCommand(CanExecute = nameof(CanStart))]
    private Task UpdateSelectedAsync() => RunQueueAsync(upgrade: true);

    private async Task RunQueueAsync(bool upgrade)
    {
        var selected = AllItems.Where(i => i.IsSelected && i.CanSelect).ToList();
        if (selected.Count == 0) { Summary = "Nenhum programa selecionado."; return; }

        IsRunning = true;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        try
        {
            Summary = "Verificando programas instalados…";
            await RefreshInstalledAsync(ct);

            // Install skips what is already there (by any means); update only touches what WinGet tracks.
            var queue = selected.Where(i => upgrade ? i.IsWingetTracked : !i.IsInstalled).ToList();
            foreach (var i in selected.Except(queue))
                i.Status = (upgrade, i.IsInstalled) switch
                {
                    (true, true) => "Instalado fora do WinGet — atualize pelo próprio app",
                    (true, false) => "Não instalado — nada a atualizar",
                    _ => "Já instalado",
                };
            foreach (var i in queue) { i.Status = "Na fila"; i.HasError = false; }

            int done = 0, failed = 0;
            Progress = 0;
            foreach (var item in queue)
            {
                if (ct.IsCancellationRequested) { item.Status = "Cancelado"; continue; }
                Summary = $"{(upgrade ? "Atualizando" : "Instalando")} {item.App.Name} ({done + 1}/{queue.Count})…";
                item.IsBusy = true;
                item.Status = upgrade ? "Atualizando…" : "Instalando…";
                try
                {
                    // The running installer is never killed: cancelling only drops the items still queued.
                    var r = upgrade
                        ? await _winget.UpgradeAsync(item.App, l => item.Status = l, CancellationToken.None)
                        : await _winget.InstallAsync(item.App, l => item.Status = l, CancellationToken.None);
                    item.Status = r.Message;
                    item.HasError = r.Outcome is InstallOutcome.Failed or InstallOutcome.NotFound or InstallOutcome.TimedOut;
                    if (item.HasError) failed++;
                    _log.LogInformation("{Verb} {Id}: {Outcome} {Message}", upgrade ? "upgrade" : "install", item.App.WingetId, r.Outcome, r.Message);
                }
                catch (Exception ex)
                {
                    _log.LogError(ex, "Install of {Id} crashed", item.App.WingetId);
                    item.Status = $"Erro: {ex.Message}";
                    item.HasError = true;
                    failed++;
                }
                finally
                {
                    item.IsBusy = false;
                    Progress = 100.0 * ++done / queue.Count;
                }
            }

            await RefreshInstalledAsync(CancellationToken.None);
            Summary = ct.IsCancellationRequested
                ? $"Cancelado após {done} de {queue.Count}."
                : $"Concluído: {queue.Count - failed} ok, {failed} com erro.";
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Install queue failed");
            Summary = $"Erro: {ex.Message}";
        }
        finally
        {
            IsRunning = false;
            _cts.Dispose();
            _cts = null;
        }
    }

    [RelayCommand(CanExecute = nameof(IsRunning))]
    private void Cancel()
    {
        if (_cts is null) return; // a refresh is running, not a queue
        _cts.Cancel();
        Summary = "Cancelando — o instalador em andamento termina, os demais não serão iniciados.";
    }

    // Only catalog URLs (validated https vendor hosts) and the Store URI reach this.
    [RelayCommand]
    private void OpenUrl(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

    [RelayCommand]
    private void OpenStore() => OpenUrl(WingetService.AppInstallerStoreUri);
}
