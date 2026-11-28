namespace GSM.Core.Hardware;

public sealed record CpuInfo(string Name, string Manufacturer, int Cores, int Threads, int MaxClockMhz);
/// <summary><paramref name="ResizableBar"/>: null when unknown (only NVIDIA can be checked, via nvidia-smi).</summary>
public sealed record GpuInfo(string Name, string Vendor, string DriverVersion, DateTime? DriverDate, long? VramBytes, bool? ResizableBar = null);
public sealed record BoardInfo(string Manufacturer, string Product, string BiosVendor, string BiosVersion, DateTime? BiosDate);
/// <summary>SmbiosType: 26 = DDR4, 34 = DDR5 (SMBIOS spec).</summary>
public sealed record MemoryModule(string Slot, long CapacityBytes, int RatedMts, int ConfiguredMts, string Manufacturer, string PartNumber, int SmbiosType);
public sealed record DiskInfo(string Name, string MediaType, string BusType, long SizeBytes, string Health,
    int? TemperatureC = null, int? WearPercent = null, int? PowerOnHours = null);
public sealed record WindowsInfo(string Name, string Edition, string DisplayVersion, int Build, int Ubr)
{
    public bool IsWindows11 => Build >= 22000;
}
public sealed record DisplayInfo(string Device, string Monitor, string Adapter, int Width, int Height, int CurrentHz, int MaxHz, bool IsPrimary);
public sealed record NetAdapterInfo(string Name, string Description, string Type, long SpeedBps, bool IsUp);
public sealed record DriverInfo(string Device, string Class, string Version, DateTime? Date, string Provider);

/// <summary>Everything detected at one moment. A section that failed is empty and explained in <see cref="Errors"/>.</summary>
public sealed class SystemSnapshot
{
    public CpuInfo? Cpu { get; init; }
    public IReadOnlyList<GpuInfo> Gpus { get; init; } = [];
    public BoardInfo? Board { get; init; }
    public IReadOnlyList<MemoryModule> Memory { get; init; } = [];
    public IReadOnlyList<DiskInfo> Disks { get; init; } = [];
    public WindowsInfo? Windows { get; init; }
    public IReadOnlyList<DisplayInfo> Displays { get; init; } = [];
    public IReadOnlyList<NetAdapterInfo> Network { get; init; } = [];
    public IReadOnlyList<DriverInfo> Drivers { get; init; } = [];
    public long SystemDriveFreeBytes { get; init; }
    public long SystemDriveTotalBytes { get; init; }
    public bool DiskCountersNeedAdmin { get; init; }
    public DateTime CollectedAt { get; init; } = DateTime.Now;
    public IReadOnlyList<string> Errors { get; init; } = [];

    public long TotalMemoryBytes => Memory.Sum(m => m.CapacityBytes);
}
