namespace AmplithianControl;

/// <summary>
/// Where an animation's sections start. Its frames are always intro, then pause, then end, back to
/// back: the intro plays once, the end loops after it, and the pause loops while the screen is
/// locked. Any of them may be missing; with neither mark set the whole animation simply loops.
/// </summary>
readonly record struct LidSections(int Pause, int End)
{
    /// <summary>No such section: the one before it runs to the last frame.</summary>
    public const int Unset = int.MaxValue;
    public static readonly LidSections None = new(Unset, Unset);

    public bool Any => Pause != Unset || End != Unset;

    /// <summary>First frame of the pause and of the end among n frames (equal, or n, when missing).</summary>
    public (int Pause, int End) Starts(int n) { int e = Math.Clamp(End, 0, n); return (Math.Clamp(Pause, 0, e), e); }

    /// <summary>Marks that no longer have frames behind them are dropped.</summary>
    public LidSections Tidy(int n)
    {
        int e = End <= 0 || End >= n ? Unset : End;
        int p = Pause < 0 || Pause >= Math.Min(e, n) ? Unset : Pause;
        return new(p, e);
    }

    public LidSections WithPause(int at, int n) => new LidSections(at, End <= at ? Unset : End).Tidy(n);
    public LidSections WithEnd(int at, int n) => new LidSections(Pause, at).Tidy(n);

    /// <summary>After a frame was added next to frame at (by = 1) or frame at was removed (by = -1).</summary>
    public LidSections Shift(int at, int by, int n)
    {
        int Move(int mark) => mark != Unset && mark > at ? mark + by : mark;
        return new LidSections(Move(Pause), Move(End)).Tidy(n);
    }

    /// <summary>0 intro, 1 pause, 2 end.</summary>
    public int Of(int frame, int n) { var (p, e) = Starts(n); return frame < p ? 0 : frame < e ? 1 : 2; }
}

/// <summary>Which frame comes next, given the sections and whether the screen is locked.</summary>
sealed class LidCursor
{
    int _main, _pause;
    bool _wasLocked;

    public void Restart() { _main = 0; _pause = 0; }

    public static bool HasPause(LidSections s, int n) { var (p, e) = s.Starts(n); return e > p; }

    /// <summary>The frame to show now; moves on to the one after it.</summary>
    public int Next(LidSections s, int n, bool locked)
    {
        var (p, e) = s.Starts(n);
        if (locked != _wasLocked) { _wasLocked = locked; _pause = 0; }
        if (e > p && (locked || (p == 0 && e == n))) // locked, or there is nothing but a pause
        {
            int f = p + _pause % (e - p);
            _pause = (f - p + 1) % (e - p);
            return f;
        }
        int loop = e < n ? e : 0;                     // the end if there is one, else the intro again
        int at = _main >= n || (_main >= p && _main < e) ? loop : _main;
        int next = at + 1;
        _main = next >= n || next == p && at < p ? loop : next;
        return at;
    }
}
