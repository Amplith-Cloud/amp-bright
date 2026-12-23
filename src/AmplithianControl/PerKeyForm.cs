using System.Runtime.InteropServices;
using AmplithianControl.Native;
using static AmplithianControl.Theme;

namespace AmplithianControl;

/// <summary>
/// Per-key colours: paint keys on a map of the keyboard and they change at once. "Map keys" lights
/// one LED at a time and records the key you press, so the map shows real key names.
/// </summary>
sealed class PerKeyForm : Form
{
    readonly Settings _s;
    readonly Animator _anim;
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
    readonly TextBox _nameBox = new() { Width = S(180), BackColor = Theme.Raised, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle, Font = Body };
    int _learn = -1;            // LED being identified, -1 when not mapping
    bool _naming;               // the name box has the keyboard; the hook lets keys through
    readonly HashSet<int> _held = new();
    IntPtr _hook;
    LowLevelKeyboardProc? _hookProc;

    public PerKeyForm(Settings s, Animator anim, Icon icon)
    {
        _s = s; _anim = anim;
        this.Text = "Amplithian Control: per-key colours";
        Icon = icon;
        Dress(this);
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

        // Movement: an animation over the painted colours, streamed while the app runs.
        var animBar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, BackColor = Card, Padding = new Padding(10, 0, 10, 8), WrapContents = true };
        var kind = Combo(Enum.GetValues<AnimKind>().Select(k => (object)new Choice<AnimKind>(k, MainForm.AnimName(k))), 300);
        kind.SelectedIndex = Array.IndexOf(Enum.GetValues<AnimKind>(), s.Animation);
        var speed = new Slider { Minimum = 1, Maximum = 10, Value = Math.Clamp(s.AnimSpeed, 1, 10), Width = S(160) };
        var dir = Combo(Enum.GetValues<AnimDirection>().Select(d => (object)new Choice<AnimDirection>(d, DirName(d))), 150);
        dir.SelectedIndex = Array.IndexOf(Enum.GetValues<AnimDirection>(), s.AnimDirection);
        Button animColour = null!;
        animColour = Btn("Wave / chase colour", (_, _) =>
        {
            using var d = new ColorDialog { FullOpen = true, Color = Color.FromArgb(_s.AnimColor) };
            if (d.ShowDialog(this) != DialogResult.OK) return;
            _s.AnimColor = d.Color.ToArgb(); _s.Save();
            animColour.BackColor = d.Color; animColour.ForeColor = Contrast(d.Color);
        });
        animColour.BackColor = Color.FromArgb(s.AnimColor); animColour.ForeColor = Contrast(animColour.BackColor);
        void Moved()
        {
            _s.Animation = ((Choice<AnimKind>)kind.SelectedItem!).Value;
            _s.AnimSpeed = speed.Value;
            _s.AnimDirection = ((Choice<AnimDirection>)dir.SelectedItem!).Value;
            _s.Save();
            Changed();
        }
        kind.SelectedIndexChanged += (_, _) => Moved();
        dir.SelectedIndexChanged += (_, _) => Moved();
        speed.ValueChanged += (_, _) => Moved();
        animBar.Controls.Add(Lbl("Movement", font: Title));
        animBar.Controls.Add(kind);
        animBar.Controls.Add(Lbl("Speed", dim: true));
        animBar.Controls.Add(speed);
        animBar.Controls.Add(Lbl("Direction", dim: true));
        animBar.Controls.Add(dir);
        animBar.Controls.Add(animColour);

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
        Controls.Add(animBar);
        Controls.Add(tools);
        Controls.Add(helpBar);
        Controls.Add(foot);

        ClientSize = new Size(_view.PreferredWidth + S(20), _view.PreferredHeight + S(215));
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
            if (_s.Animation == AnimKind.None) { _anim.Stop(); ok = Aura.SetDirect(_leds); }
            else { _anim.SetBase(_leds); _anim.Layout(_map); _anim.Paused = false; _anim.Start(); ok = true; }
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

    static string DirName(AnimDirection d) => d switch
    {
        AnimDirection.LeftToRight => "Left to right", AnimDirection.RightToLeft => "Right to left",
        AnimDirection.BackToFront => "Back to front", AnimDirection.FrontToBack => "Front to back",
        AnimDirection.Clockwise => "Clockwise", _ => "Anticlockwise",
    };

    sealed record Choice<T>(T Value, string Name) { public override string ToString() => Name; }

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
        _anim.Paused = true; Thread.Sleep(80); // let a frame in flight finish before the mapper lights one LED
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
    const int Cols = LedLayout.Cols;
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

    Rectangle RectOf(int i)
    {
        var (c0, r0, c1, r1) = LedLayout.Cells(i, LedLayout.Bottom(_map));
        int dy = i >= Aura.KeyLeds && i < Aura.BarStart ? Theme.S(10) : 0;
        return new(Pad + c0 * (Cell + Gap), Pad + r0 * (Cell + Gap) + dy, (c1 - c0 + 1) * (Cell + Gap) - Gap, (r1 - r0 + 1) * (Cell + Gap) - Gap);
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
        using var hi = new Pen(Color.White, Theme.S(3));
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        for (int i = 0; i < Aura.TotalLeds; i++)
        {
            if (!Shown_(i)) continue;
            var r = RectOf(i);
            var c = _leds[i];
            bool off = c.R + c.G + c.B < 30;
            // A key cap: angled corners, lit from the top (the colour), darker toward the bottom edge.
            using var cap = Theme.Chamfer(new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1), Theme.S(6), tl: true, br: true);
            var top = off ? Theme.Card : c;
            using (var b = new System.Drawing.Drawing2D.LinearGradientBrush(r, top, Theme.Blend(top, Color.Black, off ? 0.2 : 0.35), System.Drawing.Drawing2D.LinearGradientMode.Vertical))
                g.FillPath(b, cap);
            using (var rim = new Pen(off ? Theme.Edge : Theme.Blend(c, Color.White, 0.35))) g.DrawPath(i == _hi ? hi : rim, cap);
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
