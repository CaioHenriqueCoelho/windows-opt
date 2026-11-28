using System.Runtime.InteropServices;

namespace GSM.Core.Hardware;

/// <summary>Monitors via EnumDisplayDevices/EnumDisplaySettings: current mode and the highest refresh rate at that resolution.</summary>
internal static class DisplayNative
{
    private const int EnumCurrentSettings = -1;
    private const int AttachedToDesktop = 0x1;
    private const int PrimaryDevice = 0x4;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DISPLAY_DEVICE
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public int StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
        public int dmFields;
        public int dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
        public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public short dmLogPixels;
        public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
        public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplayDevices(string? lpDevice, int iDevNum, ref DISPLAY_DEVICE lpDisplayDevice, int dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettings(string lpszDeviceName, int iModeNum, ref DEVMODE lpDevMode);

    public static List<DisplayInfo> GetDisplays()
    {
        var result = new List<DisplayInfo>();
        var adapter = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
        for (var i = 0; EnumDisplayDevices(null, i, ref adapter, 0); i++, adapter.cb = Marshal.SizeOf<DISPLAY_DEVICE>())
        {
            if ((adapter.StateFlags & AttachedToDesktop) == 0) continue;
            var cur = NewMode();
            if (!EnumDisplaySettings(adapter.DeviceName, EnumCurrentSettings, ref cur)) continue;

            var max = cur.dmDisplayFrequency;
            var mode = NewMode();
            for (var m = 0; EnumDisplaySettings(adapter.DeviceName, m, ref mode); m++, mode = NewMode())
                if (mode.dmPelsWidth == cur.dmPelsWidth && mode.dmPelsHeight == cur.dmPelsHeight)
                    max = Math.Max(max, mode.dmDisplayFrequency);

            var monitor = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
            var monitorName = EnumDisplayDevices(adapter.DeviceName, 0, ref monitor, 0) ? monitor.DeviceString : "Monitor";

            result.Add(new DisplayInfo(adapter.DeviceName.Replace(@"\\.\", ""), monitorName, adapter.DeviceString,
                cur.dmPelsWidth, cur.dmPelsHeight, cur.dmDisplayFrequency, max, (adapter.StateFlags & PrimaryDevice) != 0));
        }
        return result;
    }

    private static DEVMODE NewMode() => new() { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
}
