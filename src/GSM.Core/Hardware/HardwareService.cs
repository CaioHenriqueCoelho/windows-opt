using System.Management;
using System.Net.NetworkInformation;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace GSM.Core.Hardware;

/// <summary>Read-only hardware/system detection (WMI, registry, Win32). Each section fails on its own.</summary>
public sealed partial class HardwareService(ILogger<HardwareService> log, Execution.ProcessRunner runner)
{
    private static readonly string NvidiaSmi = Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe"); // installed by the NVIDIA driver

    /// <summary>BAR1 = how much VRAM the CPU can map at once; above 256 MiB means Resizable BAR is active.</summary>
    public static bool? ResizableBarFromNvidiaSmi(string output)
    {
        var lines = output.Split('\n');
        var i = Array.FindIndex(lines, l => l.Contains("BAR1 Memory Usage"));
        if (i < 0) return null;
        var total = lines.Skip(i + 1).Take(3).FirstOrDefault(l => l.TrimStart().StartsWith("Total"));
        var m = total is null ? null : System.Text.RegularExpressions.Regex.Match(total, @"(\d+)\s*MiB");
        return m is { Success: true } ? int.Parse(m.Groups[1].Value) > 256 : null;
    }

    private bool? ReadNvidiaResizableBar()
    {
        if (!File.Exists(NvidiaSmi)) return null;
        runner.Allow(NvidiaSmi);
        var r = runner.RunAsync(NvidiaSmi, ["-q", "-d", "MEMORY"], TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();
        return r.ExitCode == 0 ? ResizableBarFromNvidiaSmi(r.StdOut) : null;
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"-\d{4}$")]
    private static partial System.Text.RegularExpressions.Regex FilterBinding();

    private Task<SystemSnapshot>? _current;
    private readonly object _gate = new();

    /// <summary>The cached snapshot, collected on first use; <paramref name="refresh"/> collects again.</summary>
    public Task<SystemSnapshot> GetAsync(bool refresh = false)
    {
        lock (_gate)
        {
            if (_current is null || refresh || _current.IsFaulted) _current = Task.Run(Collect);
            return _current;
        }
    }

    private SystemSnapshot Collect()
    {
        var errors = new List<string>();
        T Try<T>(string section, Func<T> f, T fallback)
        {
            try { return f(); }
            catch (Exception ex)
            {
                log.LogWarning(ex, "Hardware section {Section} failed", section);
                errors.Add($"{section}: {ex.Message}");
                return fallback;
            }
        }

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var cpu = Task.Run(() => Try("CPU", ReadCpu, null));
        var gpus = Task.Run(() => Try("GPU", ReadGpus, []));
        var board = Task.Run(() => Try("Placa-mãe/BIOS", ReadBoard, null));
        var mem = Task.Run(() => Try("Memória", ReadMemory, []));
        var disks = Task.Run(() => Try("Armazenamento", ReadDisks, ([], false)));
        var win = Task.Run(() => Try("Windows", ReadWindows, null));
        var displays = Task.Run(() => Try("Monitores", DisplayNative.GetDisplays, []));
        var net = Task.Run(() => Try("Rede", ReadNetwork, []));
        var drivers = Task.Run(() => Try("Drivers", ReadDrivers, []));
        Task.WaitAll(cpu, gpus, board, mem, disks, win, displays, net, drivers);

        var sysDrive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!);
        log.LogInformation("Hardware collected in {Ms} ms with {Errors} section errors", sw.ElapsedMilliseconds, errors.Count);
        return new SystemSnapshot
        {
            Cpu = cpu.Result, Gpus = gpus.Result, Board = board.Result, Memory = mem.Result,
            Disks = disks.Result.Item1, DiskCountersNeedAdmin = disks.Result.Item2,
            Windows = win.Result, Displays = displays.Result, Network = net.Result, Drivers = drivers.Result,
            SystemDriveFreeBytes = sysDrive.AvailableFreeSpace, SystemDriveTotalBytes = sysDrive.TotalSize,
            Errors = errors,
        };
    }

    private static List<ManagementBaseObject> Query(string wql, string scope = @"root\cimv2")
    {
        using var searcher = new ManagementObjectSearcher(scope, wql);
        return [.. searcher.Get().Cast<ManagementBaseObject>()];
    }

    private static string S(ManagementBaseObject o, string p) => (o[p]?.ToString() ?? "").Trim();
    private static int I(ManagementBaseObject o, string p) => o[p] is null ? 0 : Convert.ToInt32(o[p]);
    private static DateTime? D(ManagementBaseObject o, string p) =>
        o[p] is string s && s.Length >= 14 ? ManagementDateTimeConverter.ToDateTime(s) : null;

    private static CpuInfo? ReadCpu() => Query("SELECT Name, Manufacturer, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed FROM Win32_Processor")
        .Select(o => new CpuInfo(S(o, "Name"), S(o, "Manufacturer"), I(o, "NumberOfCores"), I(o, "NumberOfLogicalProcessors"), I(o, "MaxClockSpeed")))
        .FirstOrDefault();

    private List<GpuInfo> ReadGpus()
    {
        var vram = ReadVramByAdapterName();
        var gpus = Query("SELECT Name, AdapterCompatibility, DriverVersion, DriverDate, PNPDeviceID FROM Win32_VideoController")
            // Software-enumerated adapters (ROOT\...) are emulator/remote-desktop virtual displays, not GPUs.
            .Where(o => !S(o, "PNPDeviceID").StartsWith(@"ROOT\", StringComparison.OrdinalIgnoreCase))
            .Select(o => new GpuInfo(S(o, "Name"), S(o, "AdapterCompatibility"), S(o, "DriverVersion"), D(o, "DriverDate"),
                vram.TryGetValue(S(o, "Name"), out var v) ? v : null))
            .ToList();
        // shortcut: nvidia-smi reports the first NVIDIA GPU; fine for single-GPU gaming PCs, upgrade to NVML for multi-GPU.
        if (gpus.Any(g => g.Vendor.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase)))
        {
            var rebar = ReadNvidiaResizableBar();
            gpus = [.. gpus.Select(g => g.Vendor.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) ? g with { ResizableBar = rebar } : g)];
        }
        return gpus;
    }

    /// <summary>Win32_VideoController.AdapterRAM caps at 4 GB; the display class key has the real 64-bit size.</summary>
    private static Dictionary<string, long> ReadVramByAdapterName()
    {
        var map = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        using var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
        if (cls is null) return map;
        foreach (var sub in cls.GetSubKeyNames().Where(n => n.All(char.IsDigit)))
        {
            try
            {
                using var k = cls.OpenSubKey(sub);
                if (k?.GetValue("DriverDesc") is not string desc) continue;
                var size = k.GetValue("HardwareInformation.qwMemorySize") switch
                {
                    long l => l,
                    byte[] b when b.Length >= 8 => BitConverter.ToInt64(b),
                    _ => 0L,
                };
                if (size > 0) map[desc] = size;
            }
            catch (System.Security.SecurityException) { /* some adapter keys are admin-only */ }
        }
        return map;
    }

    private static BoardInfo? ReadBoard()
    {
        var b = Query("SELECT Manufacturer, Product FROM Win32_BaseBoard").FirstOrDefault();
        var bios = Query("SELECT Manufacturer, SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS").FirstOrDefault();
        if (b is null && bios is null) return null;
        return new BoardInfo(b is null ? "" : S(b, "Manufacturer"), b is null ? "" : S(b, "Product"),
            bios is null ? "" : S(bios, "Manufacturer"), bios is null ? "" : S(bios, "SMBIOSBIOSVersion"), bios is null ? null : D(bios, "ReleaseDate"));
    }

    private static List<MemoryModule> ReadMemory() =>
        [.. Query("SELECT BankLabel, DeviceLocator, Capacity, Speed, ConfiguredClockSpeed, Manufacturer, PartNumber, SMBIOSMemoryType FROM Win32_PhysicalMemory")
            .Select(o => new MemoryModule($"{S(o, "BankLabel")} {S(o, "DeviceLocator")}".Trim(), Convert.ToInt64(o["Capacity"] ?? 0L),
                I(o, "Speed"), I(o, "ConfiguredClockSpeed"), S(o, "Manufacturer"), S(o, "PartNumber"), I(o, "SMBIOSMemoryType")))];

    private (List<DiskInfo>, bool needsAdmin) ReadDisks()
    {
        var needsAdmin = false;
        var disks = new List<DiskInfo>();
        using var searcher = new ManagementObjectSearcher(@"root\Microsoft\Windows\Storage", "SELECT * FROM MSFT_PhysicalDisk");
        foreach (ManagementObject o in searcher.Get())
        {
            int? temp = null, wear = null, hours = null;
            try
            {
                foreach (var c in o.GetRelated("MSFT_StorageReliabilityCounter"))
                {
                    temp = NullIfZero(c["Temperature"]);
                    wear = c["Wear"] is null ? null : Convert.ToInt32(c["Wear"]);
                    hours = NullIfZero(c["PowerOnHours"]);
                }
            }
            catch (ManagementException ex) when (ex.ErrorCode == ManagementStatus.AccessDenied) { needsAdmin = true; }
            catch (ManagementException ex) { log.LogDebug(ex, "No reliability counters for {Disk}", S(o, "FriendlyName")); }
            // Without admin the query usually returns nothing instead of failing.
            if (temp is null && wear is null && hours is null && !Execution.Elevation.IsElevated) needsAdmin = true;

            disks.Add(new DiskInfo(S(o, "FriendlyName"),
                I(o, "MediaType") switch { 3 => "HDD", 4 => "SSD", 5 => "SCM", _ => "Desconhecido" },
                I(o, "BusType") switch { 7 => "USB", 8 => "RAID", 10 => "SAS", 11 => "SATA", 17 => "NVMe", _ => "Outro" },
                Convert.ToInt64(o["Size"] ?? 0L),
                I(o, "HealthStatus") switch { 0 => "Saudável", 1 => "Atenção", 2 => "Crítico", _ => "Desconhecido" },
                temp, wear, hours));
        }
        return (disks, needsAdmin);

        static int? NullIfZero(object? v) => v is null || Convert.ToInt64(v) == 0 ? null : Convert.ToInt32(v);
    }

    private static WindowsInfo? ReadWindows()
    {
        using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        if (k is null) return null;
        var build = int.TryParse(k.GetValue("CurrentBuild") as string, out var b) ? b : Environment.OSVersion.Version.Build;
        var edition = k.GetValue("EditionID") as string ?? "";
        // ProductName still says "Windows 10" on Windows 11, so the name comes from the build number.
        return new WindowsInfo(build >= 22000 ? "Windows 11" : "Windows 10", edition == "Professional" ? "Pro" : edition,
            k.GetValue("DisplayVersion") as string ?? "", build, k.GetValue("UBR") is int ubr ? ubr : 0);
    }

    private static List<NetAdapterInfo> ReadNetwork() =>
        [.. NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
            // Filter-driver bindings show up as "<NIC>-WFP ... Filter-0000"; they are not adapters.
            .Where(n => !FilterBinding().IsMatch(n.Description) && !n.Description.StartsWith("Microsoft Kernel Debug"))
            .Select(n => new NetAdapterInfo(n.Name, n.Description, n.NetworkInterfaceType switch
                {
                    NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT => "Ethernet",
                    NetworkInterfaceType.Wireless80211 => "Wi-Fi",
                    var t => t.ToString(),
                }, n.OperationalStatus == OperationalStatus.Up ? n.Speed : 0, n.OperationalStatus == OperationalStatus.Up))
            .OrderByDescending(n => n.IsUp)];

    private static List<DriverInfo> ReadDrivers() =>
        [.. Query("SELECT DeviceName, DeviceClass, DriverVersion, DriverDate, DriverProviderName FROM Win32_PnPSignedDriver " +
                  "WHERE DeviceClass='DISPLAY' OR DeviceClass='NET' OR DeviceClass='MEDIA' OR DeviceClass='SCSIADAPTER' OR DeviceClass='HDC'")
            .Where(o => o["DeviceName"] is string n && !n.StartsWith("WAN Miniport") && !n.StartsWith("Microsoft Kernel Debug"))
            .Select(o => new DriverInfo(S(o, "DeviceName"), S(o, "DeviceClass") switch
                {
                    "DISPLAY" => "Vídeo", "NET" => "Rede", "MEDIA" => "Áudio", _ => "Armazenamento",
                }, S(o, "DriverVersion"), D(o, "DriverDate"), S(o, "DriverProviderName")))
            .OrderBy(d => d.Class).ThenBy(d => d.Device)];
}
