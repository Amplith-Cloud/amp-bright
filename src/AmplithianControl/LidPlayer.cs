using System.Diagnostics;
using AmplithianControl.Native;

namespace AmplithianControl;

/// <summary>
/// Plays an animation on the AniMe Vision lid: streams its frames in a loop at its fps on its own
/// thread (Armoury Crate ran about 16 fps). A still picture is sent once and then again every few
/// seconds, in case something else wrote to the lid. With sections (LidSections) the intro plays once
/// and the end loops; while the screen is locked the pause section loops, or without one the last
/// frame is held. Always holds while the laptop sleeps.
/// </summary>
sealed class LidPlayer : IDisposable
{
    readonly object _gate = new();
    byte[][] _frames = Array.Empty<byte[]>();
    int _fps = 16;
    Thread? _thread;
    volatile bool _run, _asleep, _locked, _reinit;
    volatile int _gen; // as in Animator: a thread runs only while its generation is current
    /// <summary>The keyboard's lights that go with what the lid shows.</summary>
    public LidLights Lights { get; } = new();
    /// <summary>What is playing (a library folder or a name), for the status line; null for nothing.</summary>
    public string? What { get; private set; }

    /// <summary>True only while the streaming thread is really alive.</summary>
    public bool Running => _run && _thread is { IsAlive: true };
    /// <summary>Frames to play have been given and Stop has not been called since.</summary>
    public bool Wanted => _frames.Length > 0;
    /// <summary>Raised on the player thread when a write fails or the lid comes back (true = writing).</summary>
    public event Action<bool>? LidState;

    /// <summary>Play these frames (copied) from now on, starting the thread if it is not running.</summary>
    public void Play(IReadOnlyList<byte[]> frames, int fps, string? what, LidSections sections)
    {
        var copy = frames.Where(f => f.Length == Lid.Leds).Select(f => (byte[])f.Clone()).ToArray();
        if (copy.Length == 0) return;
        lock (_gate) { _frames = copy; _fps = Math.Clamp(fps, 1, 50); What = what; _sections = sections; _cursor.Restart(); _changed = true; }
        Lights.Reset();
        Start();
    }

    /// <summary>Change the frames being played without restarting from the first one (live editing).</summary>
    public void Update(IReadOnlyList<byte[]> frames, int fps, LidSections sections)
    {
        if (!Wanted) return;
        var copy = frames.Where(f => f.Length == Lid.Leds).Select(f => (byte[])f.Clone()).ToArray();
        if (copy.Length == 0) return;
        lock (_gate) { _frames = copy; _fps = Math.Clamp(fps, 1, 50); _sections = sections; _changed = true; }
    }

    LidSections _sections = LidSections.None;
    readonly LidCursor _cursor = new();
    bool _changed;

    public void Start()
    {
        if (Running || !Wanted) return;
        Log.Write("lid: start");
        _run = true;
        int gen = ++_gen;
        _thread = new Thread(() => Loop(gen)) { IsBackground = true, Name = "Lid animation", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    /// <summary>Stops streaming and forgets the frames. The lid keeps the last frame unless blank is set.</summary>
    public void Stop(bool blank = false, [System.Runtime.CompilerServices.CallerMemberName] string by = "")
    {
        if (_run) Log.Write($"lid: stop ({by})");
        _run = false;
        _thread?.Join(500);
        _thread = null;
        lock (_gate) { _frames = Array.Empty<byte[]>(); What = null; }
        if (blank) Lid.Clear();
    }

    /// <summary>The laptop is going to sleep: hold the last frame.</summary>
    public bool Asleep
    {
        get => _asleep;
        set { if (_asleep != value) Log.Write(value ? "lid: asleep" : "lid: awake"); _asleep = value; }
    }

    /// <summary>The screen is locked: play the pause section, or hold the last frame without one.</summary>
    public bool Locked
    {
        get => _locked;
        set { if (_locked != value) Log.Write(value ? "lid: screen locked" : "lid: screen unlocked"); _locked = value; }
    }

    /// <summary>Playing the pause section because the screen is locked.</summary>
    public bool InPause { get { lock (_gate) return _locked && LidCursor.HasPause(_sections, _frames.Length); } }

    /// <summary>Holding a frame on purpose (asleep, or locked with no pause section).</summary>
    public bool Paused => _asleep || _locked && !InPause;

    /// <summary>Send the init again before the next frame (after the laptop wakes).</summary>
    public void Reinit() => _reinit = true;

    void Loop(int gen)
    {
        try { Run(gen); }
        catch (Exception e) { Log.Write("lid thread failed: " + e); }
        finally { Log.Write("lid thread ended"); }
    }

    void Run(int gen)
    {
        using var stream = new Lid.Stream();
        var clock = Stopwatch.StartNew();
        long next = 0, sentAt = -100000;
        bool ok = true;
        byte[]? last = null;
        while (_run && gen == _gen)
        {
            if (Paused) { Thread.Sleep(200); continue; }
            if (_reinit) { _reinit = false; stream.Reinit(); }
            byte[] f; int fps; bool changed;
            lock (_gate)
            {
                if (_frames.Length == 0) break;
                f = _frames[_cursor.Next(_sections, _frames.Length, _locked)];
                fps = _fps; changed = _changed; _changed = false;
            }
            long now = clock.ElapsedMilliseconds;
            bool still = ReferenceEquals(f, last); // a single picture, or a one-frame section
            last = f;
            if (!still || changed || now - sentAt >= 5000 || !ok)
            {
                bool was = ok;
                ok = stream.Frame(f);
                sentAt = now;
                if (ok != was) { Log.Write(ok ? "lid: writing" : "lid: write failed"); LidState?.Invoke(ok); }
                if (!ok) { Thread.Sleep(1000); next = clock.ElapsedMilliseconds; continue; } // lid not there: try again in a second
            }
            if (!still) Lights.Shown(f, fps);
            next += still ? 50 : 1000 / fps;
            long wait = next - clock.ElapsedMilliseconds;
            if (wait > 0) Thread.Sleep((int)wait); else next = clock.ElapsedMilliseconds;
        }
    }

    public void Dispose() => Stop();
}
