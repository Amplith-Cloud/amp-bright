using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using static AmplithianControl.LidGeometry;

namespace AmplithianControl;

/// <summary>
/// The GIFs AniMe Studio wrote next to each project, for Armoury Crate and other tools:
///   Name_STRIX.gif  680 x 340, one 10 x 10 block per LED cell (ASUS's online pixel editor layout)
///   Name_NB.gif     68 x 49, the slash unrolled on rows 33..47 (the stock animations' layout)
///   preview.gif     a picture of the lid, every LED a dot where it sits
/// All are looping, grayscale (one 256-grey global palette), full frames, disposal "leave in place".
/// </summary>
static class LidGif
{
    /// <summary>Frame delay as AniMe Studio rounds it: a whole number of hundredths, in ms.</summary>
    public static int DelayMs(int fps) => (int)Math.Round(1000.0 / Math.Clamp(fps, 1, 50) / 10) * 10;

    public static void WriteAll(string folder, string name, IReadOnlyList<byte[]> frames, int fps)
    {
        int delay = DelayMs(fps);
        foreach (var old in Directory.GetFiles(folder, "*.gif")) File.Delete(old);
        File.WriteAllBytes(Path.Combine(folder, name + "_STRIX.gif"), Encode(frames.Select(f => Scale(GridImage(f), Cols, Rows, 10)).ToList(), Cols * 10, Rows * 10, delay));
        File.WriteAllBytes(Path.Combine(folder, name + "_NB.gif"), Encode(frames.Select(NativeImage).ToList(), NativeW, NativeH, delay));
        File.WriteAllBytes(Path.Combine(folder, "preview.gif"), Encode(frames.Select(PreviewImage).ToList(), PvW, PvH, delay));
    }

    /// <summary>68 x 34, one pixel per LED cell.</summary>
    public static byte[] GridImage(byte[] v)
    {
        var px = new byte[Cols * Rows];
        for (int n = 0; n < N; n++) px[R[n] * Cols + C[n]] = v[n];
        return px;
    }

    /// <summary>68 x 49 in the stock "_NB.gif" layout.</summary>
    public static byte[] NativeImage(byte[] v)
    {
        var px = new byte[NativeW * NativeH];
        for (int n = 0; n < N; n++) px[(NativeY0 + K[n]) * NativeW + I[n]] = v[n];
        return px;
    }

    static byte[] Scale(byte[] px, int w, int h, int s)
    {
        var o = new byte[w * s * h * s];
        for (int y = 0; y < h * s; y++)
            for (int x = 0; x < w * s; x++) o[y * w * s + x] = px[(y / s) * w + x / s];
        return o;
    }

    const float PvU = 3.4f, PvV = PvU * 12.825f / 9.25f, PvPad = 7;
    public static readonly int PvW = (int)(67 * PvU + 2 * PvPad + 1), PvH = (int)(33.5f * PvV + 2 * PvPad + 1);

    /// <summary>The lid as a picture (drawn three times larger, then reduced, for smooth dots).</summary>
    public static byte[] PreviewImage(byte[] v)
    {
        const int s = 3;
        using var big = new Bitmap(PvW * s, PvH * s, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(big))
        {
            g.Clear(Color.FromArgb(10, 10, 10));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float rad = 1.35f * s;
            var brushes = new Dictionary<int, SolidBrush>();
            for (int n = 0; n < N; n++)
            {
                float x = (PvPad + C[n] * PvU) * s, y = (PvPad + (R[n] + 0.5f * (C[n] & 1)) * PvV) * s;
                int l = v[n] != 0 ? 34 + v[n] * 221 / 255 : 30;
                if (!brushes.TryGetValue(l, out var b)) brushes[l] = b = new SolidBrush(Color.FromArgb(l, l, l));
                g.FillEllipse(b, x - rad, y - rad, 2 * rad, 2 * rad);
            }
            foreach (var b in brushes.Values) b.Dispose();
        }
        using var small = new Bitmap(PvW, PvH, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(small))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(big, new Rectangle(0, 0, PvW, PvH));
        }
        return Gray(small);
    }

    /// <summary>The red channel of a 32-bit bitmap (the pictures here are grey).</summary>
    public static unsafe byte[] Gray(Bitmap b)
    {
        var d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var o = new byte[b.Width * b.Height];
            for (int y = 0; y < b.Height; y++)
            {
                byte* row = (byte*)d.Scan0 + y * d.Stride;
                for (int x = 0; x < b.Width; x++) o[y * b.Width + x] = row[x * 4 + 2];
            }
            return o;
        }
        finally { b.UnlockBits(d); }
    }

    // ------------------------------------------------------------------ GIF89a

    public static byte[] Encode(IReadOnlyList<byte[]> frames, int w, int h, int delayMs)
    {
        var o = new MemoryStream();
        void U16(int v) { o.WriteByte((byte)v); o.WriteByte((byte)(v >> 8)); }
        o.Write("GIF89a"u8);
        U16(w); U16(h);
        o.WriteByte(0xF7); o.WriteByte(0); o.WriteByte(0);   // global table, 256 entries
        for (int g = 0; g < 256; g++) { o.WriteByte((byte)g); o.WriteByte((byte)g); o.WriteByte((byte)g); }
        o.Write(new byte[] { 0x21, 0xFF, 0x0B }); o.Write("NETSCAPE2.0"u8); o.Write(new byte[] { 0x03, 0x01, 0x00, 0x00, 0x00 });
        int cs = Math.Max(2, (int)Math.Round(delayMs / 10.0));
        foreach (var f in frames)
        {
            o.Write(new byte[] { 0x21, 0xF9, 0x04, 0x04 }); U16(cs); o.WriteByte(0); o.WriteByte(0);
            o.WriteByte(0x2C); U16(0); U16(0); U16(w); U16(h); o.WriteByte(0);
            Lzw(f, o);
        }
        o.WriteByte(0x3B);
        return o.ToArray();
    }

    static readonly object LzwGate = new();
    static int[]? _code, _stamp;
    static int _gen;

    /// <summary>LZW with 8-bit pixels, in 255-byte sub-blocks.</summary>
    static void Lzw(byte[] px, Stream o)
    {
        lock (LzwGate)
        {
            _code ??= new int[1 << 20]; _stamp ??= new int[1 << 20];
            const int clear = 256, eoi = 257;
            var block = new byte[256];
            int blen = 0, acc = 0, bits = 0, size = 9, next = 258;
            o.WriteByte(8);
            void Flush() { if (blen == 0) return; o.WriteByte((byte)blen); o.Write(block, 0, blen); blen = 0; }
            void Put(int code)
            {
                acc |= code << bits; bits += size;
                while (bits >= 8) { block[blen++] = (byte)acc; acc >>= 8; bits -= 8; if (blen == 255) Flush(); }
            }
            void Reset() { _gen++; if (_gen == int.MaxValue) { Array.Clear(_stamp!); _gen = 1; } size = 9; next = 258; }
            Reset();
            Put(clear);
            if (px.Length == 0) { Put(eoi); }
            else
            {
                int prefix = px[0];
                for (int p = 1; p < px.Length; p++)
                {
                    int c = px[p], key = prefix << 8 | c;
                    if (_stamp![key] == _gen) { prefix = _code![key]; continue; }
                    Put(prefix);
                    if (next < 4096)
                    {
                        _stamp[key] = _gen; _code![key] = next++;
                        if (next > 1 << size && size < 12) size++;
                    }
                    if (next == 4096) { Put(clear); Reset(); }
                    prefix = c;
                }
                Put(prefix);
                // The decoder adds an entry on reading that last code: match its width for the end code.
                if (next < 4096 && ++next > 1 << size && size < 12) size++;
                Put(eoi);
            }
            if (bits > 0) { block[blen++] = (byte)acc; if (blen == 255) Flush(); }
            Flush();
            o.WriteByte(0);
        }
    }
}
