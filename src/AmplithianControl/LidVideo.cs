using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace AmplithianControl;

/// <summary>
/// Video frames through Windows Media Foundation's source reader (part of Windows: MP4/H.264,
/// HEVC, WMV, AVI and whatever codecs are installed). Frames come out as RGB32, are turned grey and
/// reduced to at most 192 px, as AniMe Studio did in the browser.
/// </summary>
static class LidVideo
{
    public const int MaxFrames = 600;
    static readonly string[] Exts = { ".mp4", ".m4v", ".mov", ".webm", ".mkv", ".avi", ".wmv", ".3gp", ".ts", ".mts" };
    public static bool IsVideo(string path) => Exts.Contains(Path.GetExtension(path).ToLowerInvariant());

    /// <summary>Length in seconds (0 if the file does not say).</summary>
    public static double Duration(string path)
    {
        Startup();
        var r = Open(path);
        try { return DurationOf(r); }
        finally { Marshal.ReleaseComObject(r); }
    }

    /// <summary>
    /// Frames from start for len seconds at fps (at most 600). progress gets (done, total).
    /// Runs on any thread; cancel stops it early.
    /// </summary>
    public static LidSource Read(string path, double start, double len, int fps, Action<int, int>? progress, CancellationToken cancel)
    {
        Startup();
        var reader = Open(path);
        try
        {
            var vtype = Mf.CreateMediaType();
            vtype.SetGUID(Mf.MT_MAJOR_TYPE, Mf.MediaType_Video);
            vtype.SetGUID(Mf.MT_SUBTYPE, Mf.VideoFormat_RGB32);
            reader.SetStreamSelection(Mf.ALL_STREAMS, false);
            reader.SetStreamSelection(Mf.FIRST_VIDEO_STREAM, true);
            reader.SetCurrentMediaType(Mf.FIRST_VIDEO_STREAM, IntPtr.Zero, vtype);
            Marshal.ReleaseComObject(vtype);
            var (w, h, stride, x0, y0) = FrameSize(reader);
            if (w <= 0 || h <= 0) throw new InvalidDataException("This file has no picture track");

            double dur = DurationOf(reader);
            if (dur > 0) { start = Math.Clamp(start, 0, Math.Max(0, dur - 0.05)); len = Math.Clamp(len, 0.05, Math.Max(0.05, dur - start)); }
            int n = Math.Clamp((int)Math.Round(len * fps), 1, MaxFrames);
            if (start > 0) Seek(reader, start);

            double sc = Math.Min(1, 192.0 / Math.Max(w, h));
            int tw = Math.Max(1, (int)Math.Round(w * sc)), th = Math.Max(1, (int)Math.Round(h * sc));
            var frames = new List<Bitmap>(n);
            int want = 0;
            while (want < n && !cancel.IsCancellationRequested)
            {
                reader.ReadSample(Mf.FIRST_VIDEO_STREAM, 0, out _, out int flags, out long ts, out var sample);
                if ((flags & Mf.F_CURRENTMEDIATYPECHANGED) != 0) (w, h, stride, x0, y0) = FrameSize(reader);
                if (sample == null)
                {
                    if ((flags & Mf.F_ENDOFSTREAM) != 0) break;
                    continue;
                }
                try
                {
                    double t = ts / 1e7;
                    // A frame stands for every wanted time it reaches; the clip is sampled, not every frame read kept.
                    if (t + 0.5 / fps < start + want / (double)fps) continue;
                    var bmp = Grab(sample, w, h, stride, x0, y0, tw, th);
                    bool used = false;
                    do { frames.Add(used ? (Bitmap)bmp.Clone() : bmp); used = true; want++; }
                    while (want < n && t + 0.5 / fps >= start + want / (double)fps);
                    progress?.Invoke(want, n);
                }
                finally { Marshal.ReleaseComObject(sample); }
            }
            if (frames.Count == 0) throw new InvalidDataException("No pictures could be read from this video");
            return new LidSource { Frames = frames, Width = w, Height = h, Fps = fps, Total = frames.Count, Name = Path.GetFileNameWithoutExtension(path), IsVideo = true };
        }
        finally { Marshal.ReleaseComObject(reader); }
    }

    static unsafe Bitmap Grab(Mf.IMFSample sample, int w, int h, int stride, int x0, int y0, int tw, int th)
    {
        sample.ConvertToContiguousBuffer(out var buf);
        try
        {
            IntPtr scan0; int pitch; bool twoD = false;
            if (buf is Mf.IMF2DBuffer b2 && b2.Lock2D(out scan0, out pitch) == 0) twoD = true;
            else { buf.Lock(out scan0, out _, out _); pitch = stride != 0 ? stride : (x0 + w) * 4; if (pitch < 0) scan0 += (y0 + h - 1) * -pitch; }
            scan0 += y0 * pitch + x0 * 4;
            try
            {
                var o = new Bitmap(tw, th, PixelFormat.Format32bppArgb);
                var d = o.LockBits(new Rectangle(0, 0, tw, th), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                try
                {
                    // Box filter down to tw x th, grey by ITU-R 601.
                    for (int y = 0; y < th; y++)
                    {
                        int ya = y * h / th, yb = Math.Max(ya + 1, (y + 1) * h / th);
                        byte* row = (byte*)d.Scan0 + y * d.Stride;
                        for (int x = 0; x < tw; x++)
                        {
                            int xa = x * w / tw, xb = Math.Max(xa + 1, (x + 1) * w / tw);
                            long sum = 0; int cnt = 0;
                            for (int yy = ya; yy < yb; yy += Math.Max(1, (yb - ya) / 4))
                            {
                                byte* s = (byte*)scan0 + (long)yy * pitch;
                                for (int xx = xa; xx < xb; xx += Math.Max(1, (xb - xa) / 4)) { byte* p = s + xx * 4; sum += (p[2] * 299 + p[1] * 587 + p[0] * 114) / 1000; cnt++; }
                            }
                            byte l = (byte)(sum / Math.Max(1, cnt));
                            row[x * 4] = row[x * 4 + 1] = row[x * 4 + 2] = l; row[x * 4 + 3] = 255;
                        }
                    }
                }
                finally { o.UnlockBits(d); }
                return o;
            }
            finally { if (twoD) ((Mf.IMF2DBuffer)buf).Unlock2D(); else buf.Unlock(); }
        }
        finally { Marshal.ReleaseComObject(buf); }
    }

    /// <summary>The picture's size and where it starts in the decoded frame: H.264 pads to whole
    /// 16-pixel blocks (360 lines arrive as 368), and the display aperture says what to show.</summary>
    static (int w, int h, int stride, int x0, int y0) FrameSize(Mf.IMFSourceReader r)
    {
        r.GetCurrentMediaType(Mf.FIRST_VIDEO_STREAM, out var t);
        var area = Marshal.AllocHGlobal(16);
        try
        {
            t.GetUINT64(Mf.MT_FRAME_SIZE, out long fs);
            int w = (int)(fs >> 32), h = (int)(fs & 0xFFFFFFFF), x0 = 0, y0 = 0;
            int stride = t.GetUINT32(Mf.MT_DEFAULT_STRIDE, out int st) == 0 ? st : 0;
            foreach (var key in new[] { Mf.MT_MINIMUM_DISPLAY_APERTURE, Mf.MT_GEOMETRIC_APERTURE })
            {
                if (t.GetBlob(key, area, 16, out int used) != 0 || used < 16) continue;
                int ax = Marshal.ReadInt16(area, 2), ay = Marshal.ReadInt16(area, 6), cx = Marshal.ReadInt32(area, 8), cy = Marshal.ReadInt32(area, 12);
                if (cx > 0 && cy > 0 && ax >= 0 && ay >= 0 && ax + cx <= w && ay + cy <= h) { x0 = ax; y0 = ay; w = cx; h = cy; break; }
            }
            return (w, h, stride, x0, y0);
        }
        finally { Marshal.FreeHGlobal(area); Marshal.ReleaseComObject(t); }
    }

    static unsafe double DurationOf(Mf.IMFSourceReader r)
    {
        var pv = Marshal.AllocHGlobal(24);
        try
        {
            new Span<byte>((void*)pv, 24).Clear();
            var g = Mf.PD_DURATION;
            if (r.GetPresentationAttribute(Mf.MEDIASOURCE, ref g, pv) != 0) return 0;
            return Marshal.ReadInt64(pv, 8) / 1e7;
        }
        finally { Marshal.FreeHGlobal(pv); }
    }

    static void Seek(Mf.IMFSourceReader r, double seconds)
    {
        var pv = Marshal.AllocHGlobal(24);
        try
        {
            unsafe { new Span<byte>((void*)pv, 24).Clear(); }
            Marshal.WriteInt16(pv, 0, 20); // VT_I8, 100 ns units
            Marshal.WriteInt64(pv, 8, (long)(seconds * 1e7));
            var none = Guid.Empty;
            r.SetCurrentPosition(ref none, pv);
        }
        finally { Marshal.FreeHGlobal(pv); }
    }

    static Mf.IMFSourceReader Open(string path)
    {
        Mf.MFCreateAttributes(out var attr, 2);
        attr.SetUINT32(Mf.SOURCE_READER_ENABLE_VIDEO_PROCESSING, 1); // decoder output converted to RGB32
        int hr = Mf.MFCreateSourceReaderFromURL(path, attr, out var reader);
        Marshal.ReleaseComObject(attr);
        if (hr != 0 || reader == null) throw new InvalidDataException($"Windows can't open this video (0x{hr:X8}). MP4 (H.264) and WMV always work.");
        return reader;
    }

    static bool _started;
    static void Startup()
    {
        if (_started) return;
        Marshal.ThrowExceptionForHR(Mf.MFStartup(0x00020070, 0));
        _started = true;
    }
}

/// <summary>The few Media Foundation interfaces the reader needs (vtable order matters; unused slots are placeholders).</summary>
static class Mf
{
    public const int FIRST_VIDEO_STREAM = unchecked((int)0xFFFFFFFC), ALL_STREAMS = unchecked((int)0xFFFFFFFE), MEDIASOURCE = unchecked((int)0xFFFFFFFF);
    public const int F_ENDOFSTREAM = 0x2, F_CURRENTMEDIATYPECHANGED = 0x20;
    public static readonly Guid MT_MAJOR_TYPE = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    public static readonly Guid MT_SUBTYPE = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    public static readonly Guid MT_FRAME_SIZE = new("1652c33d-d6b2-4012-b834-72030849a37d");
    public static readonly Guid MT_MINIMUM_DISPLAY_APERTURE = new("d7388766-18fe-48c6-a177-ee894867c8c4");
    public static readonly Guid MT_GEOMETRIC_APERTURE = new("66758743-7e5f-400d-980a-aa8596c85696");
    public static readonly Guid MT_DEFAULT_STRIDE = new("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");
    public static readonly Guid PD_DURATION = new("6c990d33-bb8e-477a-8598-0d5d96fcd88a");
    public static readonly Guid SOURCE_READER_ENABLE_VIDEO_PROCESSING = new("fb394f3d-ccf1-42ee-bbb3-f9b845d5681d");
    public static readonly Guid MediaType_Video = new("73646976-0000-0010-8000-00AA00389B71");
    public static readonly Guid VideoFormat_RGB32 = new("00000016-0000-0010-8000-00AA00389B71");

    [DllImport("mfplat.dll")] public static extern int MFStartup(int version, int flags);
    [DllImport("mfplat.dll")] public static extern int MFCreateAttributes(out IMFAttributes attr, int size);
    [DllImport("mfplat.dll")] static extern int MFCreateMediaType(out IMFMediaType t);
    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)] public static extern int MFCreateSourceReaderFromURL(string url, IMFAttributes attr, out IMFSourceReader reader);

    public static IMFMediaType CreateMediaType() { Marshal.ThrowExceptionForHR(MFCreateMediaType(out var t)); return t; }

    [ComImport, Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IMFAttributes
    {
        void GetItem(); void GetItemType(); void CompareItem(); void Compare();
        [PreserveSig] int GetUINT32(in Guid key, out int v);
        [PreserveSig] int GetUINT64(in Guid key, out long v);
        void GetDouble(); void GetGUID(); void GetStringLength(); void GetString(); void GetAllocatedString();
        void GetBlobSize(); void GetBlob(); void GetAllocatedBlob(); void GetUnknown(); void SetItem(); void DeleteItem(); void DeleteAllItems();
        void SetUINT32(in Guid key, int v);
        void SetUINT64(in Guid key, long v);
        void SetDouble();
        void SetGUID(in Guid key, in Guid v);
        void SetString(); void SetBlob(); void SetUnknown(); void LockStore(); void UnlockStore(); void GetCount(); void GetItemByIndex(); void CopyAllItems();
    }

    [ComImport, Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IMFMediaType
    {
        void GetItem(); void GetItemType(); void CompareItem(); void Compare();
        [PreserveSig] int GetUINT32(in Guid key, out int v);
        [PreserveSig] int GetUINT64(in Guid key, out long v);
        void GetDouble(); void GetGUID(); void GetStringLength(); void GetString(); void GetAllocatedString();
        void GetBlobSize();
        [PreserveSig] int GetBlob(in Guid key, IntPtr buf, int size, out int used);
        void GetAllocatedBlob(); void GetUnknown(); void SetItem(); void DeleteItem(); void DeleteAllItems();
        void SetUINT32(in Guid key, int v);
        void SetUINT64(in Guid key, long v);
        void SetDouble();
        void SetGUID(in Guid key, in Guid v);
        void SetString(); void SetBlob(); void SetUnknown(); void LockStore(); void UnlockStore(); void GetCount(); void GetItemByIndex(); void CopyAllItems();
        void GetMajorType(); void IsCompressedFormat(); void IsEqual(); void GetRepresentation(); void FreeRepresentation();
    }

    [ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IMFSample
    {
        void GetItem(); void GetItemType(); void CompareItem(); void Compare(); void GetUINT32(); void GetUINT64();
        void GetDouble(); void GetGUID(); void GetStringLength(); void GetString(); void GetAllocatedString();
        void GetBlobSize(); void GetBlob(); void GetAllocatedBlob(); void GetUnknown(); void SetItem(); void DeleteItem(); void DeleteAllItems();
        void SetUINT32(); void SetUINT64(); void SetDouble(); void SetGUID();
        void SetString(); void SetBlob(); void SetUnknown(); void LockStore(); void UnlockStore(); void GetCount(); void GetItemByIndex(); void CopyAllItems();
        void GetSampleFlags(); void SetSampleFlags(); void GetSampleTime(); void SetSampleTime(); void GetSampleDuration(); void SetSampleDuration();
        void GetBufferCount(); void GetBufferByIndex();
        void ConvertToContiguousBuffer(out IMFMediaBuffer buffer);
    }

    [ComImport, Guid("045FA593-8799-42b8-BC8D-8968C6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IMFMediaBuffer
    {
        void Lock(out IntPtr buf, out int max, out int cur);
        void Unlock();
    }

    [ComImport, Guid("7DC9D5F9-9ED9-44ec-9BBF-0600BB589FBB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IMF2DBuffer
    {
        [PreserveSig] int Lock2D(out IntPtr scan0, out int pitch);
        void Unlock2D();
    }

    [ComImport, Guid("70ae66f2-c809-4e4f-8915-bdcb406b7993"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IMFSourceReader
    {
        void GetStreamSelection(int stream, [MarshalAs(UnmanagedType.Bool)] out bool selected);
        void SetStreamSelection(int stream, [MarshalAs(UnmanagedType.Bool)] bool selected);
        void GetNativeMediaType(int stream, int index, out IMFMediaType t);
        void GetCurrentMediaType(int stream, out IMFMediaType t);
        void SetCurrentMediaType(int stream, IntPtr reserved, IMFMediaType t);
        void SetCurrentPosition(ref Guid format, IntPtr position);
        void ReadSample(int stream, int control, out int actual, out int flags, out long timestamp, out IMFSample? sample);
        void Flush(int stream);
        void GetServiceForStream();
        [PreserveSig] int GetPresentationAttribute(int stream, ref Guid attr, IntPtr value);
    }
}
