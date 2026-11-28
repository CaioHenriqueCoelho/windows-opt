using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GSM.Core.Network;
using Microsoft.Extensions.Logging;

namespace GSM.App.ViewModels;

public sealed partial class AdapterViewModel(AdapterInfo info) : ObservableObject
{
    public AdapterInfo Info { get; } = info;
    public string Title => $"{Info.Name} · {Info.Type}";
    public string Details => string.Join("\n", new[]
    {
        $"Placa: {Info.Description}",
        $"Velocidade do link: {(Info.SpeedBps >= 1_000_000_000 ? $"{Info.SpeedBps / 1e9:0.#} Gbps" : $"{Info.SpeedBps / 1e6:0} Mbps")}",
        $"IPv4: {string.Join(", ", Info.Ipv4)}   ·   Gateway: {string.Join(", ", Info.Gateways)}",
        $"DNS: {string.Join(", ", Info.Dns)} {(Info.DnsIsDhcp ? "(automático/DHCP)" : "(manual)")}",
        $"MTU da interface: {Info.Mtu}",
    });
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private bool _canRestoreDns;
}

public sealed partial class NetworkViewModel(NetworkService network, TweakActions actions, ILogger<NetworkViewModel> log) : ObservableObject
{
    public ObservableCollection<AdapterViewModel> Adapters { get; } = [];
    public ObservableCollection<ProcessConnections> Connections { get; } = [];
    public ObservableCollection<NicPowerSetting> NicPower { get; } = [];

    [ObservableProperty] private string _pingHost = "1.1.1.1";
    [ObservableProperty] private string _pingResult = "";
    [ObservableProperty] private string _mtuResult = "";
    [ObservableProperty] private string _tcpOutput = "";
    [ObservableProperty] private string _tcpFindings = "";
    [ObservableProperty] private string _nicPowerStatus = "";
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(PingCommand), nameof(MtuCommand))] private bool _isTesting;

    private bool NotTesting => !IsTesting;

    public void Load()
    {
        Adapters.Clear();
        foreach (var a in NetworkService.GetAdapters())
            Adapters.Add(new(a) { CanRestoreDns = actions.Engine.LatestActive($"dns:{a.Id}") is not null });
        try
        {
            NicPower.Clear();
            foreach (var p in NetworkService.NicPowerSettings()) NicPower.Add(p);
            NicPowerStatus = NicPower.Count == 0
                ? "Nenhuma opção de economia de energia exposta pelo driver da placa de rede."
                : "Opções de economia de energia do driver (somente leitura). \"Energy Efficient Ethernet\"/\"Green Ethernet\" podem causar quedas de link em alguns roteadores; altere em Gerenciador de Dispositivos > placa de rede > Avançado, se tiver problemas.";
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "NIC power settings unavailable");
            NicPowerStatus = $"Não foi possível ler as opções do driver: {ex.Message}";
        }
    }

    [RelayCommand]
    private void UseHost(string host)
    {
        PingHost = host == "gateway" ? Adapters.SelectMany(a => a.Info.Gateways).FirstOrDefault() ?? "1.1.1.1" : host;
    }

    [RelayCommand(CanExecute = nameof(NotTesting))]
    private async Task PingAsync()
    {
        IsTesting = true;
        try
        {
            var progress = new Progress<int>(n => PingResult = $"Testando {PingHost}… {n}/50");
            var s = await NetworkService.PingAsync(PingHost.Trim(), 50, CancellationToken.None, progress);
            PingResult = s.Received == 0
                ? $"{s.Host}: sem resposta (perda 100%). O host pode bloquear ping."
                : $"{s.Host}: média {s.Avg} ms · mín {s.Min} ms · máx {s.Max} ms · jitter {s.Jitter:0.#} ms · perda {s.LossPercent:0.#}% ({s.Sent - s.Received} de {s.Sent})";
        }
        catch (Exception ex) { PingResult = $"Erro: {ex.Message}"; }
        finally { IsTesting = false; }
    }

    [RelayCommand(CanExecute = nameof(NotTesting))]
    private async Task MtuAsync()
    {
        IsTesting = true;
        MtuResult = $"Descobrindo MTU até {PingHost}…";
        try
        {
            var mtu = await NetworkService.DiscoverMtuAsync(PingHost.Trim(), CancellationToken.None);
            MtuResult = mtu is null
                ? "Não foi possível medir (host não responde a ping)."
                : $"MTU do caminho: {mtu} bytes.{(mtu < 1500 ? " Abaixo de 1500 é comum em PPPoE (1492) e VPN; o Windows já ajusta isso sozinho." : " Padrão Ethernet, nada a ajustar.")}";
        }
        catch (Exception ex) { MtuResult = $"Erro: {ex.Message}"; }
        finally { IsTesting = false; }
    }

    [RelayCommand]
    private async Task TcpAsync()
    {
        try
        {
            TcpOutput = await network.TcpGlobalAsync(CancellationToken.None);
            var f = NetworkService.TcpFindings(TcpOutput);
            TcpFindings = f.Count == 0 ? "Nenhuma configuração TCP problemática encontrada." : string.Join("\n", f);
        }
        catch (Exception ex) { TcpOutput = $"Erro: {ex.Message}"; }
    }

    [RelayCommand]
    private async Task ConnectionsAsync()
    {
        var list = await Task.Run(NetworkService.ConnectionsByProcess);
        Connections.Clear();
        foreach (var c in list.Take(25)) Connections.Add(c);
    }

    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(TopCpuCommand))] private bool _isSamplingCpu;
    public ObservableCollection<ProcessActivity> TopCpu { get; } = [];

    [RelayCommand(CanExecute = nameof(NotSamplingCpu))]
    private async Task TopCpuAsync()
    {
        IsSamplingCpu = true;
        try
        {
            // Deixe o jogo aberto: ele aparece nesta lista junto com qualquer coisa que esteja competindo com ele.
            var list = await NetworkService.TopCpuProcessesAsync(TimeSpan.FromSeconds(3), minPercent: 0.3, CancellationToken.None);
            TopCpu.Clear();
            foreach (var p in list.Take(15)) TopCpu.Add(p);
        }
        finally { IsSamplingCpu = false; }
    }

    private bool NotSamplingCpu => !IsSamplingCpu;

    [RelayCommand]
    private Task DnsCloudflareAsync(AdapterViewModel a) => SetDnsAsync(a, DnsPresets.Cloudflare, "Cloudflare");
    [RelayCommand]
    private Task DnsGoogleAsync(AdapterViewModel a) => SetDnsAsync(a, DnsPresets.Google, "Google");
    [RelayCommand]
    private Task DnsAutoAsync(AdapterViewModel a) => SetDnsAsync(a, [], "automático");

    private async Task SetDnsAsync(AdapterViewModel a, string[] servers, string label)
    {
        a.Message = await actions.ApplyAsync(DnsSetting.Tweak(a.Info, network.Dns(a.Info.Id), servers, label));
        var msg = a.Message;
        Load();
        var fresh = Adapters.FirstOrDefault(x => x.Info.Id == a.Info.Id);
        if (fresh is not null) fresh.Message = msg;
    }

    [RelayCommand]
    private async Task RestoreDnsAsync(AdapterViewModel a)
    {
        var rec = actions.Engine.LatestActive($"dns:{a.Info.Id}");
        if (rec is null) return;
        var msg = await actions.RestoreAsync(rec);
        Load();
        var fresh = Adapters.FirstOrDefault(x => x.Info.Id == a.Info.Id);
        if (fresh is not null) fresh.Message = msg;
    }
}
