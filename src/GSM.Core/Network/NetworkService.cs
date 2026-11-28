using System.ComponentModel;
using System.Diagnostics;
using System.Management;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using GSM.Core.Execution;
using GSM.Core.Tweaks;
using Microsoft.Win32;

namespace GSM.Core.Network;

public sealed record AdapterInfo(string Id, string Name, string Description, string Type, long SpeedBps, int Mtu, int Index,
    IReadOnlyList<string> Ipv4, IReadOnlyList<string> Gateways, IReadOnlyList<string> Dns, bool DnsIsDhcp);

public sealed record PingStats(string Host, int Sent, int Received, long Min, long Avg, long Max, double Jitter)
{
    public double LossPercent => Sent == 0 ? 0 : 100.0 * (Sent - Received) / Sent;
}

public sealed record ProcessConnections(int Pid, string Process, int Tcp, int Udp);
public sealed record ProcessActivity(int Pid, string Process, double CpuPercent, long WorkingSetBytes);
public sealed record NicPowerSetting(string Adapter, string Setting, string Value);

public static class DnsPresets
{
    public static readonly string[] Cloudflare = ["1.1.1.1", "1.0.0.1"];
    public static readonly string[] Google = ["8.8.8.8", "8.8.4.4"];
}

public sealed class NetworkService
{
    private static readonly string Netsh = Path.Combine(Environment.SystemDirectory, "netsh.exe");
    private readonly ProcessRunner _runner;

    public NetworkService(ProcessRunner runner)
    {
        _runner = runner;
        runner.Allow(Netsh);
    }

    public static List<AdapterInfo> GetAdapters() =>
        [.. NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up &&
                        n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) &&
                        n.Supports(NetworkInterfaceComponent.IPv4))
            .Select(n =>
            {
                var ip = n.GetIPProperties();
                var v4 = ip.GetIPv4Properties();
                return new AdapterInfo(n.Id, n.Name, n.Description,
                    n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? "Wi-Fi" : "Ethernet",
                    n.Speed, v4?.Mtu ?? 0, v4?.Index ?? -1,
                    [.. ip.UnicastAddresses.Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork).Select(a => a.Address.ToString())],
                    [.. ip.GatewayAddresses.Where(g => g.Address.AddressFamily == AddressFamily.InterNetwork).Select(g => g.Address.ToString())],
                    [.. ip.DnsAddresses.Where(d => d.AddressFamily == AddressFamily.InterNetwork).Select(d => d.ToString())],
                    DnsSetting.ReadServers(n.Id) == DnsSetting.Dhcp);
            })
            .Where(a => a.Gateways.Count > 0 || a.Ipv4.Count > 0)];

    /// <summary>Latency, loss and jitter (mean absolute difference between consecutive replies).</summary>
    public static async Task<PingStats> PingAsync(string host, int count, CancellationToken ct, IProgress<int>? progress = null)
    {
        using var ping = new Ping();
        var times = new List<long>();
        for (var i = 0; i < count; i++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var r = await ping.SendPingAsync(host, 1000);
                if (r.Status == IPStatus.Success) times.Add(r.RoundtripTime);
            }
            catch (PingException) { /* counts as lost */ }
            progress?.Report(i + 1);
            await Task.Delay(200, ct);
        }
        var jitter = times.Count > 1 ? times.Zip(times.Skip(1), (a, b) => Math.Abs(a - b)).Average() : 0;
        return new(host, count, times.Count, times.Count > 0 ? times.Min() : 0, times.Count > 0 ? (long)times.Average() : 0,
            times.Count > 0 ? times.Max() : 0, jitter);
    }

    /// <summary>Largest packet that passes without fragmentation (binary search with Don't Fragment). Path MTU = payload + 28.</summary>
    public static async Task<int?> DiscoverMtuAsync(string host, CancellationToken ct)
    {
        using var ping = new Ping();
        var opts = new PingOptions { DontFragment = true };
        async Task<bool> Fits(int size)
        {
            for (var attempt = 0; attempt < 2; attempt++) // one retry: a single lost packet is not "too big"
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var r = await ping.SendPingAsync(host, 1500, new byte[size], opts);
                    if (r.Status == IPStatus.Success) return true;
                    if (r.Status == IPStatus.PacketTooBig) return false;
                }
                catch (PingException) { }
            }
            return false;
        }
        if (!await Fits(548)) return null; // host unreachable or blocks ICMP
        int lo = 548, hi = 1472;
        while (lo < hi)
        {
            var mid = (lo + hi + 1) / 2;
            if (await Fits(mid)) lo = mid; else hi = mid - 1;
        }
        return lo + 28; // + IP (20) + ICMP (8) headers
    }

    public async Task<string> TcpGlobalAsync(CancellationToken ct)
    {
        var r = await _runner.RunAsync(Netsh, ["interface", "tcp", "show", "global"], TimeSpan.FromSeconds(30), ct, outputEncoding: ProcessRunner.OemEncoding);
        return (r.StdOut + r.StdErr).Trim();
    }

    /// <summary>Flags only settings known to hurt: auto-tuning disabled/restricted. Everything else is shown as-is.</summary>
    public static List<string> TcpFindings(string netshOutput)
    {
        var findings = new List<string>();
        var line = netshOutput.Split('\n').FirstOrDefault(l => l.Contains("Auto-Tuning", StringComparison.OrdinalIgnoreCase) ||
                                                              l.Contains("ajuste autom", StringComparison.OrdinalIgnoreCase));
        if (line is not null && (line.Contains("disabled", StringComparison.OrdinalIgnoreCase) || line.Contains("desabilitad", StringComparison.OrdinalIgnoreCase) ||
                                 line.Contains("restricted", StringComparison.OrdinalIgnoreCase) || line.Contains("restrit", StringComparison.OrdinalIgnoreCase) ||
                                 line.Contains("highlyrestricted", StringComparison.OrdinalIgnoreCase)))
            findings.Add("O ajuste automático da janela TCP (Auto-Tuning) está desativado/restrito. Isso reduz a velocidade de downloads e não melhora a latência em jogos. Para voltar ao padrão (como administrador): netsh interface tcp set global autotuninglevel=normal");
        return findings;
    }

    // ---- connections per process (GetExtendedTcpTable / GetExtendedUdpTable) ----
    [DllImport("iphlpapi.dll")] private static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool order, int af, int tableClass, int reserved);
    [DllImport("iphlpapi.dll")] private static extern uint GetExtendedUdpTable(IntPtr table, ref int size, bool order, int af, int tableClass, int reserved);
    private const int AfInet = 2, TcpTableOwnerPidAll = 5, UdpTableOwnerPid = 1;

    private static List<int> Pids(Func<IntPtr, int, (uint err, int size)> call, int rowSize, int pidOffset)
    {
        var (_, size) = call(IntPtr.Zero, 0);
        var buf = Marshal.AllocHGlobal(size);
        try
        {
            var (err, _) = call(buf, size);
            if (err != 0) return [];
            var rows = Marshal.ReadInt32(buf);
            return [.. Enumerable.Range(0, rows).Select(i => Marshal.ReadInt32(buf, 4 + i * rowSize + pidOffset))];
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    /// <summary>Who has network sockets open (TCP connections + UDP endpoints per process). Bandwidth per process would need ETW.</summary>
    public static List<ProcessConnections> ConnectionsByProcess()
    {
        // MIB_TCPROW_OWNER_PID = 6 DWORDs (pid last); MIB_UDPROW_OWNER_PID = 3 DWORDs (pid last).
        var tcp = Pids((b, s) => { var sz = s; var e = GetExtendedTcpTable(b, ref sz, false, AfInet, TcpTableOwnerPidAll, 0); return (e, sz); }, 24, 20);
        var udp = Pids((b, s) => { var sz = s; var e = GetExtendedUdpTable(b, ref sz, false, AfInet, UdpTableOwnerPid, 0); return (e, sz); }, 12, 8);
        return [.. tcp.Select(p => (p, tcp: 1, udp: 0)).Concat(udp.Select(p => (p, tcp: 0, udp: 1)))
            .Where(x => x.p > 4) // 0 = idle, 4 = System
            .GroupBy(x => x.p)
            .Select(g => new ProcessConnections(g.Key, ProcessName(g.Key), g.Sum(x => x.tcp), g.Sum(x => x.udp)))
            .OrderByDescending(x => x.Tcp + x.Udp)];
    }

    private static string ProcessName(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return p.ProcessName; }
        catch (ArgumentException) { return $"PID {pid}"; }
    }

    /// <summary>
    /// Who is actually busy right now: samples every process' CPU time twice, <paramref name="window"/> apart, and
    /// returns the ones that used more than <paramref name="minPercent"/> of a core's worth, worst first. Run this
    /// while a game is running to see what else is competing with it — the game itself will show up too.
    /// </summary>
    public static async Task<List<ProcessActivity>> TopCpuProcessesAsync(TimeSpan window, double minPercent, CancellationToken ct)
    {
        var before = new Dictionary<int, TimeSpan>();
        foreach (var p in Process.GetProcesses())
            using (p) { if (TryCpuTime(p, out var t)) before[p.Id] = t; }

        await Task.Delay(window, ct);

        var cores = Environment.ProcessorCount;
        var result = new List<ProcessActivity>();
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                if (!before.TryGetValue(p.Id, out var t0) || !TryCpuTime(p, out var t1)) continue;
                var pct = 100.0 * (t1 - t0).TotalMilliseconds / (window.TotalMilliseconds * cores);
                if (pct < minPercent) continue;
                long ws;
                try { ws = p.WorkingSet64; } catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { ws = 0; }
                result.Add(new(p.Id, p.ProcessName, pct, ws));
            }
        }
        return [.. result.OrderByDescending(x => x.CpuPercent)];

        // Some elevated/system processes throw Win32Exception here when the app itself isn't elevated.
        static bool TryCpuTime(Process p, out TimeSpan t)
        {
            try { t = p.TotalProcessorTime; return true; }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { t = default; return false; }
        }
    }

    /// <summary>Power-saving related advanced properties of the NIC driver (read-only diagnostic).</summary>
    public static List<NicPowerSetting> NicPowerSettings()
    {
        string[] keys = ["Energy", "Energia", "Green", "EEE", "Power Saving", "Economia", "Gigabit Lite", "Ethernet Verde"];
        using var s = new ManagementObjectSearcher(@"root\StandardCimv2", "SELECT Name, DisplayName, DisplayValue FROM MSFT_NetAdapterAdvancedPropertySettingData");
        return [.. s.Get().Cast<ManagementBaseObject>()
            .Select(o => new NicPowerSetting(o["Name"]?.ToString() ?? "", o["DisplayName"]?.ToString() ?? "", o["DisplayValue"]?.ToString() ?? ""))
            .Where(p => keys.Any(k => p.Setting.Contains(k, StringComparison.OrdinalIgnoreCase)))];
    }

    public DnsSetting Dns(string adapterId) => new(adapterId, _runner);
}

/// <summary>
/// dns:{interface GUID} — IPv4 DNS servers of one adapter. Read from the registry; written with netsh.
/// Value: "dhcp" or comma-separated IPv4 addresses. Journaled like any tweak, so it can be restored.
/// </summary>
public sealed class DnsSetting(string interfaceId, ProcessRunner runner) : ISetting
{
    public const string Dhcp = "dhcp";
    private static readonly string Netsh = Path.Combine(Environment.SystemDirectory, "netsh.exe");

    public string Target => $"dns:{interfaceId}";

    public string? Read() => ReadServers(interfaceId);

    public static string ReadServers(string interfaceId)
    {
        using var k = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\{interfaceId}");
        var v = (k?.GetValue("NameServer") as string)?.Trim();
        return string.IsNullOrEmpty(v) ? Dhcp : string.Join(",", v.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries));
    }

    public void Write(string? value)
    {
        var servers = value is null or Dhcp ? [] : value.Split(',');
        if (servers.Any(s => !IPAddress.TryParse(s, out var ip) || ip.AddressFamily != AddressFamily.InterNetwork))
            throw new ArgumentException($"Endereço DNS inválido: {value}"); // trust boundary: values may come from an imported backup
        var nic = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => n.Id == interfaceId)
                  ?? throw new InvalidOperationException("Adaptador de rede não encontrado.");
        var index = nic.GetIPProperties().GetIPv4Properties().Index.ToString();

        if (servers.Length == 0) Run("interface", "ipv4", "set", "dnsservers", $"name={index}", "source=dhcp");
        else
        {
            Run("interface", "ipv4", "set", "dnsservers", $"name={index}", "source=static", $"address={servers[0]}", "register=primary", "validate=no");
            for (var i = 1; i < servers.Length; i++)
                Run("interface", "ipv4", "add", "dnsservers", $"name={index}", $"address={servers[i]}", $"index={i + 1}", "validate=no");
        }
    }

    private void Run(params string[] args)
    {
        var r = runner.RunAsync(Netsh, args, TimeSpan.FromSeconds(30), outputEncoding: ProcessRunner.OemEncoding).GetAwaiter().GetResult();
        if (r.ExitCode != 0) throw new InvalidOperationException($"netsh falhou: {(r.StdOut + r.StdErr).Trim()}");
    }

    public static Tweak Tweak(AdapterInfo a, DnsSetting setting, string[] servers, string label) => new()
    {
        Id = $"dns:{a.Id}",
        Meta = new($"DNS {label} em {a.Name}", $"Servidores DNS IPv4: {(servers.Length == 0 ? "automático (DHCP)" : string.Join(", ", servers))}.",
            "Trocar o servidor que resolve nomes de domínio.", "Pode acelerar a abertura de sites e melhorar privacidade/confiabilidade. NÃO altera o ping dos jogos.",
            "Alguns provedores e redes corporativas exigem o DNS deles.", "Qualquer adaptador IPv4.", false,
            "Microsoft Learn — \"netsh interface ipv4\".", Evidence.SemBeneficioConsistente, TweakCategory.Sistema),
        RequiresAdmin = true,
        Values = () => [(setting, servers.Length == 0 ? Dhcp : string.Join(",", servers))],
    };
}
