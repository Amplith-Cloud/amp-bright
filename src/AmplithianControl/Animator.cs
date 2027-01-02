using System.Diagnostics;
using AmplithianControl.Native;

namespace AmplithianControl;

public enum AnimKind { None, Cloud, Swirl, RainbowSweep, ColourWave, Breathe, BarChase }
public enum AnimDirection { LeftToRight, RightToLeft, BackToFront, FrontToBack, Clockwise, Anticlockwise }

/// <summary>
/// Moves the per-key lighting: works out a frame from the painted layout about 30 times a second and
/// streams it to the keyboard on its own thread. With no movement it sends the painted colours when
/// they change, and again every second. Pauses while the screen is locked or the laptop sleeps.
/// </summary>
sealed class Animator : IDisposable
{
    const int Fps = 30;
    readonly Settings _s;
    readonly object _gate = new();
    Color[] _base = new Color[Aura.TotalLeds];
    (float x, float y)[] _pos = Array.Empty<(float, float)>();
    float _w = 1, _h = 1;
    Thread? _thread;
    volatile bool _run, _paused;
    volatile int _gen; // each thread runs only while its generation is current, so an old one that
                       // outlived Stop's wait cannot carry on beside a new one

    readonly LidLights? _lights; // follows the lid's animation, on top of everything else

    public Animator(Settings s, LidLights? lights = null)
    {
        _s = s; _lights = lights;
        if (lights != null) lights.Woke += () => _wake.Set();
        Layout(KeyMap.Load());
    }

    /// <summary>True only while the streaming thread is really alive.</summary>
    public bool Running => _run && _thread is { IsAlive: true };

    /// <summary>LED positions, from the key map (it decides where the bar's front edge is).</summary>
    public void Layout(KeyMap map)
    {
        int bottom = LedLayout.Bottom(map);
        var p = new (float, float)[Aura.TotalLeds];
        for (int i = 0; i < p.Length; i++) p[i] = LedLayout.Center(i, bottom);
        lock (_gate) { _pos = p; _w = LedLayout.Cols; _h = bottom + 1; }
    }

    /// <summary>The painted colours the animation works from.</summary>
    public void SetBase(IReadOnlyList<Color> leds)
    {
        var b = new Color[Aura.TotalLeds];
        for (int i = 0; i < b.Length; i++) b[i] = i < leds.Count ? leds[i] : Color.Black;
        lock (_gate) _base = b;
        _wake.Set();
    }

    /// <summary>Whether the keyboard took the last frame.</summary>
    public bool Accepted => _accepted;
    volatile bool _accepted = true;
    readonly AutoResetEvent _wake = new(false); // cuts short the wait between still frames

    public void Start()
    {
        if (Running) return;
        Log.Write("animation start");
        _run = true;
        int gen = ++_gen;
        _thread = new Thread(() => Loop(gen)) { IsBackground = true, Name = "Lighting animation", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    public void Stop([System.Runtime.CompilerServices.CallerMemberName] string by = "")
    {
        if (_run) Log.Write($"animation stop ({by})");
        _run = false;
        _wake.Set();
        _thread?.Join(500);
        _thread = null;
    }

    /// <summary>Hold the last frame (screen locked, sleeping, or the key mapper needs the keyboard).</summary>
    public bool Paused
    {
        get => _paused;
        set { if (_paused != value) Log.Write(value ? "animation paused" : "animation resumed"); _paused = value; }
    }

    /// <summary>The firmware may have left per-key mode (lid opened, screen unlocked): switch it back.</summary>
    public void Resync() { _resync = true; _wake.Set(); }
    volatile bool _resync;

    void Loop(int gen)
    {
        try { Run(gen); }
        catch (Exception e) { Log.Write("animation thread failed: " + e); }
        finally { Log.Write("animation thread ended"); }
    }

    void Run(int gen)
    {
        using var stream = new Aura.DirectStream();
        var clock = Stopwatch.StartNew();
        var frame = new Color[Aura.TotalLeds];
        long next = 0;
        // Still colours are not sent just once. On 2026-12-28 and 2027-01-01 M1 to M5 went dark, at a
        // click and on their own, while every other key stayed lit. They are the only lit LEDs in the
        // frame's first packet (LEDs 0 to 15), which used to follow straight after a mode switch on every
        // click; nothing sent it again if the keyboard missed it. So: a few frames in quick succession
        // after a start or a mode switch, then one a second (as Armoury Crate does).
        int quick = 5;
        bool followed = false;
        while (_run && gen == _gen)
        {
            if (_paused)
            {
                // not left in the middle of a flash
                if (followed) { followed = false; Render(clock.Elapsed.TotalSeconds, frame); stream.Frame(frame); }
                Thread.Sleep(200);
                continue;
            }
            if (_resync) { _resync = false; stream.Resync(); quick = 5; }
            bool follow = _lights?.Active == true;
            Render(clock.Elapsed.TotalSeconds, frame);
            if (follow) _lights!.Apply(frame, _pos);
            if (followed && !follow) quick = 1; // back to the painted colours: send them twice
            followed = follow;
            if (!(_accepted = stream.Frame(frame))) { Thread.Sleep(1000); quick = 5; } // keyboard not there: try again in a second
            if (_s.Animation == AnimKind.None && !follow && quick-- <= 0)
            {
                quick = 0;
                if (_wake.WaitOne(1000)) quick = 1; // something changed: send it twice
                next = clock.ElapsedMilliseconds;
                continue;
            }
            next += 1000 / Fps;
            long wait = next - clock.ElapsedMilliseconds;
            if (wait > 0) Thread.Sleep((int)wait); else next = clock.ElapsedMilliseconds;
        }
    }

    void Render(double t, Color[] o)
    {
        Color[] b; (float x, float y)[] pos; float w, h;
        lock (_gate) { b = _base; pos = _pos; w = _w; h = _h; }
        var kind = _s.Animation;
        double speed = Math.Clamp(_s.AnimSpeed, 1, 10) / 5.0; // 1.0 at the middle setting
        var dir = _s.AnimDirection;
        var c1 = Color.FromArgb(_s.AnimColor);
        float cx = w / 2, cy = h / 2;

        switch (kind)
        {
            case AnimKind.Cloud:
                // Sum of slow, crossing waves ("plasma"): soft regions of colour that drift and blend.
                for (int i = 0; i < o.Length; i++)
                {
                    var (x, y) = pos[i];
                    double tt = t * 0.35 * speed;
                    double v = Math.Sin(x * 0.30 + tt)
                             + Math.Sin(y * 0.45 - tt * 1.3)
                             + Math.Sin((x + y) * 0.21 + tt * 0.7)
                             + Math.Sin(Math.Sqrt((x - cx - 4 * Math.Sin(tt * 0.4)) * (x - cx - 4 * Math.Sin(tt * 0.4)) + (y - cy) * (y - cy)) * 0.5 - tt);
                    o[i] = Hsv((v / 4 + 0.5) * 360 + t * 12 * speed, 1, 1);
                }
                break;

            case AnimKind.Swirl:
                // Colour by angle round the middle, twisted more the further out it is, turning over time.
                for (int i = 0; i < o.Length; i++)
                {
                    var (x, y) = pos[i];
                    double dx = (x - cx) / w * 2, dy = (y - cy) / h * 2;
                    double r = Math.Sqrt(dx * dx + dy * dy), a = Math.Atan2(dy, dx);
                    double spin = dir == AnimDirection.Anticlockwise ? -1 : 1;
                    double hue = (a + spin * (r * 2.2 - t * 0.9 * speed)) / (2 * Math.PI) * 360 + Math.Sin(r * 4 - t * speed) * 25;
                    o[i] = Hsv(hue, 1, 1);
                }
                break;

            case AnimKind.RainbowSweep:
            case AnimKind.ColourWave:
                for (int i = 0; i < o.Length; i++)
                {
                    double p = Along(pos[i], dir, w, h, cx, cy) - t * 0.25 * speed;
                    if (kind == AnimKind.RainbowSweep) { o[i] = Hsv(p * 360, 1, 1); continue; }
                    double f = Frac(p);                                    // a soft band of the wave colour
                    double band = Math.Max(0, 1 - Math.Abs(f - 0.5) / 0.18);
                    o[i] = Mix(b[i], c1, band * band * (3 - 2 * band));
                }
                break;

            case AnimKind.Breathe:
            {
                // Even to the eye: the swing is in perceived brightness (from 40% up to full), turned
                // into LED power with a 2.2 gamma. A straight swing in power (it went down to 8%)
                // seemed to hang bright and then dip hard and fast near off: a flash on every breath.
                double ease = 0.5 - 0.5 * Math.Cos(t * Math.PI * 0.5 * speed);
                double level = Math.Pow(0.40 + 0.60 * ease, 2.2);
                for (int i = 0; i < o.Length; i++) o[i] = Scale(b[i], level);
                break;
            }

            case AnimKind.BarChase:
            {
                Array.Copy(b, o, o.Length);
                int n = LedLayout.RingClockwise.Length;
                double head = t * 6 * speed;
                bool back = dir is AnimDirection.Anticlockwise or AnimDirection.RightToLeft or AnimDirection.FrontToBack;
                for (int j = 0; j < n; j++)
                {
                    int led = Aura.BarStart + LedLayout.RingClockwise[back ? n - 1 - j : j];
                    double behind = ((head - j) % n + n) % n;               // how far the head has passed this segment
                    double k = Math.Max(0, 1 - behind / 4);                 // a trail four segments long
                    o[led] = Mix(Scale(b[led], 0.25), c1, k);
                }
                break;
            }

            default:
                Array.Copy(b, o, o.Length);
                break;
        }

        // A key painted off stays off whatever the movement: the patterns that make their own colours
        // (cloud, swirl, rainbow) and the ones that pass a colour over the keys (wave, chase) lit them.
        // Unless nothing is painted at all: then the movement shows on the whole keyboard.
        bool any = false;
        for (int i = 0; i < b.Length && !any; i++) any = !IsOff(b[i]);
        if (any) for (int i = 0; i < o.Length; i++) if (IsOff(b[i])) o[i] = Color.Black;
    }

    static bool IsOff(Color c) => c.R == 0 && c.G == 0 && c.B == 0;

    /// <summary>Position along the chosen direction: 1 unit = one sweep across the laptop.</summary>
    static double Along((float x, float y) p, AnimDirection d, float w, float h, float cx, float cy) => d switch
    {
        AnimDirection.LeftToRight => -p.x / w,
        AnimDirection.RightToLeft => p.x / w,
        AnimDirection.BackToFront => -p.y / h,
        AnimDirection.FrontToBack => p.y / h,
        AnimDirection.Clockwise => -Math.Atan2(p.y - cy, p.x - cx) / (2 * Math.PI),
        _ => Math.Atan2(p.y - cy, p.x - cx) / (2 * Math.PI),
    };

    static double Frac(double v) => v - Math.Floor(v);

    static Color Mix(Color a, Color b, double k) =>
        Color.FromArgb((int)(a.R + (b.R - a.R) * k), (int)(a.G + (b.G - a.G) * k), (int)(a.B + (b.B - a.B) * k));

    static Color Scale(Color c, double k) => Color.FromArgb((int)(c.R * k), (int)(c.G * k), (int)(c.B * k));

    public static Color Hsv(double h, double s, double v)
    {
        h = ((h % 360) + 360) % 360 / 60;
        int i = (int)h; double f = h - i;
        double p = v * (1 - s), q = v * (1 - s * f), u = v * (1 - s * (1 - f));
        var (r, g, b) = i switch { 0 => (v, u, p), 1 => (q, v, p), 2 => (p, v, u), 3 => (p, q, v), 4 => (u, p, v), _ => (v, p, q) };
        return Color.FromArgb((int)(r * 255), (int)(g * 255), (int)(b * 255));
    }

    public void Dispose() => Stop();
}
