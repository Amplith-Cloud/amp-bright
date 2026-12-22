using System.Runtime.InteropServices;
using RogControl.Native;
using static RogControl.Theme;

namespace RogControl;

/// <summary>
/// Per-key colours: paint keys on a map of the keyboard and they change at once. "Map keys" lights
/// one LED at a time and records the key you press, so the map shows real key names.
/// </summary>
sealed class PerKeyForm : Form
{
    readonly Settings _s;
    readonly KeyMap _map = KeyMap.Load();
    readonly Color[] _leds = new Color[Aura.TotalLeds];
    readonly KeyboardView _view;
    readonly Button _swatch;
    readonly Label _status = Lbl("", dim: true);
    readonly System.Windows.Forms.Timer _send = new() { Interval = 40 };
    bool _dirty;
    Color _paint = Color.Red;
    /// <summary>Raised after colours are sent and saved.</summary>
    public event Action? Applied;

    // Mapping
    readonly Panel _learnBar = new() { Dock = DockStyle.Top, BackColor = Color.FromArgb(44, 24, 30), Visible = false, Padding = new Padding(14, 8, 14, 8) };
    readonly Label _learnText = Lbl("", font: Title);
    readonly TextBox _nameBox = new() { Width = S(180), BackColor = Color.FromArgb(44, 44, 52), ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle, Font = Body };
    int _learn = -1;            // LED being identified, -1 when not mapping
    bool _naming;               // the name box has the keyboard; the hook lets keys through
    readonly HashSet<int> _held = new();
    IntPtr _hook;
    LowLevelKeyboardProc? _hookProc;

    public PerKeyForm(Settings s, Icon icon)
    {
        _s = s;
        this.Text = "ROG Control: per-key colours";
        Icon = icon;
        BackColor = Back; ForeColor = Theme.Text; Font = Body;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.CenterScreen;

        var start = s.PerKey() ?? Enumerable.Repeat(Color.FromArgb(s.AuraColor1), Aura.TotalLeds).ToArray();
        start.CopyTo(_leds, 0);

        _view = new KeyboardView(_map, _leds) { Dock = DockStyle.Fill };
        _view.Paint_ += i => { if (_learn < 0) { _leds[i] = _paint; Changed(); } };
        _view.Pick += i => { if (_learn < 0) SetPaint(_leds[i]); };

        // Tool bar: current colour, palette, fills, mapping.
        var tools = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, BackColor = Card, Padding = new Padding(10, 8, 10, 8), WrapContents = true };
        _swatch = Btn("Colour…", (_, _) => PickColour(), 90);
        tools.Controls.Add(_swatch);
        foreach (var c in new[] { Color.Red, Color.FromArgb(255, 90, 0), Color.Yellow, Color.Lime, Color.Cyan, Color.Blue, Color.FromArgb(150, 0, 255), Color.Magenta, Color.White, Color.Black })
        {
            var b = Btn(c.ToArgb() == Color.Black.ToArgb() ? "Off" : " ", (_, _) => SetPaint(c), 34);
            b.BackColor = c; b.ForeColor = Contrast(c);
            tools.Controls.Add(b);
        }
        tools.Controls.Add(Btn("Fill all", (_, _) => { for (int i = 0; i < _leds.Length; i++) _leds[i] = _paint; Changed(); }));
        tools.Controls.Add(Btn("All off", (_, _) => { Array.Fill(_leds, Color.Black); Changed(); }));
        tools.Controls.Add(Btn(_map.IsMapped ? "Map keys again" : _map.LearnedUpTo >= Aura.BarStart - 1 ? "Map light bar" : (_map.LearnedUpTo >= 0 ? "Continue mapping keys" : "Map keys"), (_, _) => StartLearning()));
        SetPaint(_paint);

        // Mapping bar, shown while mapping.
        var lrow = Row(
            Btn("Nothing lit", (_, _) => LearnAbsent()),
            Btn("Name it:", (_, _) => BeginNaming()), _nameBox,
            Btn("OK", (_, _) => FinishNaming()),
            Btn("Back", (_, _) => { if (_learn > 0) { _learn--; ShowStep(); } }),
            Btn("Stop", (_, _) => StopLearning()));
        var linner = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, AutoSize = true, BackColor = Color.Transparent };
        linner.Controls.Add(_learnText);
        linner.Controls.Add(lrow);
        _learnBar.Controls.Add(linner);
        _learnBar.AutoSize = true;
        _nameBox.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; FinishNaming(); } };
        _nameBox.Enter += (_, _) => BeginNaming();

        var help = Lbl("Click or drag to paint. Right-click a key to pick up its colour. Changes show at once and are kept.", dim: true);
        var foot = new Panel { Dock = DockStyle.Bottom, Height = S(30), BackColor = Card, Padding = new Padding(12, 6, 12, 0) };
        _status.Dock = DockStyle.Fill;
        foot.Controls.Add(_status);
        var helpBar = new Panel { Dock = DockStyle.Bottom, Height = S(26), Padding = new Padding(12, 4, 12, 0) };
        helpBar.Controls.Add(help);

        Controls.Add(_view);
        Controls.Add(_learnBar);
        Controls.Add(tools);
        Controls.Add(helpBar);
        Controls.Add(foot);

        ClientSize = new Size(_view.PreferredWidth + S(20), _view.PreferredHeight + S(170));
        MinimumSize = new Size(S(700), S(420));

        _send.Tick += (_, _) => Flush();
        _send.Start();
        Shown += (_, _) => { Changed(); if (!_map.IsMapped && _map.LearnedUpTo < 0) _status.Text = "Keys are numbered until they are mapped: click \"Map keys\" to name them (about 5 minutes)."; };
    }

    // ------------------------------------------------------------------ painting

    void SetPaint(Color c)
    {
        _paint = c;
        _swatch.BackColor = c; _swatch.ForeColor = Contrast(c);
    }

    void PickColour()
    {
        using var d = new ColorDialog { FullOpen = true, Color = _paint };
        if (d.ShowDialog(this) == DialogResult.OK) SetPaint(d.Color);
    }

    void Changed() { _dirty = true; _view.Invalidate(); }

    void Flush()
    {
        if (!_dirty) return;
        _dirty = false;
        bool ok;
        if (_learn >= 0)
        {
            var frame = new Color[Aura.TotalLeds];
            frame[_learn] = Color.White;
            ok = Aura.SetDirect(frame);
        }
        else
        {
            ok = Aura.SetDirect(_leds);
            if (ok)
            {
                _s.PerKeyActive = true;
                _s.PerKeyColors = _leds.Select(c => c.ToArgb()).ToArray();
                _s.Save();
                Applied?.Invoke();
            }
        }
        if (!ok) { _status.ForeColor = Accent; _status.Text = $"{DateTime.Now:HH:mm:ss}  the keyboard did not accept the colours"; }
        else if (_status.ForeColor == Accent) { _status.ForeColor = Dim; _status.Text = ""; }
    }

    internal static Color Contrast(Color c) => c.R * 0.3 + c.G * 0.59 + c.B * 0.11 > 140 ? Color.Black : Color.White;

    // ------------------------------------------------------------------ mapping

    void StartLearning()
    {
        if (_map.IsMapped)
        {
            if (MessageBox.Show(this, "Map every key again from the start? The current names are replaced as you go.", "Map keys", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
            _map.LearnedUpTo = -1;
        }
        _learn = Math.Max(0, _map.LearnedUpTo + 1);
        _learnBar.Visible = true;
        InstallHook();
        ShowStep();
    }

    void StopLearning()
    {
        RemoveHook();
        _learn = -1; _naming = false;
        _learnBar.Visible = false;
        _view.Highlight = -1;
        _map.Save();
        Changed();
        _status.ForeColor = Dim;
        _status.Text = _map.IsMapped ? "Mapping finished." : $"Mapping stopped at LED {_map.LearnedUpTo + 1}; \"Continue mapping keys\" carries on from there.";
    }

    void ShowStep()
    {
        if (_learn >= Aura.TotalLeds) { _map.LearnedUpTo = Aura.TotalLeds - 1; StopLearning(); return; }
        _naming = false;
        _nameBox.Text = _map.Labels.TryGetValue(_learn, out var n) ? n : "";
        _view.Highlight = _learn;
        string where = _learn < Aura.KeyLeds ? "Press the key that is lit white" : _learn >= Aura.BarStart ? "A light-bar segment is lit white: click \"Name it\" and say where it is (for example \"Top left\")" : "This one is past the keys: look at the logo and lid, then name it";
        _learnText.Text = $"LED {_learn} of {Aura.TotalLeds - 1}.  {where}.   Nothing lit? Click \"Nothing lit\".   Fn, ROG and other keys that don't type: click \"Name it\".";
        _dirty = true;
        ActiveControl = null;
    }

    void Learned(string name)
    {
        // A key can have more than one LED (the space bar does); keep every one.
        _map.Labels[_learn] = name;
        _map.Absent.Remove(_learn);
        _map.LearnedUpTo = Math.Max(_map.LearnedUpTo, _learn);
        _map.Save();
        _learn++;
        ShowStep();
    }

    void LearnAbsent()
    {
        if (_learn < 0) return;
        _map.Labels.Remove(_learn);
        _map.Absent.Add(_learn);
        _map.LearnedUpTo = Math.Max(_map.LearnedUpTo, _learn);
        _map.Save();
        _learn++;
        ShowStep();
    }

    void BeginNaming() { if (_learn < 0) return; _naming = true; _nameBox.Focus(); _nameBox.SelectAll(); }

    void FinishNaming()
    {
        if (_learn < 0) return;
        var name = _nameBox.Text.Trim();
        if (name.Length == 0) { _nameBox.Focus(); return; }
        Learned(name);
    }

    // Keys are read with a low-level hook while mapping, so Win, Alt, Tab, PrtSc and the media keys
    // reach the app instead of Windows; they are swallowed until mapping stops or "Name it" is used.
    void InstallHook()
    {
        if (_hook != IntPtr.Zero) return;
        _hookProc = HookProc;
        _hook = SetWindowsHookEx(13, _hookProc, GetModuleHandle(null), 0);
    }

    void RemoveHook()
    {
        if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
        _held.Clear();
    }

    IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code < 0 || _learn < 0 || _naming || !ContainsFocus && Form.ActiveForm != this) return CallNextHookEx(_hook, code, wParam, lParam);
        var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
        int msg = (int)wParam;
        bool down = msg is 0x100 or 0x104, up = msg is 0x101 or 0x105;
        // Only the first key of a chord counts: the Copilot key sends Win, Shift and F23 together,
        // which on 2026-12-21 filled three LEDs with one press.
        bool first = _held.Count == 0;
        if (down && _held.Add((int)k.vkCode) && first)
        {
            var name = KeyName((int)k.vkCode, (k.flags & 1) != 0);
            BeginInvoke(() => { if (_learn >= 0 && !_naming) Learned(name); });
        }
        if (up) _held.Remove((int)k.vkCode);
        return 1; // swallow
    }

    static string KeyName(int vk, bool extended)
    {
        var k = (Keys)vk;
        if (!extended && k is Keys.Up or Keys.Down or Keys.Left or Keys.Right or Keys.Home or Keys.End or Keys.PageUp or Keys.PageDown or Keys.Insert or Keys.Delete or Keys.Clear)
            return "Num " + Plain(k); // number pad with Num Lock off
        if (k == Keys.Return) return extended ? "Num Enter" : "Enter";
        if (k >= Keys.D0 && k <= Keys.D9) return ((char)vk).ToString();
        if (k >= Keys.A && k <= Keys.Z) return ((char)vk).ToString();
        if (k >= Keys.NumPad0 && k <= Keys.NumPad9) return $"Num {vk - (int)Keys.NumPad0}";
        if (k >= Keys.F1 && k <= Keys.F24) return k.ToString();
        var p = Plain(k);
        if (p != null) return p;
        int ch = (int)(MapVirtualKey((uint)vk, 2) & 0x7FFF);
        return ch > 32 ? ((char)ch).ToString() : k.ToString();
    }

    static string? Plain(Keys k) => k switch
    {
        Keys.Escape => "Esc", Keys.Back => "Backspace", Keys.Tab => "Tab", Keys.Capital => "Caps Lock", Keys.Space => "Space",
        Keys.LShiftKey => "L Shift", Keys.RShiftKey => "R Shift", Keys.LControlKey => "L Ctrl", Keys.RControlKey => "R Ctrl",
        Keys.LMenu => "L Alt", Keys.RMenu => "R Alt", Keys.LWin => "Win", Keys.RWin => "R Win", Keys.Apps => "Menu",
        Keys.Up => "Up", Keys.Down => "Down", Keys.Left => "Left", Keys.Right => "Right",
        Keys.Home => "Home", Keys.End => "End", Keys.PageUp => "PgUp", Keys.PageDown => "PgDn", Keys.Insert => "Ins", Keys.Delete => "Del", Keys.Clear => "5",
        Keys.PrintScreen => "PrtSc", Keys.Scroll => "Scroll Lock", Keys.Pause => "Pause", Keys.NumLock => "Num Lock",
        Keys.Multiply => "Num *", Keys.Add => "Num +", Keys.Subtract => "Num -", Keys.Divide => "Num /", Keys.Decimal => "Num .",
        Keys.VolumeMute => "Mute", Keys.VolumeDown => "Vol -", Keys.VolumeUp => "Vol +",
        Keys.MediaPlayPause => "Play/Pause", Keys.MediaNextTrack => "Next", Keys.MediaPreviousTrack => "Prev", Keys.MediaStop => "Stop",
        _ => null,
    };

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        RemoveHook();
        _map.Save();
        _learn = -1; _dirty = true; Flush(); // put the painted colours back after mapping
        _send.Stop();
        base.OnFormClosed(e);
    }

    delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);
    [StructLayout(LayoutKind.Sequential)] struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public IntPtr extra; }
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, LowLevelKeyboardProc fn, IntPtr mod, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string? name);
    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint type);
}

/// <summary>The LEDs drawn where they sit: keys on the 21-wide grid, the light bar around them as on
/// the laptop (back at the top, front at the bottom), the logo and other zones in a row below.</summary>
sealed class KeyboardView : Control
{
    readonly KeyMap _map;
    readonly Color[] _leds;
    public event Action<int>? Paint_, Pick;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int Highlight { get => _hi; set { _hi = value; Invalidate(); } }
    int _hi = -1, _last = -1;

    static int Cell => Theme.S(50);
    static int Gap => Theme.S(5);
    static int Pad => Theme.S(12);
    const int Cols = Aura.GridWidth + 2; // keys plus a bar column each side
    public int PreferredWidth => Pad * 2 + Cols * (Cell + Gap);
    public int PreferredHeight => Enumerable.Range(0, Aura.TotalLeds).Where(Shown_).Max(i => RectOf(i).Bottom) + Pad;

    public KeyboardView(KeyMap map, Color[] leds)
    {
        _map = map; _leds = leds;
        DoubleBuffered = true;
        BackColor = Theme.Back;
        Font = new Font("Segoe UI", 7.5f);
        Cursor = Cursors.Hand;
    }

    /// <summary>Grid cells c0..c1, r0..r1 (inclusive) as one rectangle.</summary>
    static Rectangle Cells(int c0, int r0, int c1, int r1, int dy = 0) =>
        new(Pad + c0 * (Cell + Gap), Pad + r0 * (Cell + Gap) + dy, (c1 - c0 + 1) * (Cell + Gap) - Gap, (r1 - r0 + 1) * (Cell + Gap) - Gap);

    /// <summary>The last key row that has an LED (row 7 of the grid is empty on the SCAR 18).</summary>
    int LastKeyRow => Enumerable.Range(0, Aura.KeyLeds).Where(Shown_).Select(i => i / Aura.GridWidth).DefaultIfEmpty(7).Max();

    Rectangle RectOf(int i)
    {
        int bottom = LastKeyRow + 2;              // the front edge of the bar, below the keys
        if (i < Aura.KeyLeds) return Cells(i % Aura.GridWidth + 1, i / Aura.GridWidth + 1, i % Aura.GridWidth + 1, i / Aura.GridWidth + 1);
        if (i >= Aura.BarStart)
        {
            int mid = bottom / 2, r = Cols - 1, half = Aura.GridWidth / 2;
            // Segment order as mapped on a G835LXG, 2026-12-21: round the laptop from the right front side.
            var (c0, r0, c1, r1) = (i - Aura.BarStart) switch
            {
                0 => (r, mid + 1, r, bottom - 1),        // Right Front Side
                1 => (r, bottom, r, bottom),             // Right Front Corner
                2 => (half + 2, bottom, r - 1, bottom),  // Right Front
                3 => (1, bottom, half, bottom),          // Left Front
                4 => (0, bottom, 0, bottom),             // Left Front Corner
                5 => (0, mid + 1, 0, bottom - 1),        // Left Front Side
                6 => (0, 1, 0, mid),                     // Left Back Side
                7 => (0, 0, 0, 0),                       // Left Back Corner
                8 => (1, 0, half, 0),                    // Left Back
                9 => (half + 2, 0, r - 1, 0),            // Right Back
                10 => (r, 0, r, 0),                      // Right Back Corner
                _ => (r, 1, r, mid),                     // Right Back Side
            };
            return Cells(c0, r0, c1, r1);
        }
        return Cells(i - Aura.KeyLeds, bottom + 2, i - Aura.KeyLeds, bottom + 2, Theme.S(10)); // logo and other zones
    }

    bool Shown_(int i) => !_map.Absent.Contains(i);

    int HitTest(Point p)
    {
        for (int i = 0; i < Aura.TotalLeds; i++) if (Shown_(i) && RectOf(i).Contains(p)) return i;
        return -1;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        var zonesTop = RectOf(Aura.KeyLeds).Top;
        TextRenderer.DrawText(g, "Logo and other zones.   The ring around the keys is the light bar: back edge at the top, front edge at the bottom.", Theme.Body, new Point(Pad, zonesTop - Theme.S(24)), Theme.Dim);
        using var edge = new Pen(Theme.Edge);
        using var hi = new Pen(Color.White, Theme.S(3));
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        for (int i = 0; i < Aura.TotalLeds; i++)
        {
            if (!Shown_(i)) continue;
            var r = RectOf(i);
            var c = _leds[i];
            bool off = c.R + c.G + c.B < 30;
            using (var b = new SolidBrush(off ? Theme.Card : c)) g.FillRectangle(b, r);
            g.DrawRectangle(i == _hi ? hi : edge, r);
            var name = _map.Name(i);
            using var tb = new SolidBrush(off ? (_map.Labels.ContainsKey(i) ? Theme.Text : Theme.Dim) : PerKeyForm.Contrast(c));
            g.DrawString(name, Font, tb, r, sf);
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        int i = HitTest(e.Location);
        if (i < 0) return;
        if (e.Button == MouseButtons.Right) { Pick?.Invoke(i); return; }
        if (e.Button == MouseButtons.Left) { _last = i; Paint_?.Invoke(i); }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (e.Button != MouseButtons.Left) return;
        int i = HitTest(e.Location);
        if (i >= 0 && i != _last) { _last = i; Paint_?.Invoke(i); }
    }

    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); _last = -1; }
}
