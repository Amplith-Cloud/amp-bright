using System.Diagnostics;
using AmplithianControl.Native;

namespace AmplithianControl;

/// <summary>What the keyboard does while the lid plays an animation.</summary>
public enum LidLightStyle { Off, Bursts, Glow }

/// <summary>
/// Lets the keyboard's lights follow the lid. The lid player hands over each frame it shows; the
/// keyboard's Animator asks for the result on top of its own colours. Nothing is stored in the
/// animation, so it works with any of them.
///   Bursts: a sudden jump in light (a firework, a word landing) sends a flash of colour out from the
///   place it happened, along the light bar, and lights the logo.
///   Glow: each light is as bright as the picture near it, in its painted colour.
/// </summary>
sealed class LidLights
{
    /// <summary>LEDs' worth of new light in one frame that counts as a burst.</summary>
    const double BurstAt = 24;
    /// <summary>How bright the painted colours stay between flashes.</summary>
    const double Rest = 0.15;
    const double CellsPerSecond = 55, Fade = 0.45;
    const int Zones = 17;

    static readonly Color[] Palette =
    {
        Color.FromArgb(255, 150, 0), Color.FromArgb(0, 90, 255), Color.FromArgb(255, 0, 40), Color.FromArgb(0, 255, 60),
        Color.FromArgb(190, 0, 255), Color.FromArgb(0, 230, 220), Color.FromArgb(255, 0, 140),
    };

    readonly record struct Flash(double At, double X, double Strength, Color Colour);

    readonly object _gate = new();
    readonly Func<double> _now;
    readonly List<Flash> _flashes = new();
    readonly Queue<double> _recent = new();
    readonly double[] _zone = new double[Zones];
    byte[]? _last;
    double _rose, _shownAt = -1000, _burstAt = -1000, _good;
    int _colour;
    volatile LidLightStyle _style;

    /// <summary>now: seconds, for tests; the real clock if left out.</summary>
    public LidLights(Func<double>? now = null)
    {
        var clock = Stopwatch.StartNew();
        _now = now ?? (() => clock.Elapsed.TotalSeconds);
    }

    public LidLightStyle Style { get => _style; set { _style = value; if (value == LidLightStyle.Off) Reset(); } }
    /// <summary>The keys too, not only the light bar and the logo.</summary>
    public volatile bool Keys;
    /// <summary>Set while the per-key editor is open: it has to show the colours as painted.</summary>
    public volatile bool Hold;
    /// <summary>The lid has started to move: the keyboard should stop idling. On the player's thread.</summary>
    public event Action? Woke;

    /// <summary>The lid is moving and the keyboard should follow. Ends by itself when the frames stop.</summary>
    public bool Active { get { if (_style == LidLightStyle.Off || Hold) return false; lock (_gate) return _now() - _shownAt < _good; } }

    /// <summary>A new animation: what came before it is not compared with its first frame.</summary>
    public void Reset() { lock (_gate) { _last = null; _recent.Clear(); _flashes.Clear(); _rose = 0; _shownAt = _burstAt = -1000; } }

    /// <summary>The lid now shows this frame (a different one from the last).</summary>
    public void Shown(byte[] f, int fps)
    {
        if (_style == LidLightStyle.Off) return;
        bool woke;
        lock (_gate)
        {
            double t = _now();
            woke = t - _shownAt >= _good;
            _shownAt = t;
            _good = Math.Max(0.5, 3.0 / Math.Max(1, fps));
            Measure(f);
            if (_last is { } was) Detect(was, f, t, fps);
            _last = f;
        }
        if (woke) Woke?.Invoke();
    }

    void Detect(byte[] was, byte[] f, double t, int fps)
    {
        double rise = 0, at = 0;
        for (int n = 0; n < f.Length; n++) { int d = f[n] - was[n]; if (d > 0) { rise += d; at += (double)d * LidGeometry.C[n]; } }
        // A burst is large, sharper than the frame before it, and stands out from the last half second
        // (so steady movement, or a film, does not set it off on every frame).
        double light = rise / 255, usual = 0;
        if (_recent.Count > 0) { var s = _recent.Order().ToArray(); usual = s[s.Length / 2]; }
        if (light >= BurstAt && light > 1.4 * _rose && light > 2 * usual && t - _burstAt > 0.08)
        {
            _flashes.Add(new Flash(t, Across(at / rise), Math.Min(1, 0.6 + light / 150), Palette[_colour++ % Palette.Length]));
            _burstAt = t;
        }
        _rose = light;
        _recent.Enqueue(light);
        while (_recent.Count > Math.Max(3, fps / 2)) _recent.Dequeue();
        _flashes.RemoveAll(x => t - x.At > 4);
    }

    /// <summary>
    /// Lid column to keyboard column. The lid is drawn as seen from behind the laptop, the keyboard
    /// from in front, so left and right change places: a burst lights the bar right below it.
    /// </summary>
    static double Across(double col) => (1 - col / (LidGeometry.Cols - 1)) * LedLayout.Cols;

    void Measure(byte[] f)
    {
        Span<double> sum = stackalloc double[Zones], count = stackalloc double[Zones];
        for (int n = 0; n < f.Length; n++) { int z = LidGeometry.C[n] * Zones / LidGeometry.Cols; sum[z] += f[n]; count[z]++; }
        for (int z = 0; z < Zones; z++) _zone[z] = Math.Min(1, sum[z] / (255 * Math.Max(1, count[z])) * 2.5); // drawings are mostly dark
    }

    /// <summary>Turns the keyboard's colours (o) into what they should be now.</summary>
    public void Apply(Color[] o, (float x, float y)[] pos)
    {
        lock (_gate)
        {
            double t = _now();
            for (int i = Keys ? 0 : Aura.KeyLeds; i < o.Length; i++)
            {
                if (i > Aura.KeyLeds && i < Aura.BarStart) continue; // nothing there
                bool logo = i == Aura.KeyLeds;
                if (i < Aura.KeyLeds && IsOff(o[i])) continue;       // a key painted off stays off
                if (_style == LidLightStyle.Glow)
                {
                    double level = logo ? _zone.Average() * 1.5 : i - Aura.BarStart is 2 or 3 or 8 or 9 // the long segments reach over five cells each way
                        ? Math.Max(Zone(pos[i].x), Math.Max(Zone(pos[i].x - 5), Zone(pos[i].x + 5))) : Zone(pos[i].x);
                    o[i] = Dimmed(o[i], Math.Min(1, 0.06 + 0.94 * level));
                    continue;
                }
                double r = o[i].R * Rest, g = o[i].G * Rest, b = o[i].B * Rest;
                foreach (var x in _flashes)
                {
                    // from where the burst is, at the back edge under the lid; the logo goes at once
                    double far = logo ? 0 : Math.Sqrt((pos[i].x - x.X) * (pos[i].x - x.X) + pos[i].y * pos[i].y);
                    double age = t - x.At - far / CellsPerSecond;
                    if (age < 0) continue;
                    double k = x.Strength * (0.35 + 0.65 * Math.Exp(-far / 12)) * Math.Exp(-age / Fade);
                    double white = 0.7 * Math.Exp(-age / 0.07);      // white hot first, then its colour
                    r += k * (x.Colour.R + (255 - x.Colour.R) * white);
                    g += k * (x.Colour.G + (255 - x.Colour.G) * white);
                    b += k * (x.Colour.B + (255 - x.Colour.B) * white);
                }
                // too bright for the LED: scaled down as a whole, which keeps the colour
                double top = Math.Max(1, Math.Max(r, Math.Max(g, b)) / 255);
                o[i] = Color.FromArgb((int)(r / top), (int)(g / top), (int)(b / top));
            }
        }
    }

    double Zone(float x)
    {
        double at = Math.Clamp((1 - x / LedLayout.Cols) * Zones - 0.5, 0, Zones - 1);
        int a = (int)at, b = Math.Min(Zones - 1, a + 1);
        return _zone[a] + (_zone[b] - _zone[a]) * (at - a);
    }

    static bool IsOff(Color c) => c.R == 0 && c.G == 0 && c.B == 0;
    static Color Dimmed(Color c, double k) => Color.FromArgb((int)(c.R * k), (int)(c.G * k), (int)(c.B * k));
}
