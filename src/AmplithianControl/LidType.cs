using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using static AmplithianControl.LidGeometry;

namespace AmplithianControl;

/// <summary>How a typed letter arrives, and how it goes.</summary>
enum LetterIn { Appear, Fade, Spring, Drop, Rise, Left, Right, Zoom, Spin }
enum LetterOut { Stay, Cut, Fade, Shrink, Fall, Up, Left, Right, Zoom, Spin }

/// <summary>A typed word or phrase and how it moves. Times in seconds.</summary>
sealed record TypeSpec(string Text, string Font, bool Bold, int Height, bool AlongSlash, bool WordByWord, LetterIn[] Enter,
    double Enters, double Between, double Hold, LetterOut Exit, double Exits, bool ExitOneByOne, byte Bright);

/// <summary>
/// Typed text for the lid, as frames: every letter enters in its own way, one after another, the word
/// holds, then it leaves. Letters stand upright and step down the band, or lie along the slash.
/// </summary>
static class LidType
{
    public static readonly (LetterIn key, string name)[] InNames =
    {
        (LetterIn.Spring, "Spring in"), (LetterIn.Drop, "Drop and bounce"), (LetterIn.Rise, "Rise from below"), (LetterIn.Left, "Fly in from the left"),
        (LetterIn.Right, "Fly in from the right"), (LetterIn.Zoom, "Zoom in from large"), (LetterIn.Spin, "Spin in"), (LetterIn.Fade, "Fade in"), (LetterIn.Appear, "Just appear (typing)"),
    };
    public static readonly (LetterOut key, string name)[] OutNames =
    {
        (LetterOut.Left, "Fly out to the left"), (LetterOut.Right, "Fly out to the right"), (LetterOut.Up, "Fly up"), (LetterOut.Fall, "Fall"), (LetterOut.Shrink, "Shrink away"),
        (LetterOut.Zoom, "Zoom out past you"), (LetterOut.Spin, "Spin away"), (LetterOut.Fade, "Fade out"), (LetterOut.Cut, "Just disappear"), (LetterOut.Stay, "Stay on"),
    };

    /// <param name="Cut">Stopped at MaxFrames.</param>
    /// <param name="Hurried">All the times were shortened, by the same share, to get every word in.</param>
    /// <param name="Shrunk">Some word was too wide at the height asked for.</param>
    public sealed record Result(List<byte[]> Frames, bool Cut, bool Shrunk, bool Hurried = false);

    const int W = 660, H = 470, Off = 15;                // canvas, in lid units, with a margin
    const double Slope = PitchY / 2 / PitchX;            // how far the band falls for each step across
    const float SlashStep = 11.255f;                     // distance between LEDs along the slash

    sealed class Letter { public GraphicsPath Path = null!; public PointF At; public double Start, Length, Leave; public LetterIn In; }

    /// <summary>About how many frames the words need, rounded up.</summary>
    static int Needed(TypeSpec s, List<List<(string ch, LetterIn how)>> groups, int fps)
    {
        int all = 0;
        foreach (var w in groups)
        {
            double t = (w.Count - 1) * s.Between + s.Enters + s.Hold;
            if (s.Exit is not (LetterOut.Stay or LetterOut.Cut)) t += s.Exits + (s.ExitOneByOne ? (w.Count - 1) * s.Between : 0);
            all += (int)Math.Ceiling(t * fps) + 1 + Math.Max(1, fps / 10);
        }
        return all;
    }

    public static Result Render(TypeSpec s, int fps)
    {
        var frames = new List<byte[]>();
        fps = Math.Clamp(fps, 1, 50);
        // Too long for one animation: everything goes faster rather than losing the last words.
        bool hurried = false;
        for (int go = 0; go < 20 && Needed(s, Groups(s), fps) is var need && need > MaxFrames; go++)
        {
            double k = Math.Min(0.97, (double)MaxFrames / need);
            s = s with { Enters = s.Enters * k, Between = s.Between * k, Hold = s.Hold * k, Exits = s.Exits * k };
            hurried = true;
        }
        bool cut = false, shrunk = false;
        var groups = Groups(s);
        using var bmp = new Bitmap(W, H, PixelFormat.Format32bppRgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        for (int gi = 0; gi < groups.Count && !cut; gi++)
        {
            var (letters, small) = Lay(s, groups[gi]);
            shrunk |= small;
            try
            {
                int n = letters.Count;
                // Coming from the left, the last letter goes first, so none has to fly through those already there.
                bool backIn = letters.All(l => l.In == LetterIn.Left), backOut = s.Exit == LetterOut.Right;
                double arrived = 0;
                for (int j = 0; j < n; j++)
                {
                    var l = letters[j];
                    l.Start = (backIn ? n - 1 - j : j) * s.Between;
                    l.Length = l.In == LetterIn.Appear ? 0 : s.Enters;
                    arrived = Math.Max(arrived, l.Start + l.Length);
                }
                double leave = arrived + s.Hold, end = leave;
                bool last = gi == groups.Count - 1, goes = s.Exit is not (LetterOut.Stay or LetterOut.Cut);
                for (int j = 0; j < n; j++)
                {
                    letters[j].Leave = leave + (goes && s.ExitOneByOne ? (backOut ? n - 1 - j : j) * s.Between : 0);
                    if (goes) end = Math.Max(end, letters[j].Leave + s.Exits);
                }
                int count = Math.Max(1, (int)Math.Round(end * fps));
                for (int f = 0; f < count; f++)
                {
                    if (frames.Count >= MaxFrames) { cut = true; break; }
                    g.ResetTransform(); g.Clear(Color.Black);
                    foreach (var l in letters) Draw(g, l, s, f / (double)fps, 0.5 / fps);
                    frames.Add(Sample(bmp, s.Bright));
                }
                // Gone means dark: one clear frame, and a short gap before the next word.
                if (s.Exit != LetterOut.Stay || !last)
                    for (int f = 0; f < (last ? 1 : Math.Max(1, fps / 10)); f++)
                        if (frames.Count < MaxFrames) frames.Add(Blank()); else cut = true;
            }
            finally { foreach (var l in letters) l.Path.Dispose(); }
        }
        return new(frames, cut, shrunk, hurried);
    }

    /// <summary>The words (or the whole phrase), each letter with how it enters. Enter counts letters, not spaces.</summary>
    static List<List<(string ch, LetterIn how)>> Groups(TypeSpec s)
    {
        var groups = new List<List<(string, LetterIn)>>();
        var cur = new List<(string, LetterIn)>();
        int k = 0;
        foreach (var ch in Split(s.Text))
        {
            if (string.IsNullOrWhiteSpace(ch))
            {
                if (s.WordByWord) { if (cur.Count > 0) { groups.Add(cur); cur = new(); } }
                else if (cur.Count > 0) cur.Add((" ", LetterIn.Appear));
                continue;
            }
            cur.Add((ch, k < s.Enter.Length ? s.Enter[k] : LetterIn.Appear));
            k++;
        }
        while (cur.Count > 0 && cur[^1].Item1 == " ") cur.RemoveAt(cur.Count - 1);
        if (cur.Count > 0) groups.Add(cur);
        return groups;
    }

    /// <summary>Characters as people see them (an emoji or an accented letter is one).</summary>
    public static List<string> Split(string text)
    {
        var l = new List<string>();
        var e = System.Globalization.StringInfo.GetTextElementEnumerator(text);
        while (e.MoveNext()) l.Add(e.GetTextElement());
        return l;
    }

    /// <summary>Letter shapes, each centred on its own middle, and where each stands.</summary>
    static (List<Letter>, bool shrunk) Lay(TypeSpec s, List<(string ch, LetterIn how)> word)
    {
        FontFamily fam;
        try { fam = new FontFamily(s.Font); } catch (ArgumentException) { fam = new FontFamily("Segoe UI"); }
        using var _ = fam;
        var style = new[] { s.Bold ? FontStyle.Bold : FontStyle.Regular, FontStyle.Regular, FontStyle.Bold, FontStyle.Italic }.First(x => fam.IsStyleAvailable(x) || x == FontStyle.Italic);
        const float em = 100;
        float capTop, cap;
        using (var h = new GraphicsPath()) { h.AddString("H", fam, (int)style, em, PointF.Empty, StringFormat.GenericTypographic); var b = h.GetBounds(); capTop = b.Top; cap = Math.Max(1, b.Height); }

        double tall = Math.Clamp(s.Height, 20, 100) / 100.0 * (s.AlongSlash ? 150 : 130), k = tall / cap;
        const double gap = 15;                           // leaves an unlit LED between letters
        var paths = new List<(GraphicsPath? p, double w)>();
        foreach (var (ch, _) in word)
        {
            if (ch == " ") { paths.Add((null, 30)); continue; }
            var p = new GraphicsPath();
            p.AddString(ch, fam, (int)style, em, PointF.Empty, StringFormat.GenericTypographic);
            var b = p.GetBounds();
            using (var m = new Matrix()) { m.Translate(-(b.Left + b.Width / 2), -(capTop + cap / 2)); p.Transform(m); }
            paths.Add((p, b.Width));
        }
        // The band ends in a slope at the lower right, so taller letters have less length to stand in.
        double room = s.AlongSlash ? (53 - tall / SlashStep) * SlashStep : (334 - tall / 2) / Slope - 12;
        double Wide(double scale) => paths.Sum(p => p.w * scale) + gap * (paths.Count - 1);
        bool shrunk = Wide(k) > room;
        if (shrunk) k = Math.Max(0.05, (room - gap * (paths.Count - 1)) / Math.Max(1, paths.Sum(p => p.w)));
        double at = s.AlongSlash ? -Wide(k) / 2 : 6 + (room - Wide(k)) / 2;
        var letters = new List<Letter>();
        for (int j = 0; j < word.Count; j++)
        {
            var (p, w) = paths[j];
            double mid = at + w * k / 2; at += w * k + gap;
            if (p == null) continue;
            using var m = new Matrix((float)k, 0, 0, (float)k, 0, 0);
            p.Transform(m);
            PointF c;
            if (s.AlongSlash)
            {
                // Across the page becomes down the slash; down the page becomes across the band.
                using var slash = new Matrix(PitchX / SlashStep, PitchY / 2 / SlashStep, -PitchX / SlashStep, PitchY / 2 / SlashStep, 0, 0);
                p.Transform(slash);
                double i = 33.5 + mid / SlashStep;
                c = new((float)((i - 7) * PitchX), (float)((i + 7) / 2 * PitchY));
            }
            else c = new((float)mid, (float)(mid * Slope + 7 * PitchY));
            letters.Add(new Letter { Path = p, At = c, In = word[j].how });
        }
        return (letters, shrunk);
    }

    static void Draw(Graphics g, Letter l, TypeSpec s, double t, double half)
    {
        if (t + 1e-6 < l.Start) return;
        double dx = 0, dy = 0, scale = 1, turn = 0, light = 1;
        // Half a frame on, so the first frame already shows something and the last is not wasted.
        double p = l.Length <= 0 ? 1 : Math.Clamp((t + half - l.Start) / l.Length, 0, 1);
        if (p < 1)
            switch (l.In)
            {
                case LetterIn.Fade: light = p; break;
                case LetterIn.Spring: scale = Spring(p); break;
                case LetterIn.Drop: dy = -230 * (1 - Bounce(p)); break;
                case LetterIn.Rise: dy = 230 * (1 - Over(p)); break;
                case LetterIn.Left: dx = -l.At.X - 60; dx *= 1 - Over(p, 0.9); dy = dx * Slope; break;
                case LetterIn.Right: dx = (PhysW + 60 - l.At.X) * (1 - Over(p, 0.9)); dy = dx * Slope; break;
                case LetterIn.Zoom: scale = 1 + 4 * Math.Pow(1 - p, 2); light = Math.Min(1, p * 1.5); break;
                case LetterIn.Spin: scale = Slow(p); turn = -360 * (1 - Slow(p)); break;
            }
        if (t + 1e-6 >= l.Leave && s.Exit != LetterOut.Stay)
        {
            double q = Math.Clamp((t + half - l.Leave) / Math.Max(0.01, s.Exits), 0, 1), run = q * q;
            if (q >= 1) return;
            switch (s.Exit)
            {
                case LetterOut.Cut: return;
                case LetterOut.Fade: light *= 1 - q; break;
                case LetterOut.Shrink: scale *= 1 - Math.Pow(q, 1.5); break;
                case LetterOut.Fall: dy += 260 * run; break;
                case LetterOut.Up: dy -= 260 * run; break;
                case LetterOut.Left: dx -= (PhysW + 60) * run; dy = dx * Slope; break;
                case LetterOut.Right: dx += (PhysW + 60) * run; dy = dx * Slope; break;
                case LetterOut.Zoom: scale *= 1 + 5 * run; light *= 1 - run; break;
                case LetterOut.Spin: scale *= 1 - q; turn += 360 * run; break;
            }
        }
        if (scale < 0.02 || light <= 0) return;
        g.ResetTransform();
        g.TranslateTransform((float)(l.At.X + dx + Off), (float)(l.At.Y + dy + Off));
        g.RotateTransform((float)turn);
        g.ScaleTransform((float)scale, (float)scale);
        int v = (int)Math.Round(255 * light);
        using var b = new SolidBrush(Color.FromArgb(v, v, v));
        g.FillPath(b, l.Path);
    }

    static double Slow(double p) => 1 - Math.Pow(1 - p, 3);
    static double Over(double p, double by = 1.5) => 1 + (by + 1) * Math.Pow(p - 1, 3) + by * Math.Pow(p - 1, 2);
    static double Spring(double p) => Math.Pow(2, -8 * p) * Math.Sin((p * 9 - 0.75) * 2 * Math.PI / 3) + 1;
    static double Bounce(double p)
    {
        const double n = 7.5625, d = 2.75;
        if (p < 1 / d) return n * p * p;
        if (p < 2 / d) { p -= 1.5 / d; return n * p * p + 0.75; }
        if (p < 2.5 / d) { p -= 2.25 / d; return n * p * p + 0.9375; }
        p -= 2.625 / d; return n * p * p + 0.984375;
    }

    /// <summary>Averages the picture over each LED's cell, then hardens the edges.</summary>
    static unsafe byte[] Sample(Bitmap b, byte bright)
    {
        var f = Blank();
        var d = b.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        try
        {
            for (int n = 0; n < N; n++)
            {
                var c = Phys(n);
                int x0 = (int)Math.Round(c.X + Off) - 4, y0 = (int)Math.Round(c.Y + Off) - 5, sum = 0;
                for (int y = y0; y < y0 + 11; y++) { byte* row = (byte*)d.Scan0 + y * d.Stride + x0 * 4; for (int x = 0; x < 9; x++) sum += row[x * 4]; }
                double v = Math.Clamp((sum / 99.0 - 26) * 1.45, 0, 255) / 255;
                if (v > 0.004) f[n] = (byte)Math.Clamp((int)Math.Round(Math.Pow(v, 1.9) * bright), Math.Min((int)bright, 3), 255); // low levels look far brighter on the lid
            }
        }
        finally { b.UnlockBits(d); }
        return f;
    }
}
