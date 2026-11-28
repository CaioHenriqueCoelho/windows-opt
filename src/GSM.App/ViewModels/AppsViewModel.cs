using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GSM.Core.Apps;
using GSM.Core.Tweaks;
using Microsoft.Extensions.Logging;

namespace GSM.App.ViewModels;

public sealed partial class WindowsAppViewModel(AppxPackage package) : ObservableObject
{
    public AppxPackage Package { get; } = package;
    public BuiltInApp? Known { get; } = BuiltInAppCatalog.Find(package.Name);
    public string Title => Known?.FriendlyName ?? Package.Name;
    public string Subtitle => Known?.Description ?? $"{Package.Name} · instalado pela Microsoft Store";
    public AppAdvice Advice => Known?.Advice ?? AppAdvice.Unclassified;
    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private string _status = "";
}

public sealed partial class WindowsAppGroup : ObservableObject
{
    public WindowsAppGroup(string title, string description, IEnumerable<WindowsAppViewModel> items)
    {
        (Title, Description, Items) = (title, description, [.. items]);
        foreach (var i in Items)
            i.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(WindowsAppViewModel.IsSelected)) OnPropertyChanged(nameof(AllSelected)); };
    }

    public string Title { get; }
    public string Description { get; }
    public IReadOnlyList<WindowsAppViewModel> Items { get; }
    public bool AllSelected
    {
        get => Items.Count > 0 && Items.All(i => i.IsSelected);
        set { foreach (var i in Items) i.IsSelected = value; }
    }
}

public sealed record RemovedAppItem(ChangeRecord Record)
{
    public string Title => Record.TweakName.Replace("Remover app: ", "");
    public string When => $"Removido em {Record.Timestamp:dd/MM/yyyy HH:mm}";
}

public sealed partial class AppsViewModel(AppxService appx, TweakActions actions, ILogger<AppsViewModel> log) : ObservableObject
{
    public ObservableCollection<WindowsAppGroup> Groups { get; } = [];
    public ObservableCollection<RemovedAppItem> Removed { get; } = [];

    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(RemoveSelectedCommand), nameof(RefreshCommand))] private bool _isBusy;
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private bool _noMatches;

    /// <summary>Every listed app; <see cref="Groups"/> shows the ones matching the search. Selections survive filtering.</summary>
    private List<WindowsAppViewModel> _all = [];

    private bool NotBusy => !IsBusy;

    partial void OnSearchTextChanged(string value) => BuildGroups();

    /// <summary>Case- and accent-insensitive ("camera" finds "Câmera"), on the friendly name and the package name.</summary>
    public static bool MatchesSearch(string query, params string[] fields)
    {
        query = query.Trim();
        if (query.Length == 0) return true;
        var cmp = System.Globalization.CultureInfo.CurrentCulture.CompareInfo;
        const System.Globalization.CompareOptions opts = System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace;
        return fields.Any(f => cmp.IndexOf(f, query, opts) >= 0);
    }

    private void BuildGroups()
    {
        var visible = _all.Where(i => MatchesSearch(SearchText, i.Title, i.Package.Name)).ToList();
        Groups.Clear();
        void Add(AppAdvice a, string title, string desc)
        {
            var items = visible.Where(i => i.Advice == a).OrderBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
            if (items.Count > 0) Groups.Add(new(title, desc, items));
        }
        Add(AppAdvice.SafeToRemove, "Pode remover", "Apps pré-instalados, promocionais ou descontinuados. Nada no Windows ou em jogos depende deles.");
        Add(AppAdvice.RemoveIfUnused, "Remova se não usar", "Ferramentas úteis para algumas pessoas. Remova só o que você não usa.");
        Add(AppAdvice.KeepForGaming, "Mantenha se joga pela Xbox / Game Pass", "Jogos da Xbox/Game Pass, login Xbox em jogos e o Game Bar dependem destes.");
        Add(AppAdvice.Unclassified, "Outros apps da Microsoft Store", "Instalados por você ou pelo fabricante do PC. Sem classificação.");
        NoMatches = _all.Count > 0 && visible.Count == 0;
    }

    [RelayCommand(CanExecute = nameof(NotBusy))]
    public async Task RefreshAsync()
    {
        IsBusy = true;
        Status = "Lendo os apps instalados…";
        try
        {
            _all = (await Task.Run(appx.List)).Where(BuiltInAppCatalog.IsOffered).Select(p => new WindowsAppViewModel(p)).ToList();
            BuildGroups();
            ReloadRemoved();
            Status = $"{_all.Count} apps listados. Componentes do sistema, Microsoft Store, WinGet, codecs e painéis de driver não aparecem aqui.";
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Listing apps failed");
            Status = $"Não foi possível listar os apps: {ex.Message}";
        }
        finally { IsBusy = false; }
    }

    private void ReloadRemoved()
    {
        Removed.Clear();
        foreach (var r in actions.Engine.Journal.Records.Where(r => r.IsActive && r.Category == TweakCategory.Aplicativos).Reverse()) Removed.Add(new(r));
    }

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task RemoveSelectedAsync()
    {
        var selected = _all.Where(i => i.IsSelected).ToList(); // includes items hidden by the search; the confirmation lists them all
        if (selected.Count == 0) { Status = "Nenhum app selecionado."; return; }

        var gaming = selected.Where(i => i.Advice == AppAdvice.KeepForGaming).Select(i => $"• {i.Title}").ToList();
        var text = $"Remover {selected.Count} app(s) da sua conta?\n\n{string.Join("\n", selected.Select(i => $"• {i.Title}"))}\n\n" +
                   "Cada remoção fica no Histórico e pode ser desfeita em \"Removidos pelo app\" (ou pela Microsoft Store)." +
                   (gaming.Count > 0 ? $"\n\nATENÇÃO — jogos Xbox/Game Pass podem parar de funcionar sem:\n{string.Join("\n", gaming)}" : "");
        if (MessageBox.Show(text, "Remover apps do Windows", MessageBoxButton.YesNo,
                gaming.Count > 0 ? MessageBoxImage.Warning : MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        IsBusy = true;
        int ok = 0, failed = 0;
        try
        {
            foreach (var i in selected)
            {
                i.Status = "Removendo…";
                var rec = await Task.Run(() => actions.Engine.Apply(AppxSetting.RemoveTweak(i.Package, appx)));
                if (rec is { Success: false }) { i.Status = $"✗ {rec.Error}"; failed++; }
                else { i.Status = "✓ Removido"; ok++; }
            }
        }
        finally { IsBusy = false; }
        await RefreshAsync();
        Status = $"Removidos: {ok}. Falhas: {failed}.";
    }

    [RelayCommand]
    private async Task RestoreAsync(RemovedAppItem item)
    {
        IsBusy = true;
        string msg;
        try { msg = await actions.RestoreAsync(item.Record); }
        finally { IsBusy = false; }
        await RefreshAsync();
        Status = $"{item.Title}: {msg}" + (msg.StartsWith("Falhou") ? " Se os arquivos não estão mais no disco, reinstale pela Microsoft Store." : "");
    }
}
