using System.Drawing.Drawing2D;
using static AmplithianControl.Theme;

namespace AmplithianControl;

/// <summary>Flat button with two corners cut: fill is BackColor, outline is FlatAppearance.BorderColor.</summary>
public sealed class GameButton : Button
{
    bool _hot, _down;

    public GameButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        FlatStyle = FlatStyle.Flat;
    }

    protected override void OnMouseEnter(EventArgs e) { _hot = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hot = _down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { _down = true; Invalidate(); } base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor is { A: 255 } pb ? pb : Card);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var fill = BackColor;
        if (!Enabled) fill = Blend(fill, Back, 0.55);
        else if (_down) fill = Blend(fill, Color.Black, 0.2);
        else if (_hot) fill = Blend(fill, Color.White, 0.1);
        var edge = FlatAppearance.BorderColor;
        if (Enabled && _hot && edge == Edge) edge = Blend(Accent, Edge, 0.35);
        if (!Enabled) edge = Edge;

        using var path = Chamfer(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), S(7), tl: true, br: true);
        using (var b = new SolidBrush(fill)) g.FillPath(b, path);
        if (Enabled && edge == Accent)
            using (var glow = new Pen(Color.FromArgb(70, Accent), S(4))) { g.SetClip(path); g.DrawPath(glow, path); g.ResetClip(); }
        using (var p = new Pen(edge, Focused && ShowFocusCues ? 2f : 1f)) g.DrawPath(p, path);

        var r = ClientRectangle; r.Inflate(-Padding.Left / 2, -S(2));
        TextRenderer.DrawText(g, Text, Font, r, Enabled ? ForeColor : Dim,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
    }
}

/// <summary>On/off switch with its label to the right.</summary>
public sealed class Toggle : CheckBox
{
    bool _hot;

    public Toggle()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        AutoSize = true; Cursor = Cursors.Hand;
    }

    int SwW => S(38);
    int SwH => S(20);

    public override Size GetPreferredSize(Size proposed)
    {
        var t = string.IsNullOrEmpty(Text) ? Size.Empty : TextRenderer.MeasureText(Text, Font);
        return new Size(SwW + (t.Width > 0 ? S(10) + t.Width : 0) + 2, Math.Max(SwH, t.Height) + S(6));
    }

    protected override void OnMouseEnter(EventArgs e) { _hot = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hot = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor is { A: 255 } pb ? pb : Card);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var sw = new RectangleF(1, (Height - SwH) / 2f, SwW, SwH);
        bool on = Checked;
        var fill = !Enabled ? Blend(Raised, Back, 0.5) : on ? Accent : Raised;
        var edge = !Enabled ? Edge : on ? Accent : _hot ? Blend(Accent, Edge, 0.35) : Edge;
        using (var path = Pill(sw))
        {
            using (var b = new SolidBrush(fill)) g.FillPath(b, path);
            using (var p = new Pen(edge, Focused && ShowFocusCues ? 2f : 1f)) g.DrawPath(p, path);
        }
        float d = SwH - S(8);
        float x = on ? sw.Right - S(4) - d : sw.Left + S(4);
        using (var k = new SolidBrush(!Enabled ? Edge : on ? Color.White : Dim)) g.FillEllipse(k, x, sw.Top + S(4), d, d);
        if (!string.IsNullOrEmpty(Text))
            TextRenderer.DrawText(g, Text, Font, new Rectangle(SwW + S(10), 0, Width - SwW - S(10), Height), Enabled ? ForeColor : Dim,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }
}

/// <summary>Round radio button with its label to the right. AutoCheck is off: the owner sets Checked from the real state.</summary>
public sealed class Radio : RadioButton
{
    bool _hot;

    public Radio()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        AutoSize = true; AutoCheck = false; Cursor = Cursors.Hand;
    }

    int D => S(20);

    public override Size GetPreferredSize(Size proposed)
    {
        var t = string.IsNullOrEmpty(Text) ? Size.Empty : TextRenderer.MeasureText(Text, Font);
        return new Size(D + (t.Width > 0 ? S(10) + t.Width : 0) + 2, Math.Max(D, t.Height) + S(6));
    }

    protected override void OnMouseEnter(EventArgs e) { _hot = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hot = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnCheckedChanged(EventArgs e) { Invalidate(); base.OnCheckedChanged(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor is { A: 255 } pb ? pb : Card);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var c = new RectangleF(1, (Height - D) / 2f, D, D);
        bool on = Checked;
        var edge = !Enabled ? Edge : on ? Accent : _hot ? Blend(Accent, Edge, 0.35) : Edge;
        using (var b = new SolidBrush(Raised)) g.FillEllipse(b, c);
        if (on && Enabled)
            using (var glow = new SolidBrush(Color.FromArgb(50, Accent))) g.FillEllipse(glow, c.X - S(2), c.Y - S(2), c.Width + S(4), c.Height + S(4));
        using (var p = new Pen(edge, S(2))) g.DrawEllipse(p, c);
        if (on)
        {
            float d = D - S(10);
            using var k = new SolidBrush(Enabled ? Accent : Dim);
            g.FillEllipse(k, c.X + (D - d) / 2, c.Y + (D - d) / 2, d, d);
        }
        if (!string.IsNullOrEmpty(Text))
            TextRenderer.DrawText(g, Text, Font, new Rectangle(D + S(10), 0, Width - D - S(10), Height), !Enabled ? Dim : on ? Theme.Text : Dim,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }
}

/// <summary>Horizontal slider. Scroll is raised for the user's changes only; ValueChanged for any change.</summary>
public sealed class Slider : Control
{
    int _min, _max = 100, _val;
    bool _drag, _hot;
    public int Step { get; set; } = 1;
    /// <summary>Draw a tick at every Step.</summary>
    public bool Ticks { get; set; }
    public event EventHandler? Scroll, ValueChanged;

    public Slider()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        TabStop = true; Cursor = Cursors.Hand; Size = new Size(S(240), S(30)); Margin = new Padding(0, S(4), S(10), S(4));
    }

    public int Minimum { get => _min; set { _min = value; _val = Math.Max(_val, value); Invalidate(); } }
    public int Maximum { get => _max; set { _max = value; _val = Math.Min(_val, value); Invalidate(); } }
    public int Value
    {
        get => _val;
        set { var v = Math.Clamp(value, _min, _max); if (v == _val) return; _val = v; Invalidate(); ValueChanged?.Invoke(this, EventArgs.Empty); }
    }

    RectangleF Track => new(S(10), Height / 2f - S(2), Width - S(20), S(4));
    float X(int v) => Track.Left + Track.Width * (_max == _min ? 0 : (v - _min) / (float)(_max - _min));

    void UserSet(int v)
    {
        v = _min + (int)Math.Round((v - _min) / (double)Step) * Step;
        v = Math.Clamp(v, _min, _max);
        if (v == _val) return;
        Value = v;
        Scroll?.Invoke(this, EventArgs.Empty);
    }
    void FromX(int x) => UserSet(_min + (int)Math.Round((x - Track.Left) / Track.Width * (_max - _min)));

    protected override void OnMouseDown(MouseEventArgs e) { Focus(); if (e.Button == MouseButtons.Left) { _drag = true; FromX(e.X); } base.OnMouseDown(e); }
    protected override void OnMouseMove(MouseEventArgs e) { if (_drag) FromX(e.X); base.OnMouseMove(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _drag = false; base.OnMouseUp(e); }
    protected override void OnMouseEnter(EventArgs e) { _hot = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hot = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override bool IsInputKey(Keys k) => k is Keys.Left or Keys.Right or Keys.Up or Keys.Down || base.IsInputKey(k);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Left or Keys.Down) UserSet(_val - Step);
        if (e.KeyCode is Keys.Right or Keys.Up) UserSet(_val + Step);
        base.OnKeyDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor is { A: 255 } pb ? pb : Card);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var t = Track;
        using (var path = Pill(t)) using (var b = new SolidBrush(Raised)) g.FillPath(b, path);
        float x = X(_val);
        if (x > t.Left + 1)
        {
            var done = new RectangleF(t.Left, t.Top, x - t.Left, t.Height);
            using var path = Pill(done);
            using var b = new LinearGradientBrush(new RectangleF(t.Left - 1, t.Top, t.Width + 2, t.Height), AccentDeep, Accent, LinearGradientMode.Horizontal);
            g.FillPath(b, path);
        }
        if (Ticks && Step > 0)
            using (var p = new Pen(Edge))
                for (int v = _min; v <= _max; v += Step) { float tx = X(v); g.DrawLine(p, tx, t.Bottom + S(5), tx, t.Bottom + S(8)); }
        float r = S(_hot || _drag || Focused ? 8 : 7);
        using (var glow = new SolidBrush(Color.FromArgb(Enabled ? 60 : 0, Accent))) g.FillEllipse(glow, x - r - S(3), Height / 2f - r - S(3), 2 * r + S(6), 2 * r + S(6));
        using (var k = new SolidBrush(Enabled ? Theme.Text : Dim)) g.FillEllipse(k, x - r, Height / 2f - r, 2 * r, 2 * r);
        using (var p = new Pen(Enabled ? Accent : Edge, S(2))) g.DrawEllipse(p, x - r, Height / 2f - r, 2 * r, 2 * r);
    }
}

/// <summary>Card with a cut corner, a red mark and its title; controls go in Content.</summary>
public sealed class CardPanel : Panel
{
    public readonly FlowLayoutPanel Content;
    readonly string _title;
    bool _active;
    /// <summary>Outline the card in the accent colour: it is what the hardware is showing now.</summary>
    public bool Active { get => _active; set { if (_active == value) return; _active = value; Invalidate(); } }

    public CardPanel(string title)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        _title = title.ToUpperInvariant();
        BackColor = Theme.Card; Dock = DockStyle.Fill; Margin = new Padding(S(8));
        AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(S(20), S(50), S(20), S(18));
        Content = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Theme.Card, Margin = Padding.Empty, Location = new Point(Padding.Left, Padding.Top),
        };
        Controls.Add(Content);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Back);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int cut = S(16);
        using var path = Chamfer(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), cut, tr: true, bl: true);
        using (var b = new SolidBrush(Theme.Card)) g.FillPath(b, path);
        g.SetClip(path);
        using (var band = new LinearGradientBrush(new Rectangle(0, 0, Width, S(44) + 1), Color.FromArgb(22, Accent), Color.FromArgb(0, Accent), LinearGradientMode.Vertical))
            g.FillRectangle(band, 0, 0, Width, S(44));
        g.ResetClip();
        using (var p = new Pen(_active ? Accent : Edge, _active ? S(2) : 1f)) g.DrawPath(p, path);
        if (_active)
            TextRenderer.DrawText(g, "IN USE", Caps, new Rectangle(0, S(16), Width - S(28), S(20)), Accent, TextFormatFlags.Right | TextFormatFlags.NoPrefix);
        using (var top = new LinearGradientBrush(new Rectangle(0, 0, Math.Max(1, Width / 2), 2), Accent, Color.FromArgb(0, Accent), LinearGradientMode.Horizontal))
            g.FillRectangle(top, 1, 0, Width / 2, 2);
        using (var mark = new SolidBrush(Accent)) g.FillPolygon(mark, new PointF[] { new(S(20), S(18)), new(S(24), S(18)), new(S(24), S(34)), new(S(20), S(34)) });
        TextRenderer.DrawText(g, _title, Title, new Point(S(32), S(16)), Theme.Text, TextFormatFlags.NoPrefix);
    }
}

/// <summary>A reading in the status strip: caption, value, unit.</summary>
public sealed class StatTile : Control
{
    readonly string _caption;
    string _value = "—", _unit = "";
    Color _colour = Theme.Text;

    public StatTile(string caption, int width = 112)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        _caption = caption.ToUpperInvariant();
        Size = new Size(S(width), S(58)); Margin = new Padding(0, S(10), S(4), 0); BackColor = Side;
    }

    public void Set(string value, string unit = "", Color? colour = null)
    {
        var c = colour ?? Theme.Text;
        if (value == _value && unit == _unit && c == _colour) return;
        _value = value; _unit = unit; _colour = c; Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        using (var p = new Pen(Edge)) g.DrawLine(p, 0, S(6), 0, Height - S(10));
        TextRenderer.DrawText(g, _caption, Caps, new Point(S(12), S(4)), Dim, TextFormatFlags.NoPrefix);
        var at = new Point(S(10), S(18));
        TextRenderer.DrawText(g, _value, Big, at, _colour, TextFormatFlags.NoPrefix);
        if (_unit.Length > 0)
        {
            var w = TextRenderer.MeasureText(g, _value, Big, Size.Empty, TextFormatFlags.NoPrefix).Width;
            TextRenderer.DrawText(g, _unit, Small, new Point(at.X + w - S(4), S(30)), Dim, TextFormatFlags.NoPrefix);
        }
    }
}

/// <summary>A sidebar entry: icon glyph and name; the selected one is lit with a red bar.</summary>
public sealed class NavButton : Control
{
    readonly string _glyph;
    bool _hot, _on;
    public bool Selected { get => _on; set { _on = value; Invalidate(); } }

    public NavButton(string glyph, string text)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        _glyph = glyph; Text = text; Height = S(46); Dock = DockStyle.Top; Cursor = Cursors.Hand; TabStop = true;
    }

    protected override void OnMouseEnter(EventArgs e) { _hot = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hot = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override bool IsInputKey(Keys k) => k is Keys.Enter or Keys.Space || base.IsInputKey(k);
    protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode is Keys.Enter or Keys.Space) OnClick(EventArgs.Empty); base.OnKeyDown(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Side);
        if (_on)
        {
            using var b = new LinearGradientBrush(ClientRectangle, Color.FromArgb(70, Accent), Color.FromArgb(0, Accent), LinearGradientMode.Horizontal);
            g.FillRectangle(b, ClientRectangle);
            using var bar = new SolidBrush(Accent);
            g.FillRectangle(bar, 0, S(8), S(3), Height - S(16));
        }
        else if (_hot) using (var b = new SolidBrush(Theme.Card)) g.FillRectangle(b, ClientRectangle);
        if (Focused) using (var p = new Pen(Edge) { DashStyle = DashStyle.Dot }) g.DrawRectangle(p, S(2), S(2), Width - S(5), Height - S(5));
        var c = _on ? Theme.Text : _hot ? Theme.Text : Dim;
        TextRenderer.DrawText(g, _glyph, Glyph, new Rectangle(S(18), 0, S(24), Height), _on ? Accent : c, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, Text, Nav, new Rectangle(S(52), 0, Width - S(56), Height), c, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix);
    }
}

/// <summary>Drop-down list whose frame and arrow are painted dark (the system draws them light).</summary>
public sealed class DarkCombo : ComboBox
{
    bool _hot;
    protected override void OnMouseEnter(EventArgs e) { _hot = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hot = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg != 0x000F) return; // WM_PAINT: paint over the frame and the button
        using var g = Graphics.FromHwnd(Handle);
        int w = Width, h = Height, bw = S(26);
        using (var b = new SolidBrush(Raised)) g.FillRectangle(b, w - bw - 1, 1, bw, h - 2);
        using (var p = new Pen(Raised, 2)) g.DrawRectangle(p, 1, 1, w - 3, h - 3);
        using (var p = new Pen(_hot || Focused ? Blend(Accent, Edge, 0.35) : Edge)) g.DrawRectangle(p, 0, 0, w - 1, h - 1);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        float cx = w - bw / 2f - 1, cy = h / 2f, a = S(4);
        using var arrow = new Pen(Enabled ? Theme.Text : Dim, S(1) * 1.5f);
        g.DrawLines(arrow, new PointF[] { new(cx - a, cy - a / 2), new(cx, cy + a / 2), new(cx + a, cy - a / 2) });
    }
}
