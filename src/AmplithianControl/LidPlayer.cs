using System.Diagnostics;
using AmplithianControl.Native;

namespace AmplithianControl;

/// <summary>
/// Plays an animation on the AniMe Vision lid: streams its frames in a loop at its fps on its own
/// thread (Armoury Crate ran about 16 fps). A still picture is sent once and then again every few
/// seconds, in case something else wrote to the lid. Pauses (holding the last frame) while the screen
/// is locked or the laptop sleeps, like the keyboard's Animator.
/// </summary>
sealed class LidPlayer : IDisposable
{
    readonly object _gate = new();
    byte[][] _frames = Array.Empty<byte[]>();
    int _fps = 16;
    Thread? _thread;
    volatile bool _run, _paused, _reinit;
    volatile int _gen; // as in Animator: a thread runs only while its generation is current
    /// <summary>What is playing (a library folder or a name), for the status line; null for nothing.</summary>
    public string? What { get; private set; }

    /// <summary>True only while the streaming thread is really alive.</summary>
    public bool Running => _run && _thread is { IsAlive: true };
    /// <summary>Frames to play have been given and Stop has not been called since.</summary>
    public bool Wanted => _frames.Length > 0;
    /// <summary>Raised on the player thread when a write fails or the lid comes back (true = writing).</summary>
    public event Action<bool>? LidState;

    /// <summary>Play these frames (copied) from now on, starting the thread if it is not running.</summary>
    public void Play(IReadOnlyList<byte[]> frames, int fps, string? what)
    {
        var copy = frames.Where(f => f.Length == Lid.Leds).Select(f => (byte[])f.Clone()).ToArray();
        if (copy.Length == 0) return;
        lock (_gate) { _frames = copy; _fps = Math.Clamp(fps, 1, 50); What = what; _index = 0; _changed = true; }
        Start();
    }

    /// <summary>Change the frames being played without restarting from the first one (live editing).</summary>
    public void Update(IReadOnlyList<byte[]> frames, int fps)
    {
        if (!Wanted) return;
        var copy = frames.Where(f => f.Length == Lid.Leds).Select(f => (byte[])f.Clone()).ToArray();
        if (copy.Length == 0) return;
        lock (_gate) { _frames = copy; _fps = Math.Clamp(fps, 1, 50); _index %= copy.Length; _changed = true; }
    }

    int _index;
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

    /// <summary>Hold the last frame (screen locked or sleeping).</summary>
    public bool Paused
    {
        get => _paused;
        set { if (_paused != value) Log.Write(value ? "lid: paused" : "lid: resumed"); _paused = value; }
    }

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
        while (_run && gen == _gen)
        {
            if (_paused) { Thread.Sleep(200); continue; }
            if (_reinit) { _reinit = false; stream.Reinit(); }
            byte[] f; int fps, count; bool changed;
            lock (_gate)
            {
                if (_frames.Length == 0) break;
                _index %= _frames.Length;
                f = _frames[_index]; fps = _fps; count = _frames.Length; changed = _changed; _changed = false;
                _index = (_index + 1) % _frames.Length;
            }
            long now = clock.ElapsedMilliseconds;
            if (count > 1 || changed || now - sentAt >= 5000 || !ok)
            {
                bool was = ok;
                ok = stream.Frame(f);
                sentAt = now;
                if (ok != was) { Log.Write(ok ? "lid: writing" : "lid: write failed"); LidState?.Invoke(ok); }
                if (!ok) { Thread.Sleep(1000); next = clock.ElapsedMilliseconds; continue; } // lid not there: try again in a second
            }
            next += count > 1 ? 1000 / fps : 50;
            long wait = next - clock.ElapsedMilliseconds;
            if (wait > 0) Thread.Sleep((int)wait); else next = clock.ElapsedMilliseconds;
        }
    }

    public void Dispose() => Stop();
}
