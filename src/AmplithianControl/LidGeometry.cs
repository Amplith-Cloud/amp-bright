namespace AmplithianControl;

/// <summary>
/// Where the lid's 810 LEDs are (ported from AniMe Studio). The lid is a diagonal band: in "slash"
/// coordinates a trapezoid of 15 lines (k), line k running i = k .. 67-k. Each LED also has a cell
/// (c, r) in the 68 x 34 grid Armoury Crate's mask describes. LED n (0..809) is AniMe Studio's order,
/// k by k then i: the order frames are stored in.
/// </summary>
static class LidGeometry
{
    public const int Cols = 68, Rows = 34, Band = 15, N = 810, MaxFrames = 600;
    public const int NativeW = 68, NativeH = 49, NativeY0 = 33; // stock "_NB.gif" canvas
    /// <summary>Physical pitch: 9.25 across, 12.825 down a column (odd columns sit half a row lower).</summary>
    public const float PitchX = 9.25f, PitchY = 12.825f, PhysW = 67 * PitchX, PhysH = 33.5f * PitchY;

    public static readonly int[] I = new int[N], K = new int[N], C = new int[N], R = new int[N];
    /// <summary>LED index at [k, i] (slash) and [r, c] (grid); -1 where there is none.</summary>
    public static readonly int[,] Idx = new int[Band, Cols], Grid = new int[Rows, Cols];
    /// <summary>
    /// Position in the lid's frame buffer (0..809) of each LED. A grid row is two rows of LEDs, half a
    /// row apart: the even columns, then the odd columns below them, each sent left to right.
    /// </summary>
    public static readonly int[] Hw = new int[N];

    static LidGeometry()
    {
        for (int k = 0; k < Band; k++) for (int i = 0; i < Cols; i++) Idx[k, i] = -1;
        for (int r = 0; r < Rows; r++) for (int c = 0; c < Cols; c++) Grid[r, c] = -1;
        int n = 0;
        for (int k = 0; k < Band; k++)
            for (int i = k; i < Cols - k; i++, n++)
            {
                int c = i - k, r = (i + k - (c & 1)) >> 1;
                I[n] = i; K[n] = k; C[n] = c; R[n] = r;
                Idx[k, i] = Grid[r, c] = n;
            }
        var order = Enumerable.Range(0, N).OrderBy(x => R[x]).ThenBy(x => C[x] & 1).ThenBy(x => C[x]).ToArray();
        for (int p = 0; p < N; p++) Hw[order[p]] = p;
    }

    /// <summary>Physical position of LED n in lid units (0..PhysW, 0..PhysH).</summary>
    public static PointF Phys(int n) => new(C[n] * PitchX, (R[n] + 0.5f * (C[n] & 1)) * PitchY);

    public static int At(int k, int i) => k >= 0 && k < Band && i >= 0 && i < Cols ? Idx[k, i] : -1;

    public static byte[] Blank() => new byte[N];

    public static void Stamp(byte[] f, int i, int k, byte v, int size)
    {
        int o = -((size - 1) >> 1);
        for (int dk = 0; dk < size; dk++) for (int di = 0; di < size; di++)
        {
            int m = At(k + o + dk, i + o + di);
            if (m >= 0) f[m] = v;
        }
    }

    /// <summary>Bresenham in slash coordinates, from LED a to LED b.</summary>
    public static void Line(int a, int b, Action<int, int> cb)
    {
        int i = I[a], k = K[a], bi = I[b], bk = K[b];
        int di = Math.Abs(bi - i), dk = Math.Abs(bk - k), si = i < bi ? 1 : -1, sk = k < bk ? 1 : -1, e = di - dk;
        for (;;)
        {
            cb(i, k);
            if (i == bi && k == bk) break;
            int e2 = 2 * e;
            if (e2 > -dk) { e -= dk; i += si; }
            if (e2 < di) { e += di; k += sk; }
        }
    }

    public static void Flood(byte[] f, int n, byte v)
    {
        byte from = f[n];
        if (from == v) return;
        var q = new Stack<int>();
        q.Push(n); f[n] = v;
        ReadOnlySpan<(int di, int dk)> dirs = stackalloc (int, int)[] { (1, 0), (-1, 0), (0, 1), (0, -1) };
        while (q.Count > 0)
        {
            int l = q.Pop();
            foreach (var (di, dk) in dirs)
            {
                int m = At(K[l] + dk, I[l] + di);
                if (m >= 0 && f[m] == from) { f[m] = v; q.Push(m); }
            }
        }
    }

    public static byte[] Shifted(byte[] f, int di, int dk)
    {
        var o = Blank();
        for (int n = 0; n < N; n++)
            if (f[n] != 0) { int m = At(K[n] + dk, I[n] + di); if (m >= 0) o[m] = f[n]; }
        return o;
    }
}
