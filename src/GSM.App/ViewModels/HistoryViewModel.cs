using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GSM.Core.Tweaks;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace GSM.App.ViewModels;

public sealed record HistoryItem(ChangeRecord Record)
{
    public string When => Record.Timestamp.ToString("dd/MM/yyyy HH:mm:ss");
    public string Category => Record.Category.ToString();
    public string Status => Record switch
    {
        { Success: false } => $"Falhou: {Record.Error}",
        { RevertedAt: { } at } => $"Restaurada em {at:dd/MM/yyyy HH:mm}",
        _ => "Ativa",
    };
    public string Changes => string.Join("\n", Record.Changes.Select(c => $"{c.Target}:  {c.Original ?? "(ausente)"}  →  {c.New ?? "(ausente)"}"));
    public bool CanRestore => Record.IsActive;
}

public sealed partial class HistoryViewModel(TweakActions actions, ILogger<HistoryViewModel> log) : ObservableObject
{
    public ObservableCollection<HistoryItem> Items { get; } = [];
    public IReadOnlyList<TweakCategory> Categories { get; } = Enum.GetValues<TweakCategory>();

    [ObservableProperty] private TweakCategory _selectedCategory = TweakCategory.Gaming;
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private bool _isBusy;

    public void Reload()
    {
        Items.Clear();
        foreach (var r in actions.Engine.Journal.Records.Reverse()) Items.Add(new(r));
        var active = Items.Count(i => i.CanRestore);
        Status = Items.Count == 0 ? "Nenhuma alteração feita pelo app ainda." : $"{Items.Count} registros · {active} alteração(ões) ativa(s).";
    }

    [RelayCommand]
    private async Task RestoreItemAsync(HistoryItem item) => await RestoreManyAsync([item.Record]);

    [RelayCommand]
    private Task RestoreCategoryAsync() =>
        RestoreManyAsync([.. actions.Engine.Journal.Records.Where(r => r.IsActive && r.Category == SelectedCategory)]);

    [RelayCommand]
    private Task RestoreAllAsync()
    {
        var all = actions.Engine.Journal.Records.Where(r => r.IsActive).ToList();
        if (all.Count > 0 && MessageBox.Show($"Restaurar todas as {all.Count} alterações ativas feitas pelo app?", "Restaurar tudo",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return Task.CompletedTask;
        return RestoreManyAsync(all);
    }

    /// <summary>Newest first, so stacked changes to the same value unwind in the right order.</summary>
    private async Task RestoreManyAsync(IReadOnlyList<ChangeRecord> records)
    {
        if (records.Count == 0) { Status = "Nada para restaurar."; return; }
        IsBusy = true;
        var results = new List<string>();
        try
        {
            foreach (var r in records.OrderByDescending(r => r.Timestamp))
                results.Add($"{r.TweakName}: {await actions.RestoreAsync(r)}");
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Restore failed");
            results.Add($"Erro: {ex.Message}");
        }
        finally { IsBusy = false; }
        Reload();
        Status = string.Join("  |  ", results);
    }

    [RelayCommand]
    private void Export()
    {
        var dlg = new SaveFileDialog { FileName = $"gsm-backup-{DateTime.Now:yyyyMMdd-HHmm}.json", Filter = "Backup JSON|*.json" };
        if (dlg.ShowDialog() != true) return;
        actions.Engine.Journal.Export(dlg.FileName);
        Status = $"Backup exportado para {dlg.FileName}";
    }

    [RelayCommand]
    private void Import()
    {
        var dlg = new OpenFileDialog { Filter = "Backup JSON|*.json" };
        if (dlg.ShowDialog() != true) return;
        try
        {
            var n = actions.Engine.Journal.Import(dlg.FileName, actions.Engine.IsValidTarget);
            Reload();
            Status = $"{n} registro(s) importado(s). Ao restaurar, valores que já mudaram neste PC serão sinalizados antes de qualquer alteração.";
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Import failed");
            Status = $"Backup inválido: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task CreateRestorePointAsync()
    {
        if (!TweakActions.EnsureAdmin()) return;
        IsBusy = true;
        try { Status = await Task.Run(() => actions.Engine.CreateRestorePoint("Gaming Setup Manager")); }
        catch (Exception ex) { Status = $"Falhou: {ex.Message}"; }
        finally { IsBusy = false; }
    }
}
