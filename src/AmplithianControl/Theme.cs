using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace AmplithianControl;

/// <summary>Colours, fonts and factory helpers for the dark "gaming" look. The controls themselves are in Controls.cs.</summary>
static class Theme
{
    /// <summary>Display scale (system DPI / 96); set in Program before any control is made.</summary>
    public static float Scale = 1f;
    public static int S(int px) => (int)Math.Round(px * Scale);

    public static readonly Color Back = Color.FromArgb(10, 10, 13);     // window
    public static readonly Color Side = Color.FromArgb(15, 15, 19);     // sidebar, header, footer
    public static readonly Color Card = Color.FromArgb(21, 21, 27);
    public static readonly Color Raised = Color.FromArgb(34, 34, 42);   // buttons, inputs
    public static readonly Color Edge = Color.FromArgb(46, 46, 56);
    public static readonly Color Text = Color.FromArgb(238, 238, 242);
    public static readonly Color Dim = Color.FromArgb(138, 138, 150);
    public static readonly Color Accent = Color.FromArgb(255, 28, 60);
    public static readonly Color AccentDeep = Color.FromArgb(110, 8, 26);
    public static readonly Color Good = Color.FromArgb(64, 214, 128);
    public static readonly Color Warn = Color.FromArgb(255, 168, 38);

    static readonly HashSet<string> Families = new InstalledFontCollection().Families.Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
    static string Fam(params string[] names) => names.FirstOrDefault(Families.Contains) ?? "Segoe UI";
    static readonly string Display = Fam("Bahnschrift SemiBold", "Bahnschrift", "Segoe UI Semibold");
    static readonly string Plain = Fam("Bahnschrift", "Segoe UI");
    public static readonly string IconFont = Fam("Segoe Fluent Icons", "Segoe MDL2 Assets");

    public static readonly Font Body = new("Segoe UI", 9.5f);
    public static readonly Font Small = new("Segoe UI", 8.5f);
    public static readonly Font Caps = new(Plain, 8f);                  // captions, drawn upper-case
    public static readonly Font Title = new(Display, 11f);              // card titles
    public static readonly Font Nav = new(Plain, 10.5f);
    public static readonly Font Big = new(Display, 18f);                // readings
    public static readonly Font Head = new(Display, 20f);               // page titles
    public static readonly Font Glyph = new(IconFont, 12f);

    public static Color Blend(Color a, Color b, double t) =>
        Color.FromArgb(a.A, (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
    public static Color Contrast(Color c) => c.R * 0.3 + c.G * 0.59 + c.B * 0.11 > 140 ? Color.Black : Color.White;

    /// <summary>A rectangle with chosen corners cut at 45 degrees.</summary>
    public static GraphicsPath Chamfer(RectangleF r, float cut, bool tl = false, bool tr = false, bool br = false, bool bl = false)
    {
        var p = new GraphicsPath();
        p.AddLines(new[]
        {
            new PointF(r.Left + (tl ? cut : 0), r.Top), new PointF(r.Right - (tr ? cut : 0), r.Top),
            new PointF(r.Right, r.Top + (tr ? cut : 0)), new PointF(r.Right, r.Bottom - (br ? cut : 0)),
            new PointF(r.Right - (br ? cut : 0), r.Bottom), new PointF(r.Left + (bl ? cut : 0), r.Bottom),
            new PointF(r.Left, r.Bottom - (bl ? cut : 0)), new PointF(r.Left, r.Top + (tl ? cut : 0)),
        });
        p.CloseFigure();
        return p;
    }

    public static GraphicsPath Pill(RectangleF r)
    {
        var p = new GraphicsPath(); float d = r.Height;
        p.AddArc(r.Left, r.Top, d, d, 90, 180);
        p.AddArc(r.Right - d, r.Top, d, d, 270, 180);
        p.CloseFigure();
        return p;
    }

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr hwnd, string app, string? idList);
    /// <summary>Dark scroll bars on a scrolling panel.</summary>
    public static void DarkScroll(Control c) => c.HandleCreated += (_, _) => SetWindowTheme(c.Handle, "DarkMode_Explorer", null);

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    static int Ref(Color c) => c.R | c.G << 8 | c.B << 16;

    /// <summary>Window colours, font, and a dark title bar (Windows 11 also takes the caption and border colours).</summary>
    public static void Dress(Form f)
    {
        f.BackColor = Back; f.ForeColor = Text; f.Font = Body;
        f.HandleCreated += (_, _) =>
        {
            foreach (var (attr, v) in new[] { (20, 1), (35, Ref(Side)), (36, Ref(Text)), (34, Ref(AccentDeep)) })
            { int x = v; DwmSetWindowAttribute(f.Handle, attr, ref x, 4); }
        };
    }

    static Icon? _icon;
    /// <summary>The app's icon, drawn here: an angled dark plate with a red slash.</summary>
    public static Icon AppIcon()
    {
        if (_icon != null) return _icon;
        using var bmp = new Bitmap(64, 64);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var plate = Chamfer(new RectangleF(3, 3, 58, 58), 16, tl: true, br: true);
            using (var b = new SolidBrush(Color.FromArgb(24, 24, 30))) g.FillPath(b, plate);
            using (var p = new Pen(Accent, 4)) g.DrawPath(p, plate);
            using var red = new SolidBrush(Accent);
            g.FillPolygon(red, new PointF[] { new(14, 47), new(33, 17), new(47, 17), new(28, 47) });
            g.FillPolygon(red, new PointF[] { new(34, 47), new(40, 38), new(51, 38), new(45, 47) });
        }
        return _icon = Icon.FromHandle(bmp.GetHicon());
    }

    // ------------------------------------------------------------------ factories

    public static Label Lbl(string text, bool dim = false, Font? font = null) =>
        new() { Text = text, AutoSize = true, ForeColor = dim ? Dim : Text, Font = font ?? Body, Margin = new Padding(0, S(3), 0, S(3)), BackColor = Color.Transparent };

    public static GameButton Btn(string text, EventHandler onClick, int width = 0, int height = 0)
    {
        var b = new GameButton
        {
            Text = text, BackColor = Raised, ForeColor = Text, Font = Body, AutoSize = true,
            MinimumSize = new Size(S(width), height > 0 ? S(height) : S(32)), Padding = new Padding(S(10), S(2), S(10), S(2)),
            Margin = new Padding(0, S(4), S(8), S(4)), Cursor = Cursors.Hand,
        };
        b.FlatAppearance.BorderColor = Edge;
        b.Click += onClick;
        return b;
    }

    /// <summary>The button for the thing a card is for: red outline.</summary>
    public static GameButton Primary(string text, EventHandler onClick, int width = 0)
    {
        var b = Btn(text, onClick, width);
        b.FlatAppearance.BorderColor = Accent;
        b.Font = new Font(Display, 10f);
        return b;
    }

    public static void Selected(Button b, bool on)
    {
        b.BackColor = on ? AccentDeep : Raised;
        b.FlatAppearance.BorderColor = on ? Accent : Edge;
        b.Invalidate();
    }

    public static FlowLayoutPanel Row(params Control[] cs)
    {
        var r = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = new Padding(0, S(2), 0, S(2)), BackColor = Color.Transparent };
        r.Controls.AddRange(cs);
        return r;
    }

    /// <summary>A label of fixed width so the controls after it line up.</summary>
    public static Label Field(string text, int width = 110)
    {
        var l = Lbl(text, dim: true);
        l.AutoSize = false; l.Size = new Size(S(width), S(32)); l.TextAlign = ContentAlignment.MiddleLeft; l.Margin = new Padding(0, S(4), S(4), S(4));
        return l;
    }

    public static ComboBox Combo(IEnumerable<object> items, int width = 160)
    {
        var c = new DarkCombo
        {
            DropDownStyle = ComboBoxStyle.DropDownList, Width = S(width), BackColor = Raised, ForeColor = Text, FlatStyle = FlatStyle.Flat, Font = Body,
            Margin = new Padding(0, S(6), S(8), S(4)), DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = S(22),
        };
        c.DrawItem += (_, e) =>
        {
            if (e.Index < 0) return;
            bool hot = (e.State & DrawItemState.Selected) != 0 && (e.State & DrawItemState.ComboBoxEdit) == 0;
            using (var b = new SolidBrush(hot ? AccentDeep : Raised)) e.Graphics.FillRectangle(b, e.Bounds);
            var r = e.Bounds; r.X += S(6); r.Width -= S(6);
            TextRenderer.DrawText(e.Graphics, c.GetItemText(c.Items[e.Index]), c.Font, r, c.Enabled ? Text : Dim,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        };
        foreach (var i in items) c.Items.Add(i);
        return c;
    }

    public static Toggle Chk(string text) => new() { Text = text, Font = Body, ForeColor = Text, Margin = new Padding(0, S(5), S(12), S(5)) };

    /// <summary>A card in a page grid; controls go in the returned flow, top to bottom.</summary>
    public static FlowLayoutPanel CardIn(TableLayoutPanel grid, string title, int col, int row, int colSpan = 1)
    {
        var card = new CardPanel(title);
        grid.Controls.Add(card, col, row);
        if (colSpan > 1) grid.SetColumnSpan(card, colSpan);
        return card.Content;
    }
}

/// <summary>Dark colours for the tray menu.</summary>
sealed class DarkMenuColors : ProfessionalColorTable
{
    public override Color ToolStripDropDownBackground => Theme.Card;
    public override Color ImageMarginGradientBegin => Theme.Card;
    public override Color ImageMarginGradientMiddle => Theme.Card;
    public override Color ImageMarginGradientEnd => Theme.Card;
    public override Color MenuBorder => Theme.Edge;
    public override Color MenuItemBorder => Theme.Accent;
    public override Color MenuItemSelected => Theme.AccentDeep;
    public override Color MenuItemSelectedGradientBegin => Theme.AccentDeep;
    public override Color MenuItemSelectedGradientEnd => Theme.AccentDeep;
    public override Color SeparatorDark => Theme.Edge;
    public override Color SeparatorLight => Theme.Card;
}
