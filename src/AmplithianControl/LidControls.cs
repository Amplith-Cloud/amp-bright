using System.Drawing.Drawing2D;
using static AmplithianControl.LidGeometry;
using static AmplithianControl.Theme;

namespace AmplithianControl;

/// <summary>
/// The lid drawn LED by LED: "lid" view puts each LED where it sits (diamonds on the staggered grid),
/// "slash" view straightens the band so left to right runs down the slash. Double-buffered; the
/// editor's canvas when Interactive.
/// </summary>
sealed class LidView : Control
{
    public static readonly Color Bg = Color.FromArgb(8, 7, 12), Off = Color.FromArgb(35, 34, 45);
    static readonly SolidBrush[] Shade = Enumerable.Range(0, 256).Select(v =>
    {
        int g = (int)Math.Round(58 + v * 197 / 255.0);
        return new SolidBrush(Color.FromArgb(g, g, Math.Min(255, g + 6)));
    }).ToArray();
    static readonly SolidBrush OffBrush = new(Off), GhostBrush = new(Blend(Off, Accent, 0.42));

    bool _slash;
    byte[]? _frame, _ghost;
    public bool Slash { get => _slash; set { _slash = value; Invalidate(); } }
    public byte[]? Frame { get => _frame; set { _frame = value; Invalidate(); } }
    public byte[]? Ghost { get => _ghost; set { _ghost = value; Invalidate(); } }
    public bool Interactive { get; init; }

    /// <summary>LED under the pointer (or -1), with the button and modifier keys.</summary>
    public event Action<int, MouseButtons>? Down;
    public event Action<int>? Drag;
    public event Action? Up;
    bool _dragging;

    public LidView()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Bg;
    }

    public sealed record Geo(float H, float Pitch, float Hw, float Hh, PointF[] Pts);
    static readonly Dictionary<(bool, int), Geo> Layouts = new();

    public static Geo For(bool slash, int w)
    {
        if (Layouts.TryGetValue((slash, w), out var l)) return l;
        var pts = new PointF[N];
        if (!slash)
        {
            float pad = S(18), u = (w - 2 * pad) / PhysW;
            for (int n = 0; n < N; n++) { var p = Phys(n); pts[n] = new PointF(pad + p.X * u, pad + p.Y * u); }
            l = new Geo(PhysH * u + 2 * pad, PitchX * u, 3.4f * u, 5.3f * u, pts);
        }
        else
        {
            float pad = S(8), cell = (w - 2 * pad) / Cols;
            for (int n = 0; n < N; n++) pts[n] = new PointF(pad + (I[n] + 0.5f) * cell, pad + (K[n] + 0.5f) * cell);
            l = new Geo(Band * cell + 2 * pad, cell, cell * 0.43f, cell * 0.43f, pts);
        }
        if (Layouts.Count > 64) Layouts.Clear();
        return Layouts[(slash, w)] = l;
    }

    /// <summary>Height this view needs at a width.</summary>
    public static int HeightFor(bool slash, int w) => (int)Math.Ceiling(For(slash, Math.Max(40, w)).H);

    public static void DrawLeds(Graphics g, Geo L, bool slash, byte[]? f, byte[]? ghost)
    {
        g.SmoothingMode = slash ? SmoothingMode.None : SmoothingMode.AntiAlias;
        var d = new PointF[4];
        for (int n = 0; n < N; n++)
        {
            byte v = f?[n] ?? 0;
            var b = v != 0 ? Shade[v] : ghost != null && ghost[n] != 0 ? GhostBrush : OffBrush;
            var (x, y) = (L.Pts[n].X, L.Pts[n].Y);
            if (!slash)
            {
                d[0] = new PointF(x, y - L.Hh); d[1] = new PointF(x + L.Hw, y); d[2] = new PointF(x, y + L.Hh); d[3] = new PointF(x - L.Hw, y);
                g.FillPolygon(b, d);
            }
            else g.FillRectangle(b, x - L.Hw, y - L.Hh, L.Hw * 2, L.Hh * 2);
        }
    }

    /// <summary>A small picture of a frame in lid view (library thumbnails).</summary>
    public static Bitmap Picture(byte[] f, int w)
    {
        var L = For(false, w);
        var b = new Bitmap(w, (int)Math.Ceiling(L.H));
        using var g = Graphics.FromImage(b);
        g.Clear(Bg);
        DrawLeds(g, L, false, f, null);
        return b;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Back);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Chamfer(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), S(10), tr: true, bl: true))
        {
            using (var b = new SolidBrush(Bg)) g.FillPath(b, path);
            using var p = new Pen(Focused && Interactive ? Blend(Accent, Edge, 0.5) : Edge);
            g.DrawPath(p, path);
        }
        if (Width < 40) return;
        DrawLeds(g, For(_slash, Width), _slash, _frame, _ghost);
    }

    public int CellAt(Point pt)
    {
        var L = For(_slash, Width);
        int best = -1; float bd = (L.Pitch * 1.15f) * (L.Pitch * 1.15f);
        for (int n = 0; n < N; n++)
        {
            float dx = L.Pts[n].X - pt.X, dy = L.Pts[n].Y - pt.Y, d = dx * dx + dy * dy;
            if (d < bd) { bd = d; best = n; }
        }
        return best;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (!Interactive) return;
        Focus();
        _dragging = true;
        Down?.Invoke(CellAt(e.Location), e.Button);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragging) { int n = CellAt(e.Location); if (n >= 0) Drag?.Invoke(n); }
    }

    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (_dragging) { _dragging = false; Up?.Invoke(); } }
    protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); if (_dragging && !Capture) { _dragging = false; Up?.Invoke(); } }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnResize(EventArgs e) { base.OnResize(e); Invalidate(); }
}

/// <summary>The frame strip: a thumbnail per frame in slash view, scrolled sideways.</summary>
sealed class LidTimeline : Control
{
    Func<IReadOnlyList<byte[]>> _frames = () => Array.Empty<byte[]>();
    Func<LidSections> _sections = () => LidSections.None;
    static readonly string[] SectionNames = { "INTRO", "PAUSE", "END" };
    static readonly Color[] SectionColors = { Color.FromArgb(120, 124, 140), Color.FromArgb(240, 170, 60), Color.FromArgb(70, 190, 140) };
    readonly List<Bitmap?> _thumbs = new();
    int _cur, _offset;
    bool _dragBar;
    int _dragFrom, _dragOffset;
    public event Action<int>? Picked;

    public LidTimeline()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Card; Height = S(58); Cursor = Cursors.Hand;
    }

    int ItemW => S(102) + S(10);
    int Count => _frames().Count;
    int MaxOffset => Math.Max(0, Count * ItemW + S(4) - Width);

    public void Bind(Func<IReadOnlyList<byte[]>> frames, Func<LidSections> sections) { _frames = frames; _sections = sections; Rebuild(); }

    /// <summary>All thumbnails stale (frames added, removed or replaced).</summary>
    public void Rebuild()
    {
        foreach (var t in _thumbs) t?.Dispose();
        _thumbs.Clear();
        for (int i = 0; i < Count; i++) _thumbs.Add(null);
        _offset = Math.Clamp(_offset, 0, MaxOffset);
        Invalidate();
    }

    public void RefreshThumb(int n) { if (n >= 0 && n < _thumbs.Count) { _thumbs[n]?.Dispose(); _thumbs[n] = null; Invalidate(); } }

    public int Current
    {
        get => _cur;
        set
        {
            _cur = value;
            int x = value * ItemW;
            if (x < _offset) _offset = x; else if (x + ItemW > _offset + Width) _offset = x + ItemW - Width + S(4);
            _offset = Math.Clamp(_offset, 0, MaxOffset);
            Invalidate();
        }
    }

    Bitmap Thumb(int n)
    {
        if (_thumbs[n] is { } t) return t;
        var f = _frames()[n];
        var b = new Bitmap(Cols, Band);
        for (int k = 0; k < Band; k++) for (int i = 0; i < Cols; i++) b.SetPixel(i, k, Color.FromArgb(30, 30, 30));
        for (int m = 0; m < N; m++) { int v = f[m] != 0 ? 50 + f[m] * 205 / 255 : 30; b.SetPixel(I[m], K[m], Color.FromArgb(v, v, v)); }
        return _thumbs[n] = b;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        int tw = S(102), th = (int)Math.Round(tw * Band / (double)Cols);
        var frames = _frames();
        if (_thumbs.Count != frames.Count) Rebuild();
        var sec = _sections();
        int first = Math.Max(0, _offset / ItemW), last = Math.Min(frames.Count - 1, (_offset + Width) / ItemW);
        for (int n = first; n <= last; n++)
        {
            int x = n * ItemW - _offset + S(2);
            var box = new Rectangle(x, S(2), tw + S(8), th + S(22));
            bool on = n == _cur;
            using (var b = new SolidBrush(on ? Blend(Card, Accent, 0.22) : Back)) g.FillRectangle(b, box);
            if (on) using (var p = new Pen(Accent)) g.DrawRectangle(p, box.X, box.Y, box.Width - 1, box.Height - 1);
            g.DrawImage(Thumb(n), new Rectangle(x + S(4), S(6), tw, th));
            TextRenderer.DrawText(g, (n + 1).ToString(), Small, new Point(x + S(4), S(8) + th), on ? Theme.Text : Dim, TextFormatFlags.NoPrefix);
            if (!sec.Any) continue;
            int which = sec.Of(n, frames.Count);
            using (var b = new SolidBrush(SectionColors[which])) g.FillRectangle(b, x, S(2), ItemW, S(2)); // runs on into the next frame's box
            if (n == 0 || sec.Of(n - 1, frames.Count) != which)
                TextRenderer.DrawText(g, SectionNames[which], Caps, new Rectangle(x, S(8) + th, tw + S(4), S(16)), SectionColors[which], TextFormatFlags.Right | TextFormatFlags.NoPrefix);
        }
        if (MaxOffset > 0)
        {
            var bar = BarRect();
            using var tb = new SolidBrush(Raised); g.FillRectangle(tb, 0, Height - S(5), Width, S(5));
            using var kb = new SolidBrush(_dragBar ? Accent : Edge); g.FillRectangle(kb, bar);
        }
    }

    Rectangle BarRect()
    {
        int total = Count * ItemW + S(4);
        int w = Math.Max(S(30), Width * Width / Math.Max(1, total));
        int x = MaxOffset == 0 ? 0 : (Width - w) * _offset / MaxOffset;
        return new Rectangle(x, Height - S(5), w, S(5));
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (MaxOffset > 0 && e.Y >= Height - S(8)) { _dragBar = true; _dragFrom = e.X; _dragOffset = _offset; if (!BarRect().Contains(e.X, Height - S(3))) { _offset = Math.Clamp(MaxOffset * e.X / Math.Max(1, Width), 0, MaxOffset); _dragOffset = _offset; } Invalidate(); return; }
        int n = (e.X + _offset - S(2)) / ItemW;
        if (n >= 0 && n < Count) Picked?.Invoke(n);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_dragBar) return;
        int w = BarRect().Width;
        _offset = Math.Clamp(_dragOffset + (e.X - _dragFrom) * MaxOffset / Math.Max(1, Width - w), 0, MaxOffset);
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); _dragBar = false; Invalidate(); }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        _offset = Math.Clamp(_offset - e.Delta / 120 * ItemW * 2, 0, MaxOffset);
        Invalidate();
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); _offset = Math.Clamp(_offset, 0, MaxOffset); }

    protected override void Dispose(bool disposing) { if (disposing) foreach (var t in _thumbs) t?.Dispose(); base.Dispose(disposing); }
}

/// <summary>A dark, scrolling list: group headings, and items with an optional picture and a second line.</summary>
sealed class DarkList : Control
{
    public sealed record Item(string Title, string? Sub = null, bool Header = false, Bitmap? Picture = null, object? Tag = null, string? Badge = null);
    List<Item> _items = new();
    int _offset, _hot = -1, _sel = -1;
    public event Action<Item>? Clicked, Activated;
    public object? Marked; // drawn with a red edge (the project in the editor)

    public DarkList()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Card; TabStop = true;
    }

    public IReadOnlyList<Item> Items => _items;
    public Item? Selected => _sel >= 0 && _sel < _items.Count ? _items[_sel] : null;

    public void SetItems(IEnumerable<Item> items, object? keepTag = null)
    {
        foreach (var i in _items) if (!items.Contains(i)) i.Picture?.Dispose();
        _items = items.ToList();
        _sel = keepTag == null ? -1 : _items.FindIndex(i => Equals(i.Tag, keepTag));
        _offset = Math.Clamp(_offset, 0, MaxOffset);
        Invalidate();
    }

    int RowH(Item i) => i.Header ? S(30) : i.Picture != null ? Math.Max(S(40), i.Picture.Height + S(12)) : i.Sub != null ? S(48) : S(30);
    int Total => _items.Sum(RowH);
    int MaxOffset => Math.Max(0, Total - Height);

    int At(int y)
    {
        int top = -_offset;
        for (int n = 0; n < _items.Count; n++) { int h = RowH(_items[n]); if (y >= top && y < top + h) return n; top += h; }
        return -1;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        int top = -_offset, w = Width - (MaxOffset > 0 ? S(8) : 0);
        for (int n = 0; n < _items.Count; n++)
        {
            var it = _items[n]; int h = RowH(it);
            if (top + h >= 0 && top < Height)
            {
                if (it.Header)
                    TextRenderer.DrawText(g, it.Title.ToUpperInvariant(), Caps, new Rectangle(S(2), top, w, h), Dim, TextFormatFlags.Bottom | TextFormatFlags.Left | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
                else
                {
                    var box = new Rectangle(0, top + S(2), w - 1, h - S(4));
                    bool sel = n == _sel, marked = Marked != null && Equals(it.Tag, Marked);
                    using (var b = new SolidBrush(sel ? Blend(Raised, Accent, 0.18) : n == _hot ? Blend(Raised, Color.White, 0.04) : Raised)) g.FillRectangle(b, box);
                    using (var p = new Pen(marked || sel ? Accent : Edge)) g.DrawRectangle(p, box);
                    int x = S(8);
                    if (it.Picture != null) { g.DrawImage(it.Picture, box.X + S(5), box.Y + (box.Height - it.Picture.Height) / 2); x = it.Picture.Width + S(14); }
                    var tf = TextFormatFlags.Left | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
                    if (it.Sub == null)
                        TextRenderer.DrawText(g, it.Title, Body, new Rectangle(x, box.Y, box.Width - x - S(4), box.Height), Theme.Text, tf | TextFormatFlags.VerticalCenter);
                    else
                    {
                        int mid = box.Y + box.Height / 2;
                        TextRenderer.DrawText(g, it.Title, Body, new Rectangle(x, mid - S(20), box.Width - x - S(4), S(20)), Theme.Text, tf | TextFormatFlags.Bottom);
                        TextRenderer.DrawText(g, it.Sub, Small, new Rectangle(x, mid + S(1), box.Width - x - S(4), S(18)), Dim, tf);
                    }
                    if (it.Badge != null)
                    {
                        var sz = TextRenderer.MeasureText(it.Badge, Caps);
                        var br = new Rectangle(box.Right - sz.Width - S(10), box.Y + S(4), sz.Width + S(6), sz.Height + S(2));
                        using (var b = new SolidBrush(AccentDeep)) g.FillRectangle(b, br);
                        TextRenderer.DrawText(g, it.Badge, Caps, br, Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                    }
                }
            }
            top += h;
        }
        if (_items.Count == 0 && Text.Length > 0)
            TextRenderer.DrawText(g, Text, Body, new Rectangle(S(4), S(4), Width - S(8), Height - S(8)), Dim, TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        if (MaxOffset > 0)
        {
            int bh = Math.Max(S(30), Height * Height / Math.Max(1, Total));
            int by = (Height - bh) * _offset / MaxOffset;
            using var b = new SolidBrush(Edge); g.FillRectangle(b, Width - S(5), by, S(4), bh);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); int n = At(e.Y); if (n != _hot) { _hot = n; Invalidate(); } }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hot = -1; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e); Focus();
        int n = At(e.Y);
        if (n < 0 || _items[n].Header) return;
        _sel = n; Invalidate();
        Clicked?.Invoke(_items[n]);
    }
    protected override void OnMouseDoubleClick(MouseEventArgs e) { base.OnMouseDoubleClick(e); if (Selected is { } s) Activated?.Invoke(s); }
    protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); _offset = Math.Clamp(_offset - e.Delta / 120 * S(60), 0, MaxOffset); Invalidate(); }
    protected override void OnResize(EventArgs e) { base.OnResize(e); _offset = Math.Clamp(_offset, 0, MaxOffset); Invalidate(); }
    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }
    protected override void Dispose(bool disposing) { if (disposing) foreach (var i in _items) i.Picture?.Dispose(); base.Dispose(disposing); }
}
