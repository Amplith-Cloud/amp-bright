using System.Runtime.InteropServices;

namespace AmplithianControl.Native;

/// <summary>The primary display's refresh rates at its current resolution, and changing them.</summary>
public static class Display
{
    public static (string device, int current, List<int> rates)? Primary()
    {
        var dd = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
        for (uint i = 0; EnumDisplayDevices(null, i, ref dd, 0); i++)
        {
            if ((dd.StateFlags & 0x4) != 0) // PRIMARY_DEVICE
            {
                var cur = NewMode();
                if (!EnumDisplaySettings(dd.DeviceName, -1, ref cur)) return null; // ENUM_CURRENT_SETTINGS
                var rates = new SortedSet<int>();
                var m = NewMode();
                for (int n = 0; EnumDisplaySettings(dd.DeviceName, n, ref m); n++)
                    if (m.dmPelsWidth == cur.dmPelsWidth && m.dmPelsHeight == cur.dmPelsHeight && m.dmBitsPerPel == cur.dmBitsPerPel)
                        rates.Add(m.dmDisplayFrequency);
                return (dd.DeviceName, cur.dmDisplayFrequency, rates.ToList());
            }
            dd.cb = Marshal.SizeOf<DISPLAY_DEVICE>();
        }
        return null;
    }

    public static bool SetRefresh(string device, int hz)
    {
        var m = NewMode();
        if (!EnumDisplaySettings(device, -1, ref m)) return false;
        m.dmDisplayFrequency = hz;
        m.dmFields = 0x400000; // DM_DISPLAYFREQUENCY
        return ChangeDisplaySettingsEx(device, ref m, IntPtr.Zero, 0x1, IntPtr.Zero) == 0; // CDS_UPDATEREGISTRY
    }

    static DEVMODE NewMode() => new() { dmSize = (short)Marshal.SizeOf<DEVMODE>() };

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DISPLAY_DEVICE
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public int StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DEVMODE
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

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplayDevices(string? dev, uint i, ref DISPLAY_DEVICE dd, uint f);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettings(string dev, int mode, ref DEVMODE dm);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsEx(string dev, ref DEVMODE dm, IntPtr hwnd, uint f, IntPtr p);
}
