using System.Runtime.InteropServices;
using System.Text;

namespace AmplithianControl.Native;

/// <summary>
/// The NVIDIA GPU's own readings, from NVML (nvml.dll, which the NVIDIA driver installs in
/// System32; it is what nvidia-smi reads). The ASUS firmware's GPU temperature reads 0 on
/// this laptop. NVML has no GPU voltage: NVIDIA keeps that to its private NvAPI.
/// Every call is guarded: no driver, no NVIDIA GPU, or a GPU switched off (Eco) gives null.
/// </summary>
public sealed class Nvml : IDisposable
{
    const string Dll = "nvml.dll";
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int nvmlInit_v2();
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int nvmlShutdown();
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int nvmlDeviceGetName(IntPtr device, byte[] name, uint length);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int nvmlDeviceGetTemperature(IntPtr device, int sensor, out uint celsius);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int nvmlDeviceGetPowerUsage(IntPtr device, out uint milliwatts);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int nvmlDeviceGetClockInfo(IntPtr device, int type, out uint mhz);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int nvmlDeviceGetUtilizationRates(IntPtr device, out Utilization util);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int nvmlDeviceGetMemoryInfo(IntPtr device, out Memory mem);

    [StructLayout(LayoutKind.Sequential)] struct Utilization { public uint Gpu, Memory; }
    [StructLayout(LayoutKind.Sequential)] struct Memory { public ulong Total, Free, Used; }

    const int ClockGraphics = 0, ClockMemory = 2, SensorGpu = 0;

    IntPtr _dev;
    bool _open;
    DateTime _retry = DateTime.MinValue;
    public string? Name { get; private set; }

    /// <summary>One set of readings; a field is null when the driver does not give it.</summary>
    public sealed record Reading(uint? TempC, double? PowerW, uint? ClockMHz, uint? MemClockMHz, uint? LoadPct, double? VramUsedGB, double? VramTotalGB);

    bool Open()
    {
        if (_open) return true;
        if (DateTime.UtcNow < _retry) return false; // failed lately: no driver, or the GPU is off
        try
        {
            if (nvmlInit_v2() != 0) { _retry = DateTime.UtcNow.AddSeconds(30); return false; }
            if (nvmlDeviceGetHandleByIndex_v2(0, out _dev) != 0) { nvmlShutdown(); _retry = DateTime.UtcNow.AddSeconds(30); return false; }
            var buf = new byte[96];
            if (nvmlDeviceGetName(_dev, buf, (uint)buf.Length) == 0) Name = Encoding.ASCII.GetString(buf).TrimEnd('\0');
            _open = true;
            return true;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            _retry = DateTime.MaxValue; // no NVIDIA driver on this machine
            return false;
        }
    }

    public Reading? Read()
    {
        if (!Open()) return null;
        uint? U(int rc, uint v) => rc == 0 ? v : null;
        var t = U(nvmlDeviceGetTemperature(_dev, SensorGpu, out var tc), tc);
        if (t is null) { Close(); _retry = DateTime.UtcNow.AddSeconds(30); return null; } // the GPU went away (Eco)
        var p = U(nvmlDeviceGetPowerUsage(_dev, out var mw), mw);
        var c = U(nvmlDeviceGetClockInfo(_dev, ClockGraphics, out var gc), gc);
        var m = U(nvmlDeviceGetClockInfo(_dev, ClockMemory, out var mc), mc);
        var l = nvmlDeviceGetUtilizationRates(_dev, out var u) == 0 ? u.Gpu : (uint?)null;
        double? used = null, total = null;
        if (nvmlDeviceGetMemoryInfo(_dev, out var mem) == 0) { used = mem.Used / 1073741824.0; total = mem.Total / 1073741824.0; }
        return new Reading(t, p / 1000.0, c, m, l, used, total);
    }

    /// <summary>Let go of the driver, so a hybrid (Standard) GPU can sleep.</summary>
    public void Close()
    {
        if (!_open) return;
        _open = false;
        try { nvmlShutdown(); } catch { }
    }

    public void Dispose() => Close();
}
