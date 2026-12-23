using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace AmplithianControl.Native;

/// <summary>Finds HID collections by vendor, product and usage page, and writes feature reports.</summary>
public static class Hid
{
    /// <param name="FeatureReportId">The collection's feature report id: a report with another id is refused.</param>
    public sealed record Device(string Path, ushort UsagePage, ushort Usage, int FeatureLength, byte FeatureReportId);

    /// <param name="usagePage">Only collections with this usage page; null for every collection of the device.</param>
    public static List<Device> Find(ushort vid, ushort pid, ushort? usagePage)
    {
        var list = new List<Device>();
        HidD_GetHidGuid(out var guid);
        var set = SetupDiGetClassDevs(ref guid, IntPtr.Zero, IntPtr.Zero, 0x12); // PRESENT | DEVICEINTERFACE
        if (set == new IntPtr(-1)) return list;
        try
        {
            var ifd = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
            string want = $"vid_{vid:x4}&pid_{pid:x4}";
            for (uint i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, i, ref ifd); i++)
            {
                SetupDiGetDeviceInterfaceDetail(set, ref ifd, IntPtr.Zero, 0, out int need, IntPtr.Zero);
                var buf = Marshal.AllocHGlobal(need);
                try
                {
                    Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                    if (!SetupDiGetDeviceInterfaceDetail(set, ref ifd, buf, need, out _, IntPtr.Zero)) continue;
                    string path = Marshal.PtrToStringUni(buf + 4) ?? "";
                    if (!path.Contains(want, StringComparison.OrdinalIgnoreCase)) continue;
                    var caps = Caps(path);
                    if (caps != null && (usagePage == null || caps.UsagePage == usagePage)) list.Add(caps);
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
        return list;
    }

    static Device? Caps(string path)
    {
        using var h = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (h.IsInvalid || !HidD_GetPreparsedData(h, out var p)) return null;
        try
        {
            var c = new byte[64];
            HidP_GetCaps(p, c);
            // Feature report id: from the first feature value or button cap (HIDP_*_CAPS are 72 bytes, ReportID at offset 2).
            byte id = 0;
            ushort nv = BitConverter.ToUInt16(c, 60), nb = BitConverter.ToUInt16(c, 58);
            if (nv > 0) { var v = new byte[72 * nv]; if (HidP_GetValueCaps(2, v, ref nv, p) == HIDP_STATUS_SUCCESS) id = v[2]; }
            else if (nb > 0) { var b = new byte[72 * nb]; if (HidP_GetButtonCaps(2, b, ref nb, p) == HIDP_STATUS_SUCCESS) id = b[2]; }
            return new Device(path, BitConverter.ToUInt16(c, 2), BitConverter.ToUInt16(c, 0), BitConverter.ToUInt16(c, 8), id);
        }
        finally { HidD_FreePreparsedData(p); }
    }

    /// <summary>Sends one feature report, padded to the collection's feature length. First byte is the report id.</summary>
    public static bool SetFeature(Device d, byte[] report)
    {
        using var h = CreateFile(d.Path, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (h.IsInvalid) return false;
        var buf = new byte[Math.Max(d.FeatureLength, report.Length)];
        report.CopyTo(buf, 0);
        return HidD_SetFeature(h, buf, buf.Length);
    }

    /// <summary>A collection held open for many reports in a row (animation): no open per report.</summary>
    public sealed class Writer : IDisposable
    {
        readonly Device _d;
        readonly SafeFileHandle _h;
        readonly byte[] _buf;
        Writer(Device d, SafeFileHandle h) { _d = d; _h = h; _buf = new byte[d.FeatureLength]; }

        public static Writer? Open(Device d)
        {
            var h = CreateFile(d.Path, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (h.IsInvalid) { h.Dispose(); return null; }
            return new Writer(d, h);
        }

        public bool Send(byte[] report)
        {
            Array.Clear(_buf);
            Array.Copy(report, _buf, Math.Min(report.Length, _buf.Length));
            return HidD_SetFeature(_h, _buf, _buf.Length);
        }

        public void Dispose() => _h.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    struct SP_DEVICE_INTERFACE_DATA { public int cbSize; public Guid InterfaceClassGuid; public int Flags; public IntPtr Reserved; }

    [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
    [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr p);
    [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr p);
    [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr p, byte[] caps);
    [DllImport("hid.dll")] static extern int HidP_GetValueCaps(int type, byte[] caps, ref ushort len, IntPtr p);
    [DllImport("hid.dll")] static extern int HidP_GetButtonCaps(int type, byte[] caps, ref ushort len, IntPtr p);
    const int HIDP_STATUS_SUCCESS = 0x00110000;
    [DllImport("hid.dll", SetLastError = true)] static extern bool HidD_SetFeature(SafeFileHandle h, byte[] b, int len);
    [DllImport("setupapi.dll", SetLastError = true)] static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr w, int f);
    [DllImport("setupapi.dll", SetLastError = true)] static extern bool SetupDiEnumDeviceInterfaces(IntPtr s, IntPtr d, ref Guid g, uint i, ref SP_DEVICE_INTERFACE_DATA ifd);
    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr s, ref SP_DEVICE_INTERFACE_DATA ifd, IntPtr detail, int size, out int need, IntPtr info);
    [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr s);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern SafeFileHandle CreateFile(string n, uint a, uint s, IntPtr sa, uint c, uint f, IntPtr t);
}
