using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using static AmplithianControl.LidGeometry;

namespace AmplithianControl;

/// <summary>Pictures being fitted to the lid: grey frames (as 32-bit bitmaps, so GDI+ can scale them).</summary>
sealed class LidSource : IDisposable
{
    public required List<Bitmap> Frames;
    public required int Width, Height, Fps, Total;
    public required string Name;
    public bool IsVideo;
    public void Dispose() { foreach (var b in Frames) b.Dispose(); Frames.Clear(); }
}

/// <summary>How a picture is laid on the lid: AniMe Studio's Import options.</summary>
sealed record FitOptions(string Map, double Zoom, double X, double Y, double Gain, int Threshold, bool Invert)
{
    public static string Guess(int w, int h, bool video) =>
        video ? "lid" : (w == NativeW && h == NativeH) ? "native"
        : ((w % Cols == 0 && h % Rows == 0 && w / Cols == h / Rows) || (w == 69 && h == 51)) ? "grid"
        : w / (double)h > 3 ? "strip" : "lid";
}

static class LidImport
{
    /// <summary>A picture or animated GIF (any format System.Drawing reads), up to 400 frames kept,
    /// composited on black and turned grey; larger than 256 px is reduced unless it is already lid-shaped.</summary>
    public static LidSource Decode(byte[] data, string name)
    {
        using var ms = new MemoryStream(data);
        using var im = Image.FromStream(ms);
        int w = im.Width, h = im.Height;
        int n = 1;
        try { n = im.GetFrameCount(FrameDimension.Time); } catch (Exception e) when (e is System.Runtime.InteropServices.ExternalException or ArgumentException) { }
        int step = Math.Max(1, (n + 399) / 400);
        bool exact = (w == NativeW && h == NativeH) || (w % Cols == 0 && h % Rows == 0 && w / Cols == h / Rows);
        int[] delays = new int[n];
        try
        {
            var p = im.GetPropertyItem(0x5100);
            for (int i = 0; i < n && p?.Value != null && i * 4 + 3 < p.Value.Length; i++) delays[i] = BitConverter.ToInt32(p.Value, i * 4) * 10;
        }
        catch (ArgumentException) { } // no delays: a still picture
        int tw = w, th = h;
        if (!exact && Math.Max(w, h) > 256) { double s = 256.0 / Math.Max(w, h); tw = Math.Max(1, (int)(w * s)); th = Math.Max(1, (int)(h * s)); }
        var frames = new List<Bitmap>();
        var used = new List<int>();
        for (int i = 0; i < n; i += step)
        {
            if (n > 1) im.SelectActiveFrame(FrameDimension.Time, i);
            var b = new Bitmap(tw, th, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(b))
            {
                g.Clear(Color.Black);
                g.InterpolationMode = tw == w && th == h ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(im, new Rectangle(0, 0, tw, th));
            }
            ToGray(b);
            frames.Add(b);
            used.Add((delays[i] > 0 ? delays[i] : 40) * step);
        }
        used.Sort();
        int delay = used.Count > 0 ? used[used.Count / 2] : 40;
        return new LidSource { Frames = frames, Width = w, Height = h, Fps = Math.Clamp((int)Math.Round(1000.0 / Math.Max(1, delay)), 1, 50), Total = n, Name = name };
    }

    /// <summary>Grey in place, by the ITU-R 601 weights Pillow's "L" uses.</summary>
    public static unsafe void ToGray(Bitmap b)
    {
        var d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        try
        {
            for (int y = 0; y < b.Height; y++)
            {
                byte* p = (byte*)d.Scan0 + y * d.Stride;
                for (int x = 0; x < b.Width; x++, p += 4)
                {
                    byte l = (byte)((p[2] * 299 + p[1] * 587 + p[0] * 114) / 1000);
                    p[0] = p[1] = p[2] = l; p[3] = 255;
                }
            }
        }
        finally { b.UnlockBits(d); }
    }

    /// <summary>One frame of the lid from a picture: AniMe Studio's sample().</summary>
    public static unsafe byte[] Sample(Bitmap img, FitOptions o)
    {
        int W, H; Func<int, int> pick; float dx = 0, dy = 0, dw, dh; int iw = img.Width, ih = img.Height;
        switch (o.Map)
        {
            case "native": W = NativeW; H = NativeH; dw = W; dh = H; pick = n => (NativeY0 + K[n]) * W + I[n]; break;
            case "grid": W = Cols; H = Rows; dw = W; dh = H; pick = n => R[n] * W + C[n]; break;
            case "strip":
            {
                W = Cols; H = Band; double s = o.Zoom * Math.Min(W / (double)iw, H / (double)ih);
                dw = (float)(iw * s); dh = (float)(ih * s); pick = n => K[n] * W + I[n]; break;
            }
            default: // upright on the lid: a half-pitch grid the LEDs sit on
            {
                W = 136; H = 69; double s = o.Zoom * Math.Min(629.0 / iw, 442.5 / ih);
                dw = (float)(iw * s / 4.625); dh = (float)(ih * s / 6.4125); pick = n => (2 * R[n] + (C[n] & 1)) * W + 2 * C[n]; break;
            }
        }
        if (o.Map is "strip" or "lid") { dx = (float)((W - dw) / 2 + o.X * W); dy = (float)((H - dh) / 2 + o.Y * H); }
        using var dst = new Bitmap(W, H, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(dst))
        {
            g.Clear(Color.Black);
            // Lid-shaped already (the size, or whole blocks of it: ASUS's 680 x 340): take each block's middle, unblurred.
            bool same = (iw == W && ih == H) || (o.Map is "grid" or "native" && iw % W == 0 && ih % H == 0 && iw / W == ih / H);
            g.InterpolationMode = same ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            using var ia = new ImageAttributes();
            ia.SetWrapMode(WrapMode.TileFlipXY); // no dark fringe at the picture's edges
            g.DrawImage(img, new[] { new PointF(dx, dy), new PointF(dx + dw, dy), new PointF(dx, dy + dh) }, new RectangleF(0, 0, iw, ih), GraphicsUnit.Pixel, ia);
        }
        var f = Blank();
        var bd = dst.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (int n = 0; n < N; n++)
            {
                int at = pick(n), x = at % W, y = at / W;
                double v = ((byte*)bd.Scan0 + y * bd.Stride)[x * 4 + 2] * o.Gain;
                if (o.Invert) v = 255 - v;
                if (o.Threshold > 0) v = v >= o.Threshold ? 255 : 0;
                f[n] = (byte)Math.Clamp((int)Math.Round(v), 0, 255);
            }
        }
        finally { dst.UnlockBits(bd); }
        return f;
    }

    // ------------------------------------------------------------------ generators

    public static readonly string[] Fonts = { "ROG Fonts STRIX SCAR", "ROG Fonts", "Bahnschrift", "Segoe UI", "Consolas", "Impact", "Arial Black", "Courier New" };

    /// <summary>Text along the slash, held still or scrolling in from the right.</summary>
    public static unsafe List<byte[]> Text(string txt, string font, int size, int shift, bool scroll, int speed, bool bold, bool crisp, byte bright)
    {
        var outp = new List<byte[]>();
        if (string.IsNullOrWhiteSpace(txt)) return outp;
        FontFamily fam;
        try { fam = new FontFamily(font); } catch (ArgumentException) { fam = new FontFamily("Segoe UI"); }
        var style = bold && fam.IsStyleAvailable(FontStyle.Bold) ? FontStyle.Bold : fam.IsStyleAvailable(FontStyle.Regular) ? FontStyle.Regular : bold ? FontStyle.Bold : FontStyle.Regular;
        using var f = new Font(fam, size, style, GraphicsUnit.Pixel);
        fam.Dispose();
        var fmt = StringFormat.GenericTypographic;
        int tw;
        using (var probe = new Bitmap(1, 1))
        using (var g = Graphics.FromImage(probe))
            tw = (int)Math.Ceiling(g.MeasureString(txt, f, int.MaxValue, fmt).Width) + 2;
        tw = Math.Clamp(tw, 1, 8000);
        var alpha = new byte[tw * Band];
        using (var b = new Bitmap(tw, Band, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(b))
            {
                g.Clear(Color.Transparent);
                g.TextRenderingHint = TextRenderingHint.AntiAlias;
                // The canvas "middle" baseline: the em box centred on 7.5 + shift.
                float asc = f.FontFamily.GetCellAscent(f.Style) * f.Size / f.FontFamily.GetEmHeight(f.Style);
                float desc = f.FontFamily.GetCellDescent(f.Style) * f.Size / f.FontFamily.GetEmHeight(f.Style);
                float top = 7.5f + shift - (asc + desc) / 2;
                g.DrawString(txt, f, Brushes.White, 1, top, fmt);
            }
            var d = b.LockBits(new Rectangle(0, 0, tw, Band), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try { for (int y = 0; y < Band; y++) for (int x = 0; x < tw; x++) alpha[y * tw + x] = ((byte*)d.Scan0 + y * d.Stride)[x * 4 + 3]; }
            finally { b.UnlockBits(d); }
        }
        byte[] At(int off)
        {
            var fr = Blank();
            for (int n = 0; n < N; n++)
            {
                int x = I[n] - off;
                if (x < 0 || x >= tw) continue;
                int a = alpha[K[n] * tw + x];
                fr[n] = crisp ? (a > 105 ? bright : (byte)0) : (byte)(a * bright / 255);
            }
            return fr;
        }
        if (!scroll) { outp.Add(At((int)Math.Round((Cols - tw) / 2.0))); return outp; }
        while ((Cols + tw) / speed > MaxFrames) speed++;
        for (int off = Cols; off > -tw; off -= speed) outp.Add(At(off));
        return outp;
    }

    public static readonly (string key, string name)[] EffectNames =
        { ("wave", "Diagonal wave"), ("sweep", "Light sweep"), ("pulse", "Breathing"), ("sparkle", "Sparkle"), ("rain", "Rain") };

    public static List<byte[]> Effect(string kind, int len, byte br)
    {
        len = Math.Clamp(len, 4, 300);
        var rnd = new Random();
        var outp = new List<byte[]>();
        var glow = new float[N];
        var drops = new List<(int c, int r)>();
        for (int t = 0; t < len; t++)
        {
            var f = Blank(); double ph = t / (double)len;
            switch (kind)
            {
                case "wave":
                    for (int n = 0; n < N; n++) { double s = Math.Sin((I[n] + K[n] * 1.5) / 68 * Math.PI * 6 - ph * Math.PI * 2); f[n] = s > 0 ? (byte)Math.Round(s * s * br) : (byte)0; }
                    break;
                case "sweep":
                {
                    double c = -12 + ph * (Cols + 24);
                    for (int n = 0; n < N; n++) { double dd = Math.Abs(I[n] + K[n] * 0.6 - c); f[n] = dd < 9 ? (byte)Math.Round(Math.Pow(1 - dd / 9, 2) * br) : (byte)0; }
                    break;
                }
                case "pulse":
                    Array.Fill(f, (byte)Math.Round(Math.Pow(0.5 - 0.5 * Math.Cos(ph * Math.PI * 2), 1.5) * br));
                    break;
                case "sparkle":
                    for (int n = 0; n < N; n++) { glow[n] = rnd.NextDouble() < 0.012 ? 1 : glow[n] * 0.78f; f[n] = glow[n] > 0.06 ? (byte)Math.Round(glow[n] * br) : (byte)0; }
                    break;
                default: // rain: drops fall straight down the lid
                    for (int c = 0; c < Cols; c++) if (rnd.NextDouble() < 0.09) drops.Add((c, -1));
                    for (int d = 0; d < drops.Count; d++) drops[d] = (drops[d].c, drops[d].r + 1);
                    drops.RemoveAll(dr => dr.r >= Rows + 4);
                    foreach (var dr in drops)
                        for (int tail = 0; tail < 4; tail++)
                        {
                            int r = dr.r - tail;
                            if (r < 0 || r >= Rows || Grid[r, dr.c] < 0) continue;
                            int m = Grid[r, dr.c];
                            f[m] = Math.Max(f[m], (byte)Math.Round(br * (1 - tail / 4.0)));
                        }
                    break;
            }
            outp.Add(f);
        }
        return outp;
    }
}
