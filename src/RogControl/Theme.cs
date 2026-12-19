namespace RogControl;

static class Theme
{
    /// <summary>Display scale (system DPI / 96); set in Program before any control is made.</summary>
    public static float Scale = 1f;
    public static int S(int px) => (int)Math.Round(px * Scale);

    public static readonly Color Back = Color.FromArgb(18, 18, 22);
    public static readonly Color Card = Color.FromArgb(30, 30, 36);
    public static readonly Color Edge = Color.FromArgb(52, 52, 60);
    public static readonly Color Text = Color.FromArgb(230, 230, 235);
    public static readonly Color Dim = Color.FromArgb(150, 150, 160);
    public static readonly Color Accent = Color.FromArgb(255, 46, 77);
    public static readonly Color Good = Color.FromArgb(80, 200, 120);
    public static readonly Font Title = new("Segoe UI Semibold", 11f);
    public static readonly Font Body = new("Segoe UI", 9.5f);
    public static readonly Font Big = new("Segoe UI Semibold", 16f);

    /// <summary>A titled card; controls go in the returned flow panel, top to bottom.</summary>
    public static FlowLayoutPanel MakeCard(Control parent, string title, int col, int row, int rowSpan = 1)
    {
        var outer = new Panel { Dock = DockStyle.Fill, BackColor = Card, Padding = new Padding(14, 10, 14, 10), Margin = new Padding(6) };
        outer.Paint += (_, e) => { using var p = new Pen(Edge); e.Graphics.DrawRectangle(p, 0, 0, outer.Width - 1, outer.Height - 1); };
        var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, BackColor = Card };
        var head = new Label { Text = title.ToUpperInvariant(), Font = Title, ForeColor = Accent, AutoSize = true, Margin = new Padding(0, 0, 0, 8) };
        flow.Controls.Add(head);
        outer.Controls.Add(flow);
        var grid = (TableLayoutPanel)parent;
        grid.Controls.Add(outer, col, row);
        if (rowSpan > 1) grid.SetRowSpan(outer, rowSpan);
        return flow;
    }

    public static Label Lbl(string text, bool dim = false, Font? font = null) =>
        new() { Text = text, AutoSize = true, ForeColor = dim ? Dim : Text, Font = font ?? Body, Margin = new Padding(0, 2, 0, 2) };

    public static Button Btn(string text, EventHandler onClick, int width = 0)
    {
        var b = new Button
        {
            Text = text, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(44, 44, 52), ForeColor = Text,
            Font = Body, AutoSize = true, MinimumSize = new Size(S(width), 0), Padding = new Padding(S(6), S(2), S(6), S(2)),
            Margin = new Padding(0, 3, 6, 3), Cursor = Cursors.Hand,
        };
        b.FlatAppearance.BorderColor = Edge;
        b.Click += onClick;
        return b;
    }

    public static void Selected(Button b, bool on)
    {
        b.BackColor = on ? Accent : Color.FromArgb(44, 44, 52);
        b.FlatAppearance.BorderColor = on ? Accent : Edge;
    }

    public static FlowLayoutPanel Row(params Control[] cs)
    {
        var r = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = new Padding(0, 2, 0, 2), BackColor = Color.Transparent };
        r.Controls.AddRange(cs);
        return r;
    }

    public static ComboBox Combo(IEnumerable<object> items, int width = 160)
    {
        var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = S(width), BackColor = Color.FromArgb(44, 44, 52), ForeColor = Text, FlatStyle = FlatStyle.Flat, Font = Body, Margin = new Padding(0, 3, 6, 3) };
        foreach (var i in items) c.Items.Add(i);
        return c;
    }

    public static CheckBox Chk(string text) =>
        new() { Text = text, AutoSize = true, ForeColor = Text, Font = Body, Margin = new Padding(0, 3, 10, 3) };
}
