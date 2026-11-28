using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GSM.Core.Hardware;
using Microsoft.Extensions.Logging;
using Wpf.Ui.Controls;

namespace GSM.App.ViewModels;

public sealed record InfoRow(string Label, string Value);
public sealed record InfoSection(string Title, SymbolRegular Icon, IReadOnlyList<InfoRow> Rows, string? Note = null)
{
    public bool HasNote => Note is not null;
}

public sealed partial class HardwareViewModel(HardwareService hardware, ILogger<HardwareViewModel> log) : ObservableObject
{
    public ObservableCollection<InfoSection> Sections { get; } = [];

    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(ForceRefreshCommand))] private bool _isLoading;
    [ObservableProperty] private string _status = "";

    private bool CanRefresh => !IsLoading;

    public async Task RefreshAsync(bool force = false)
    {
        IsLoading = true;
        Status = "Detectando hardware…";
        try
        {
            var s = await hardware.GetAsync(force);
            Sections.Clear();
            foreach (var sec in Build(s)) Sections.Add(sec);
            Status = $"Atualizado às {s.CollectedAt:HH:mm:ss}" + (s.Errors.Count > 0 ? $" — falhas: {string.Join("; ", s.Errors)}" : "");
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Hardware page failed");
            Status = $"Erro na detecção: {ex.Message}";
        }
        finally { IsLoading = false; }
    }

    [RelayCommand(CanExecute = nameof(CanRefresh))]
    private Task ForceRefreshAsync() => RefreshAsync(force: true);

    public static string Gb(long bytes) => bytes >= 1L << 40 ? $"{bytes / (double)(1L << 40):0.##} TB" : $"{bytes / (double)(1L << 30):0.#} GB";
    private static string Date(DateTime? d) => d?.ToString("dd/MM/yyyy") ?? "—";

    private static IEnumerable<InfoSection> Build(SystemSnapshot s)
    {
        if (s.Cpu is { } c)
            yield return new("Processador", SymbolRegular.DeveloperBoard24,
            [
                new("Modelo", c.Name), new("Fabricante", c.Manufacturer),
                new("Núcleos / threads", $"{c.Cores} / {c.Threads}"), new("Clock base", $"{c.MaxClockMhz} MHz"),
            ]);

        foreach (var g in s.Gpus)
            yield return new("Placa de vídeo", SymbolRegular.Games24,
            [
                new("Modelo", g.Name), new("Fabricante", g.Vendor),
                new("Memória de vídeo", g.VramBytes is { } v ? Gb(v) : "—"),
                new("Driver", $"{g.DriverVersion} ({Date(g.DriverDate)})"),
                new("Resizable BAR", g.ResizableBar switch { true => "Ativo", false => "Desativado", null => "Não verificável" }),
            ]);

        if (s.Board is { } b)
            yield return new("Placa-mãe e BIOS", SymbolRegular.Board24,
            [
                new("Placa-mãe", $"{b.Manufacturer} {b.Product}".Trim()),
                new("BIOS", $"{b.BiosVendor} {b.BiosVersion}".Trim()), new("Data da BIOS", Date(b.BiosDate)),
            ]);

        if (s.Memory.Count > 0)
        {
            var type = s.Memory[0].SmbiosType switch { 26 => "DDR4", 34 => "DDR5", 24 => "DDR3", _ => "" };
            List<InfoRow> rows =
            [
                new("Total", $"{Gb(s.TotalMemoryBytes)} {type}".Trim()),
                new("Módulos", s.Memory.Count.ToString()),
                new("Velocidade configurada", $"{s.Memory.Min(m => m.ConfiguredMts)} MT/s"),
            ];
            rows.AddRange(s.Memory.Select(m => new InfoRow(m.Slot,
                $"{Gb(m.CapacityBytes)} · {m.ConfiguredMts}/{m.RatedMts} MT/s · " +
                string.Join(' ', new[] { m.Manufacturer is "Unknown" ? "" : m.Manufacturer, m.PartNumber }.Where(x => x.Length > 0)))));
            yield return new("Memória RAM", SymbolRegular.BoardSplit24, rows);
        }

        if (s.Disks.Count > 0)
            yield return new("Armazenamento", SymbolRegular.HardDrive24,
                [.. s.Disks.Select(d => new InfoRow($"{d.Name}", string.Join(" · ", new[]
                {
                    $"{d.BusType} {d.MediaType}", Gb(d.SizeBytes), d.Health,
                    d.TemperatureC is { } t ? $"{t} °C" : null,
                    d.WearPercent is { } w ? $"{w}% de desgaste" : null,
                    d.PowerOnHours is { } h ? $"{h} h ligado" : null,
                }.Where(x => x is not null))))],
                s.DiskCountersNeedAdmin ? "Temperatura, desgaste e horas de uso exigem o modo administrador (Configurações)." : null);

        if (s.Windows is { } w)
            yield return new("Windows", SymbolRegular.Window24,
            [
                new("Sistema", $"{w.Name} {w.Edition}"), new("Versão", w.DisplayVersion),
                new("Build", $"{w.Build}.{w.Ubr}"),
                new("Disco do sistema", $"{Gb(s.SystemDriveFreeBytes)} livres de {Gb(s.SystemDriveTotalBytes)}"),
            ]);

        if (s.Displays.Count > 0)
            yield return new("Monitores", SymbolRegular.Desktop24,
                [.. s.Displays.Select(d => new InfoRow($"{d.Device}{(d.IsPrimary ? " (principal)" : "")}",
                    $"{d.Width}×{d.Height} @ {d.CurrentHz} Hz (máx. {d.MaxHz} Hz) · {d.Adapter}"))]);

        if (s.Network.Count > 0)
            yield return new("Rede", SymbolRegular.Globe24,
                [.. s.Network.Select(n => new InfoRow(n.Name,
                    $"{n.Type} · {(n.IsUp ? SpeedText(n.SpeedBps) : "desconectado")} · {n.Description}"))]);

        if (s.Drivers.Count > 0)
            yield return new("Drivers principais", SymbolRegular.Toolbox24,
                [.. s.Drivers.Select(d => new InfoRow($"{d.Class}: {d.Device}", $"{d.Version} · {Date(d.Date)} · {d.Provider}"))]);
    }

    private static string SpeedText(long bps) => bps >= 1_000_000_000 ? $"{bps / 1e9:0.#} Gbps" : $"{bps / 1e6:0} Mbps";
}
