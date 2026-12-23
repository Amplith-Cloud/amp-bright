using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace AmplithianControl.Native;

/// <summary>
/// The ASUS System Control Interface (ATKACPI driver, ACPI\ASUS2018), reached through \\.\ATKACPI.
/// DSTS reads a device id, DEVS writes it. A read returns 0x0001xxxx when the device is present
/// (low 16 bits are the value) and 0x80000000 when this model does not support it.
/// Device ids are the ones in common use for ROG laptops (as in the open asus-wmi and G-Helper work),
/// probed on the SCAR 18 G835LXG on 2026-12-19.
/// </summary>
public sealed class AtkAcpi : IDisposable
{
    public const uint PerformanceMode = 0x00120075; // 0 balanced, 1 turbo, 2 silent
    public const uint GpuEco = 0x00090020;          // 1 = dGPU off (Eco)
    public const uint GpuMux = 0x00090016;          // 0 = dGPU direct (Ultimate), 1 = hybrid; takes effect after restart
    public const uint BatteryLimit = 0x00120057;    // write only on this model
    public const uint PanelOverdrive = 0x00050019;
    public const uint MiniLed = 0x0005002E;         // 0..2 on this model
    public const uint CpuFan = 0x00110013;          // x100 rpm
    public const uint GpuFan = 0x00110014;
    public const uint MidFan = 0x00110031;
    public const uint TempCpu = 0x00120094;         // deg C
    public const uint TempGpu = 0x00120097;
    public const uint BootSound = 0x00130022;

    const uint DSTS = 0x53545344, DEVS = 0x53564544, IOCTL = 0x0022240C;
    const int Unsupported = int.MinValue; // 0x80000000

    readonly SafeFileHandle _h;
    public bool IsOpen => !_h.IsInvalid;

    public AtkAcpi()
    {
        _h = CreateFile(@"\\.\ATKACPI", 0xC0000000, 3, IntPtr.Zero, 3, 0x80, IntPtr.Zero);
    }

    byte[]? Call(uint method, uint id, uint? value)
    {
        if (!IsOpen) return null;
        var args = new byte[8];
        BitConverter.GetBytes(id).CopyTo(args, 0);
        if (value.HasValue) BitConverter.GetBytes(value.Value).CopyTo(args, 4);
        var buf = new byte[8 + args.Length];
        BitConverter.GetBytes(method).CopyTo(buf, 0);
        BitConverter.GetBytes((uint)args.Length).CopyTo(buf, 4);
        args.CopyTo(buf, 8);
        var o = new byte[16];
        lock (this)
            return DeviceIoControl(_h, IOCTL, buf, (uint)buf.Length, o, (uint)o.Length, out _, IntPtr.Zero) ? o : null;
    }

    /// <summary>The value (low 16 bits), or null when the call failed or this model lacks the device.</summary>
    public int? Get(uint id)
    {
        var o = Call(DSTS, id, null);
        if (o == null) return null;
        int raw = BitConverter.ToInt32(o, 0);
        if (raw == Unsupported || (raw & 0x00010000) == 0) return null;
        return raw & 0xFFFF;
    }

    /// <summary>True when the firmware accepted the write (it answers 1).</summary>
    public bool Set(uint id, int value)
    {
        var o = Call(DEVS, id, (uint)value);
        return o != null && BitConverter.ToInt32(o, 0) == 1;
    }

    public void Dispose() => _h.Dispose();

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern SafeFileHandle CreateFile(string n, uint a, uint s, IntPtr sa, uint c, uint f, IntPtr t);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool DeviceIoControl(SafeFileHandle h, uint code, byte[] inb, uint inl, byte[] outb, uint outl, out uint ret, IntPtr ov);
}
