using System.Diagnostics;
using Microsoft.Win32;
using AmplithianControl.Native;
using static AmplithianControl.Theme;
using Timer = System.Windows.Forms.Timer;

namespace AmplithianControl;

/// <summary>Every laptop setting on one screen.</summary>
public sealed class MainForm : Form
{
    readonly AtkAcpi _acpi = new();
    readonly Settings _s = Settings.Load();
    readonly Timer _tick = new() { Interval = 2000 };
    readonly NotifyIcon _tray = new();
    readonly Label _status = Lbl("", dim: true);
    bool _muxPending;

    // status strip
    readonly StatTile _tCpu = new("CPU"), _tGpu = new("GPU"), _tCpuFan = new("CPU fan", 120), _tGpuFan = new("GPU fan", 120),
        _tMidFan = new("Mid fan", 120), _tMode = new("Mode", 128), _tGpuMode = new("GPU mode", 128), _tCharge = new("Charge limit", 120);
    // performance
    readonly Dictionary<int, Button> _perf = new();
    readonly Label _perfNow = Lbl("", dim: true);
    // gpu
    readonly Label _gpuNow = Lbl("", font: Theme.Title);
    readonly Button _eco, _std, _ult;
    // display
    readonly ComboBox _hz = Combo(Array.Empty<object>(), 120);
    readonly Toggle _overdrive = Chk("Panel overdrive (faster pixel response)");
    readonly ComboBox _miniLed = Combo(new object[] { "Mode 0", "Mode 1", "Mode 2" }, 120);
    readonly Toggle _bootSound = Chk("Boot sound");
    string? _displayDev;
    // battery
    readonly Slider _limit = new() { Minimum = 40, Maximum = 100, Step = 5, Ticks = true, Width = S(360) };
    readonly Label _limitNow = Lbl("", font: Big);
    // lighting
    readonly ComboBox _mode = Combo(Enum.GetValues<AuraMode>().Cast<object>(), 170);
    readonly ComboBox _speed = Combo(Enum.GetValues<AuraSpeed>().Cast<object>(), 120);
    readonly Button _c1, _c2;
    readonly Slider _bright = new() { Minimum = 0, Maximum = 3, Step = 1, Ticks = true, Width = S(220) };
    readonly Toggle[,] _power = new Toggle[4, 4];
    // system
    readonly Toggle _autostart = Chk("Start with Windows (in the tray, settings applied)");
    readonly Label _ac = Lbl("", dim: true);
    // pages
    readonly Panel _pages = new() { Dock = DockStyle.Fill, BackColor = Back };
    readonly Dictionary<string, (NavButton nav, Panel page)> _nav = new();

    public MainForm(bool startInTray)
    {
        _lid.Lights.Keys = _s.LidLightsKeys; _lid.Lights.Style = _s.LidLights;
        _anim = new Animator(_s, _lid.Lights);
        Text = "Amplithian Control — Strix SCAR 18";
        Dress(this);
        AutoScaleMode = AutoScaleMode.None;
        var wa = Screen.PrimaryScreen!.WorkingArea; // sizes scale with the display, capped to the screen
        ClientSize = new Size(Math.Min(S(1240), wa.Width * 95 / 100), Math.Min(S(780), wa.Height * 92 / 100));
        MinimumSize = new Size(Math.Min(S(1000), wa.Width * 9 / 10), Math.Min(S(640), wa.Height * 9 / 10));
        StartPosition = FormStartPosition.CenterScreen;
        Icon = AppIcon();

        // ---- Performance
        var perf = Page("perf", "", "Performance", "How hard the CPU and GPU may run, and how loud the fans get.");
        var modes = CardIn(perf, "Operating mode", 0, 1, colSpan: 2);
        var row = Row();
        foreach (var (name, v, what) in new[] { ("Silent", 2, "Quiet fans, lower power"), ("Balanced", 0, "Everyday use"), ("Turbo", 1, "Full power, fans loud") })
        {
            var b = Btn($"{name.ToUpperInvariant()}\n{what}", (_, _) => SetPerf(v), 190, 74);
            b.Font = Theme.Nav;
            _perf[v] = b; row.Controls.Add(b);
        }
        modes.Controls.Add(row);
        modes.Controls.Add(_perfNow);
        modes.Controls.Add(Lbl("Also in the tray menu: right-click the icon by the clock.", dim: true));

        // ---- GPU
        var gpuP = Page("gpu", "", "Graphics", "Which GPU runs, and which one drives the built-in panel.");
        var gpu = CardIn(gpuP, "GPU mode", 0, 1, colSpan: 2);
        gpu.Controls.Add(_gpuNow);
        _eco = Btn("ECO\nNVIDIA GPU off, longest battery", (_, _) => GpuEco(), 230, 74);
        _std = Btn("STANDARD\nHybrid; NVIDIA wakes when needed", (_, _) => GpuStandard(), 230, 74);
        _ult = Btn("ULTIMATE\nNVIDIA drives the panel (MUX)", (_, _) => GpuUltimate(), 230, 74);
        foreach (var b in new[] { _eco, _std, _ult }) b.Font = Theme.Nav;
        gpu.Controls.Add(Row(_eco, _std, _ult));
        gpu.Controls.Add(Lbl("Switching to or from Ultimate changes the display MUX and takes effect after a restart.", dim: true));

        var nv = CardIn(gpuP, "NVIDIA GPU", 0, 2, colSpan: 2);
        foreach (var t in _nvTiles) t.BackColor = Theme.Card;
        nv.Controls.Add(Row(_nvTiles));
        nv.Controls.Add(_nvNote);

        // ---- Display
        var dispP = Page("display", "", "Display", "The built-in panel.");
        var disp = CardIn(dispP, "Panel", 0, 1);
        disp.Controls.Add(Row(Field("Refresh rate"), _hz, Primary("Apply", (_, _) => SetHz())));
        disp.Controls.Add(Row(Field("Mini LED"), _miniLed));
        disp.Controls.Add(_overdrive);
        _overdrive.CheckedChanged += (_, _) => { if (!_loading) Report(_acpi.Set(AtkAcpi.PanelOverdrive, _overdrive.Checked ? 1 : 0), "Panel overdrive"); };
        _miniLed.SelectedIndexChanged += (_, _) => { if (!_loading) Report(_acpi.Set(AtkAcpi.MiniLed, _miniLed.SelectedIndex), "Mini LED"); };

        // ---- Battery
        var battP = Page("battery", "", "Battery", "Stop charging early to slow the battery's wear when the laptop is mostly plugged in.");
        var batt = CardIn(battP, "Charge limit", 0, 1, colSpan: 2);
        batt.Controls.Add(_limitNow);
        _limit.Scroll += (_, _) => _limitNow.Text = $"{_limit.Value}%";
        batt.Controls.Add(Row(Lbl("40%", dim: true), _limit, Lbl("100%", dim: true)));
        batt.Controls.Add(Row(Primary("Apply", (_, _) => SetLimit(_limit.Value), 96), Btn("60%", (_, _) => SetLimit(60), 64), Btn("80%", (_, _) => SetLimit(80), 64), Btn("100%", (_, _) => SetLimit(100), 64)));
        batt.Controls.Add(Lbl("60–80% suits a laptop that lives on the charger; 100% before a day away from it.", dim: true));

        // ---- Lighting
        var lightP = Page("lighting", "", "Lighting", "Keyboard, light bar and logo.");
        var src = CardIn(lightP, "Keyboard shows", 0, 1, colSpan: 2);
        _useFx.Click += (_, _) => UseFirmware();
        _usePk.Click += (_, _) => UsePerKey();
        src.Controls.Add(Row(_useFx, _usePk));
        src.Controls.Add(_perKeyNow);
        src.Controls.Add(Row(Field("Brightness"), Lbl("Off", dim: true), _bright, Lbl("High", dim: true)));
        src.Controls.Add(Lbl("Brightness covers the whole keyboard and light bar, whichever of the two is showing.", dim: true));
        _bright.Scroll += (_, _) => SetBrightness(_bright.Value);
        var fx = CardIn(lightP, "Firmware effect", 0, 2);
        _fxCard = (CardPanel)fx.Parent!;
        fx.Controls.Add(Lbl("Runs on the keyboard itself: no CPU, and it keeps\ngoing when this app is closed.", dim: true));
        fx.Controls.Add(Row(Field("Effect"), _mode));
        fx.Controls.Add(Row(Field("Speed"), _speed));
        _c1 = Btn("Colour 1", (_, _) => PickColour(1), 100);
        _c2 = Btn("Colour 2", (_, _) => PickColour(2), 100);
        fx.Controls.Add(Row(Field("Colours"), _c1, _c2));
        fx.Controls.Add(Row(Field(""), Primary("Apply effect", (_, _) => ApplyEffect(), 140)));
        fx.Controls.Add(Row(Field(""), Btn("Lights on (reset)", (_, _) => LightsOn())));
        fx.Controls.Add(Lbl("Reset: every light allowed in every state, full brightness, this effect.", dim: true));

        var pk = CardIn(lightP, "Per-key colours", 1, 2);
        _pkCard = (CardPanel)pk.Parent!;
        pk.Controls.Add(Lbl("Paint each key and the light bar, and add movement:\nCloud, Swirl, Rainbow sweep, Colour wave, Breathe, Bar chase.", dim: true));
        pk.Controls.Add(Primary("Open per-key editor…", (_, _) => OpenPerKey(), 200));
        pk.Controls.Add(Lbl("Movement is drawn by this app at 30 frames a second\n(about 0.2% of the CPU). Applying a firmware effect\nswitches to it; painting in the editor switches here.", dim: true));

        var pw = CardIn(lightP, "Lights in each power state", 0, 3, colSpan: 2);
        var pg = new TableLayoutPanel { ColumnCount = 5, RowCount = 5, AutoSize = true, BackColor = Theme.Card, Margin = new Padding(0, S(2), 0, S(6)) };
        string[] states = { "Boot", "Awake", "Sleep", "Shutdown" }, zones = { "Keyboard", "Light bar", "Logo", "Rear" };
        pg.Controls.Add(Lbl(""), 0, 0);
        for (int c = 0; c < 4; c++) { var h = Lbl(states[c].ToUpperInvariant(), dim: true, font: Caps); h.Margin = new Padding(S(18), S(4), S(18), S(4)); pg.Controls.Add(h, c + 1, 0); }
        for (int z = 0; z < 4; z++)
        {
            var zl = Lbl(zones[z]); zl.Margin = new Padding(0, S(6), S(24), S(6));
            pg.Controls.Add(zl, 0, z + 1);
            for (int c = 0; c < 4; c++) { _power[z, c] = new Toggle { Margin = new Padding(S(18), S(4), S(18), S(4)) }; pg.Controls.Add(_power[z, c], c + 1, z + 1); }
        }
        pw.Controls.Add(pg);
        pw.Controls.Add(Primary("Apply power states", (_, _) => ApplyPower(), 170));
        pw.Controls.Add(Lbl("On this laptop Windows sleep turns every light off whatever is set here. Closing the lid (set to do nothing)\nuses the Sleep column: with the light bar's Sleep on, the bar, logo and lid panel pulse and per-key colours stop.", dim: true));

        // ---- AniMe Vision (the lid)
        (_lidEditor = new LidEditor(_s, _lid, Report)).Attach(Page("lid", "\uE7F4", "AniMe Vision", "The lid's LED panel: draw, import and play animations on it."));

        // ---- System
        var sysP = Page("system", "", "System", "Start-up, sounds, and Armoury Crate.");
        var start = CardIn(sysP, "Start-up", 0, 1);
        start.Controls.Add(_autostart);
        _autostart.CheckedChanged += (_, _) => { if (!_loading) SetAutostart(_autostart.Checked); };
        start.Controls.Add(_bootSound);
        _bootSound.CheckedChanged += (_, _) => { if (!_loading) Report(_acpi.Set(AtkAcpi.BootSound, _bootSound.Checked ? 1 : 0), "Boot sound"); };
        var acC = CardIn(sysP, "Armoury Crate", 1, 1);
        acC.Controls.Add(_ac);
        acC.Controls.Add(Btn("Restore Armoury Crate…", (_, _) => RestoreArmouryCrate()));
        var about = CardIn(sysP, "About", 0, 2, colSpan: 2);
        about.Controls.Add(Lbl($"Amplithian Control {Application.ProductVersion.Split('+')[0]}  ·  not made or endorsed by ASUS  ·  GPL-3.0", dim: true));
        about.Controls.Add(Row(Btn("Open log folder", (_, _) => OpenLogFolder()), Btn("Settings folder", (_, _) => OpenSettingsFolder())));

        // ---- Frame: status strip on top, sidebar on the left, the page, a status line at the bottom.
        var side = new Panel { Dock = DockStyle.Left, Width = S(210), BackColor = Side, Padding = new Padding(0, S(12), 0, 0) };
        side.Paint += (_, e) => { using var p = new Pen(Edge); e.Graphics.DrawLine(p, side.Width - 1, 0, side.Width - 1, side.Height); };
        foreach (var key in new[] { "system", "lid", "lighting", "battery", "display", "gpu", "perf" }) side.Controls.Add(_nav[key].nav); // Dock=Top stacks in reverse

        var strip = new Panel { Dock = DockStyle.Top, Height = S(80), BackColor = Side };
        strip.Paint += (_, e) => PaintStrip(e.Graphics, strip);
        var tiles = new FlowLayoutPanel { Dock = DockStyle.Fill, BackColor = Side, WrapContents = false, Padding = new Padding(S(6), 0, 0, 0) };
        tiles.Controls.AddRange(new Control[] { _tCpu, _tGpu, _tCpuFan, _tGpuFan, _tMidFan, _tMode, _tGpuMode, _tCharge });
        var brand = new Panel { Dock = DockStyle.Left, Width = S(210), BackColor = Side };
        brand.Paint += (_, e) => PaintBrand(e.Graphics);
        strip.Controls.Add(tiles);
        strip.Controls.Add(brand);
        strip.Resize += (_, _) => strip.Invalidate();

        var foot = new Panel { Dock = DockStyle.Bottom, Height = S(30), BackColor = Side, Padding = new Padding(S(14), S(6), S(14), 0) };
        foot.Paint += (_, e) => { using var p = new Pen(Edge); e.Graphics.DrawLine(p, 0, 0, foot.Width, 0); };
        _status.Text = "Ready";
        foot.Controls.Add(_status);

        Controls.Add(_pages);
        Controls.Add(side);
        Controls.Add(foot);
        Controls.Add(strip);
        ShowPage(_nav.ContainsKey(_s.Page ?? "") ? _s.Page! : "lighting");

        _tray.Icon = Icon; _tray.Text = "Amplithian Control"; _tray.Visible = true;
        _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowFromTray(); }; // the right button opens the menu
        _tray.ContextMenuStrip = new ContextMenuStrip { Renderer = new ToolStripProfessionalRenderer(new DarkMenuColors()), BackColor = Theme.Card, ForeColor = Theme.Text, Font = Body };
        foreach (var (name, v) in new[] { ("Silent", 2), ("Balanced", 0), ("Turbo", 1) })
            _tray.ContextMenuStrip.Items.Add(name, null, (_, _) => SetPerf(v));
        _tray.ContextMenuStrip.Items.Add("-");
        _tray.ContextMenuStrip.Items.Add("Open", null, (_, _) => ShowFromTray());
        _tray.ContextMenuStrip.Items.Add("Quit", null, (_, _) => _ = Quit());
        foreach (ToolStripItem i in _tray.ContextMenuStrip.Items) i.ForeColor = Theme.Text;

        Microsoft.Win32.SystemEvents.PowerModeChanged += (_, e) =>
        {
            Log.Write($"power: {e.Mode}");
            if (e.Mode == Microsoft.Win32.PowerModes.Suspend) _anim.Paused = _lid.Asleep = true;
            if (e.Mode == Microsoft.Win32.PowerModes.Resume) BeginInvoke(() => { _anim.Paused = false; ApplySavedLighting(); _lid.Reinit(); _lid.Asleep = false; });
        };
        // Animation holds still while the screen is locked: nobody is looking, and it saves power.
        Microsoft.Win32.SystemEvents.SessionSwitch += (_, e) =>
        {
            Log.Write($"session: {e.Reason}");
            if (e.Reason == Microsoft.Win32.SessionSwitchReason.SessionLock) _anim.Paused = _lid.Locked = true;
            if (e.Reason == Microsoft.Win32.SessionSwitchReason.SessionUnlock) { _anim.Paused = _lid.Locked = false; _anim.Resync(); }
        };
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (_, _) => Log.Write("display settings changed");
        _tick.Tick += (_, _) => { Poll(); KeepAnimating(); KeepLid(); };
        Log.Write($"started{(startInTray ? " in the tray" : "")}");
        LoadState();
        // Saved settings go to the laptop on every start, not only at sign-in: started any other way
        // (after an update, or by hand) the keyboard otherwise kept the old copy's last frame, frozen.
        ApplySaved();
        _hideAtStart = startInTray;
        if (!startInTray && Environment.GetCommandLineArgs().Contains("--perkey")) Shown += (_, _) => OpenPerKey();
        _tick.Start();
    }

    /// <summary>A page: heading, a line under it, and a two-column grid of cards from row 1 down.</summary>
    TableLayoutPanel Page(string key, string glyph, string title, string sub)
    {
        var page = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Back, Padding = new Padding(S(20), S(16), S(20), S(16)), Visible = false };
        DarkScroll(page);
        var grid = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, BackColor = Back };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        var head = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, BackColor = Back, Margin = new Padding(S(8), 0, 0, S(8)) };
        var h = Lbl(title, font: Head); h.Margin = Padding.Empty;
        head.Controls.Add(h);
        head.Controls.Add(Lbl(sub, dim: true));
        grid.Controls.Add(head, 0, 0);
        grid.SetColumnSpan(head, 2);
        page.Controls.Add(grid);
        _pages.Controls.Add(page);
        var nav = new NavButton(glyph, title);
        nav.Click += (_, _) => ShowPage(key);
        _nav[key] = (nav, page);
        return grid;
    }

    void ShowPage(string key)
    {
        foreach (var (k, (nav, page)) in _nav) { nav.Selected = k == key; page.Visible = k == key; }
        if (_s.Page != key) { _s.Page = key; _s.Save(); }
    }

    void PaintBrand(Graphics g)
    {
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        int x = S(18), y = S(20);
        using var red = new SolidBrush(Accent);
        g.FillPolygon(red, new PointF[] { new(x, y + S(30)), new(x + S(13), y + S(8)), new(x + S(22), y + S(8)), new(x + S(9), y + S(30)) });
        g.FillPolygon(red, new PointF[] { new(x + S(13), y + S(30)), new(x + S(17), y + S(24)), new(x + S(25), y + S(24)), new(x + S(21), y + S(30)) });
        TextRenderer.DrawText(g, "AMPLITHIAN", Theme.Title, new Point(x + S(34), y + S(2)), Theme.Text, TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, "CONTROL  ·  SCAR 18", Caps, new Point(x + S(35), y + S(24)), Dim, TextFormatFlags.NoPrefix);
    }

    static void PaintStrip(Graphics g, Control strip)
    {
        int y = strip.Height - S(2);
        using var line = new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(0, y, Math.Max(1, strip.Width), S(2)), Accent, Color.FromArgb(0, Accent), System.Drawing.Drawing2D.LinearGradientMode.Horizontal);
        g.FillRectangle(line, 0, y, strip.Width, S(2));
    }

    static void OpenLogFolder() => Process.Start("explorer.exe", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AmplithianControl"));
    static void OpenSettingsFolder() => Process.Start("explorer.exe", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AmplithianControl"));

    bool _loading, _quit;
    readonly LidEditor _lidEditor;
    PerKeyForm? _perKey;
    readonly Animator _anim;
    readonly LidPlayer _lid = new();
    readonly Label _perKeyNow = Lbl("", dim: true);
    // NVIDIA readings (Native/Nvml.cs): the strip's GPU temperature and the Graphics page's card
    readonly Nvml _nv = new();
    string _gpuMode = "unknown";
    readonly StatTile _nvTemp = new("Temperature", 130), _nvPower = new("Power", 130), _nvClock = new("Clock", 130),
        _nvMem = new("VRAM clock", 140), _nvLoad = new("Load", 110), _nvVram = new("VRAM used", 150);
    StatTile[] _nvTiles => new[] { _nvTemp, _nvPower, _nvClock, _nvMem, _nvLoad, _nvVram };
    readonly Label _nvNote = Lbl("", dim: true);
    readonly Radio _useFx = new() { Text = "Firmware effect", Font = Theme.Nav, ForeColor = Theme.Text, Margin = new Padding(0, S(4), S(36), S(4)) };
    readonly Radio _usePk = new() { Text = "Per-key colours", Font = Theme.Nav, ForeColor = Theme.Text, Margin = new Padding(0, S(4), S(12), S(4)) };
    CardPanel? _fxCard, _pkCard;

    // Minimise = tray, by hiding the window. The taskbar button is never switched off: changing
    // ShowInTaskbar rebuilds the window, and every rebuild while minimised or hidden went wrong
    // (a stack overflow once, then a window left minimised with no button, so it looked gone).
    // A hidden window has no taskbar button anyway.
    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (WindowState == FormWindowState.Minimized && Visible && !_restoring) BeginInvoke(Hide);
    }
    bool _restoring, _hideAtStart;

    // Started with --tray: the window is made but not shown until the tray asks for it.
    protected override void SetVisibleCore(bool value)
    {
        if (_hideAtStart) { _hideAtStart = false; if (!IsHandleCreated) CreateHandle(); value = false; }
        base.SetVisibleCore(value);
    }

    // Lid opened: the firmware may have run its own sleep lighting while it was shut, which takes the
    // keyboard out of per-key mode. Switch it back then, not on a timer (that blinked the light bar).
    static readonly Guid LidSwitch = new("BA3E0F4D-B817-4094-A2D1-D56379E6A0F3");
    IntPtr _lidNote;
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        var g = LidSwitch;
        _lidNote = RegisterPowerSettingNotification(Handle, ref g, 0);
    }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0218 /* WM_POWERBROADCAST */ && (int)m.WParam == 0x8013 /* PBT_POWERSETTINGCHANGE */ && m.LParam != IntPtr.Zero)
        {
            var g = System.Runtime.InteropServices.Marshal.PtrToStructure<Guid>(m.LParam);
            if (g == LidSwitch)
            {
                int open = System.Runtime.InteropServices.Marshal.ReadInt32(m.LParam, 20); // after the GUID and DataLength
                Log.Write($"lid switch: {(open != 0 ? "open" : "closed")}");
                if (open != 0) LidOpened();
            }
        }
        base.WndProc(ref m);
    }
    void LidOpened()
    {
        if (_s.PerKeyActive) _anim.Resync();
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr RegisterPowerSettingNotification(IntPtr h, ref Guid g, int flags);

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_quit && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); return; } // close = tray
        _tray.Visible = false;
        _anim.Stop();
        _lid.Stop();
        _nv.Dispose();
        base.OnFormClosing(e);
    }

    /// <summary>Quit from the tray menu; unsaved lid work is asked about first, with the window in view.</summary>
    async Task Quit()
    {
        if (_asking) { Activate(); return; }
        _asking = true;
        try
        {
            if (_lidEditor.HasUnsaved) { ShowFromTray(); ShowPage("lid"); }
            if (!await _lidEditor.MayQuit()) return;
        }
        finally { _asking = false; }
        _quit = true;
        Close();
    }
    bool _asking;

    void ShowFromTray()
    {
        _restoring = true;
        try
        {
            Show();
            // A window hidden while minimised comes back minimised: restore it outright.
            if (IsIconic(Handle)) ShowWindow(Handle, 9 /* SW_RESTORE */);
            WindowState = FormWindowState.Normal;
        }
        finally { _restoring = false; }
        Activate();
        SetForegroundWindow(Handle);
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);

    void Report(bool ok, string what)
    {
        _status.ForeColor = ok ? Good : Accent;
        _status.Text = $"{DateTime.Now:HH:mm:ss}  {what}: {(ok ? "done" : "the laptop did not accept it")}";
    }

    // ------------------------------------------------------------------ state

    void LoadState()
    {
        _loading = true;
        if (!_acpi.IsOpen) Report(false, "ASUS System Control Interface (ATKACPI) could not be opened");
        RefreshPerf(); RefreshGpu();

        var d = Display.Primary();
        if (d is { } dd)
        {
            _displayDev = dd.device;
            foreach (var r in dd.rates) _hz.Items.Add($"{r} Hz");
            _hz.SelectedItem = $"{dd.current} Hz";
        }
        _overdrive.Checked = _acpi.Get(AtkAcpi.PanelOverdrive) == 1;
        _overdrive.Enabled = _acpi.Get(AtkAcpi.PanelOverdrive) != null;
        var ml = _acpi.Get(AtkAcpi.MiniLed);
        _miniLed.Enabled = ml != null;
        if (ml is >= 0 and <= 2) _miniLed.SelectedIndex = ml.Value;
        var bs = _acpi.Get(AtkAcpi.BootSound);
        _bootSound.Enabled = bs != null; _bootSound.Checked = bs == 1;

        _limit.Value = Math.Clamp(_s.BatteryLimit ?? 100, 40, 100);
        _limitNow.Text = _s.BatteryLimit is { } bl ? $"{bl}%" : "not set here";
        if (_s.BatteryLimit is { } bl2) _tCharge.Set($"{bl2}", "%"); else _tCharge.Set("—");

        _mode.SelectedItem = _s.AuraMode ?? AuraMode.Static;
        _speed.SelectedItem = _s.AuraSpeed;
        PaintColours();
        _bright.Value = Math.Clamp(_s.AuraBrightness ?? 3, 0, 3);
        var p = _s.AuraPower ?? new AuraPower();
        var zones = new[] { p.Keyboard, p.Lightbar, p.Logo, p.Rear };
        for (int z = 0; z < 4; z++) for (int c = 0; c < 4; c++) _power[z, c].Checked = zones[z][c];

        _autostart.Checked = Registry.GetValue(RunKey, "AmplithianControl", null) != null;
        RefreshPerKeyNow();
        RefreshAc();
        if (Aura.Devices().Count == 0) Report(false, "Aura keyboard controller (0B05:19B6, FF31) not found");
        _loading = false;
        Poll();
    }

    void ApplySaved()
    {
        if (_s.PerformanceMode is { } pm) _acpi.Set(AtkAcpi.PerformanceMode, pm);
        if (_s.BatteryLimit is { } bl) _acpi.Set(AtkAcpi.BatteryLimit, bl);
        ApplySavedLighting();
        ApplySavedLid();
        RefreshPerf();
    }

    /// <summary>The lid's start-up animation, unless the lid is already playing something.</summary>
    void ApplySavedLid()
    {
        if (_lid.Wanted || _s.LidStartup is not { } folder) return;
        try
        {
            var p = LidLibrary.Load(folder);
            _lid.Play(p.Frames, p.Fps, folder, p.Sections);
            Log.Write($"lid: start-up animation {p.Name}");
        }
        catch (Exception e) { Log.Write($"lid: start-up animation {folder} not loaded: {e.Message}"); }
    }

    /// <summary>Watchdog for the lid, as KeepAnimating is for the keyboard.</summary>
    void KeepLid()
    {
        if (!_lid.Wanted || _lid.Running || _lid.Paused) return;
        Log.Write("watchdog: lid animation wanted but not running; starting it");
        _lid.Start();
    }

    /// <summary>Lighting only: at sign-in and after the laptop wakes (per-key colours are not kept by the firmware).</summary>
    void ApplySavedLighting()
    {
        _anim.Stop(); // restarted below if it is wanted: a fresh stream switches the keyboard to per-key again
        if (!_s.PerKeyActive && _s.AuraMode is { } m) Aura.SetEffect(m, Color.FromArgb(_s.AuraColor1), Color.FromArgb(_s.AuraColor2), _s.AuraSpeed);
        if (_s.AuraBrightness is { } b) Aura.SetBrightness(b);
        if (_s.AuraPower is { } p) Aura.SetPower(p);
        if (_s.PerKeyActive && _s.PerKey() is { } pk) { _anim.SetBase(pk); _anim.Start(); }
    }

    /// <summary>
    /// Watchdog, every two seconds: if per-key colours are wanted but their thread is not running
    /// (and nothing has paused it, and the per-key editor is not driving the keyboard), start it again.
    /// </summary>
    void KeepAnimating()
    {
        if (!_s.PerKeyActive || _anim.Running || _anim.Paused || _perKey is { IsDisposed: false }) return;
        if (_s.PerKey() is not { } pk) return;
        Log.Write("watchdog: per-key colours wanted but not running; starting it");
        _anim.SetBase(pk); _anim.Start();
    }

    void OpenPerKey()
    {
        if (_perKey is { IsDisposed: false }) { _perKey.Activate(); return; }
        _perKey = new PerKeyForm(_s, _anim, Icon!);
        _lid.Lights.Hold = true; // the editor has to show the colours as painted
        _perKey.FormClosed += (_, _) => { _lid.Lights.Hold = false; RefreshPerKeyNow(); };
        _perKey.Applied += RefreshPerKeyNow;
        _perKey.Show(this);
        RefreshPerKeyNow();
    }

    void RefreshPerKeyNow()
    {
        bool pk = _s.PerKeyActive;
        _useFx.Checked = !pk; _usePk.Checked = pk;
        if (_fxCard != null) _fxCard.Active = !pk;
        if (_pkCard != null) _pkCard.Active = pk;
        _perKeyNow.Text = !pk ? $"The keyboard runs the firmware effect: {_s.AuraMode ?? AuraMode.Static}."
            : _s.Animation == AnimKind.None ? "The keyboard shows your per-key colours, still."
            : $"The keyboard shows your per-key colours, moving: {AnimName(_s.Animation)}.";
    }

    /// <summary>Radio: back to the firmware effect chosen in its card.</summary>
    void UseFirmware()
    {
        if (!_s.PerKeyActive) return;
        if (_perKey is { IsDisposed: false }) _perKey.Close(); // the editor drives the keyboard while it is open
        ApplyEffect();
    }

    /// <summary>Radio: back to the saved per-key colours (and movement); with none saved yet, open the editor.</summary>
    void UsePerKey()
    {
        if (_s.PerKeyActive) return;
        if (_s.PerKey() is null) { OpenPerKey(); return; }
        _s.PerKeyActive = true; _s.Save();
        ApplySavedLighting();
        RefreshPerKeyNow();
        Report(true, "Keyboard: per-key colours");
    }

    internal static string AnimName(AnimKind k) => k switch
    {
        AnimKind.None => "No movement", AnimKind.Cloud => "Cloud (colours drifting and blending)", AnimKind.Swirl => "Swirl (colours turning like water)",
        AnimKind.RainbowSweep => "Rainbow sweep", AnimKind.ColourWave => "Colour wave over my colours", AnimKind.Breathe => "Breathe my colours",
        AnimKind.BarChase => "Light bar chase", _ => k.ToString(),
    };

    void Poll()
    {
        static Color Heat(int t) => t >= 90 ? Accent : t >= 75 ? Warn : Theme.Text;
        var ct = _acpi.Get(AtkAcpi.TempCpu); var gt = _acpi.Get(AtkAcpi.TempGpu);
        var nv = PollNvidia();
        if (nv?.TempC is { } nt) gt = (int)nt; // the firmware's GPU sensor reads 0 on this laptop
        if (ct is > 0) _tCpu.Set($"{ct}", "°C", Heat((int)ct)); else _tCpu.Set("—");
        if (gt is > 0) _tGpu.Set($"{gt}", "°C", Heat((int)gt)); else _tGpu.Set("—");
        void Fan(StatTile t, uint id) { if (_acpi.Get(id) is { } f) t.Set($"{f * 100:N0}", "rpm", f == 0 ? Dim : Theme.Text); else t.Set("n/a", "", Dim); }
        Fan(_tCpuFan, AtkAcpi.CpuFan); Fan(_tGpuFan, AtkAcpi.GpuFan); Fan(_tMidFan, AtkAcpi.MidFan);
    }

    /// <summary>
    /// NVIDIA readings, when asking cannot cost battery: never in Eco (the GPU is off); always in
    /// Ultimate (it is on anyway); in Standard only while this window is open, because asking
    /// wakes a sleeping hybrid GPU. Otherwise the driver is let go so the GPU can sleep.
    /// </summary>
    Nvml.Reading? PollNvidia()
    {
        bool open = Visible && WindowState != FormWindowState.Minimized;
        bool want = _gpuMode == "Ultimate" || (_gpuMode == "Standard" && open);
        var r = want ? _nv.Read() : null;
        if (!want) _nv.Close();
        foreach (var t in _nvTiles) if (r is null) t.Set("—", "", Dim);
        if (r is null)
        {
            _nvNote.Text = _gpuMode == "Eco" ? "The NVIDIA GPU is off (Eco)." : want ? "No reading from the NVIDIA driver (nvml.dll)." : "Not read while this window is closed, so the GPU can sleep.";
            return null;
        }
        static string N(double? v, string f) => v is { } x ? x.ToString(f) : "—";
        _nvTemp.Set(N(r.TempC, "0"), "°C", r.TempC >= 87 ? Accent : r.TempC >= 75 ? Warn : Theme.Text);
        _nvPower.Set(N(r.PowerW, "0.0"), "W");
        _nvClock.Set(N(r.ClockMHz, "0"), "MHz");
        _nvMem.Set(N(r.MemClockMHz, "0"), "MHz");
        _nvLoad.Set(N(r.LoadPct, "0"), "%");
        _nvVram.Set(r.VramUsedGB is { } u && r.VramTotalGB is { } t2 ? $"{u:0.0}/{t2:0}" : "—", "GB");
        _nvNote.Text = (_nv.Name ?? "NVIDIA GPU") + (_gpuMode == "Standard" ? ". Read only while this window is open, so the GPU can sleep." : ".");
        return r;
    }

    // ------------------------------------------------------------------ performance

    void SetPerf(int v)
    {
        bool ok = _acpi.Set(AtkAcpi.PerformanceMode, v);
        if (ok) { _s.PerformanceMode = v; _s.Save(); }
        Report(ok, $"Performance: {(v == 2 ? "Silent" : v == 1 ? "Turbo" : "Balanced")}");
        RefreshPerf();
    }

    void RefreshPerf()
    {
        var now = _acpi.Get(AtkAcpi.PerformanceMode);
        foreach (var (v, b) in _perf) Selected(b, now == v);
        _tMode.Set(now switch { 0 => "Balanced", 1 => "Turbo", 2 => "Silent", null => "—", _ => $"Mode {now}" }, "", now == 1 ? Accent : Theme.Text);
        _perfNow.Text = now switch
        {
            0 or 1 or 2 => "",
            null => "The firmware does not report the current mode.",
            _ => $"Firmware reports mode {now}, which this app does not name yet; choose one above.",
        };
    }

    // ------------------------------------------------------------------ GPU

    void RefreshGpu()
    {
        var mux = _acpi.Get(AtkAcpi.GpuMux); var eco = _acpi.Get(AtkAcpi.GpuEco);
        string mode = mux == 0 ? "Ultimate" : eco == 1 ? "Eco" : mux == 1 ? "Standard" : "unknown";
        _gpuMode = mode;
        _gpuNow.Text = $"Now: {mode}" + (_muxPending ? "  (restart pending)" : "");
        _tGpuMode.Set(mode == "unknown" ? "—" : mode, _muxPending ? "restart" : "", mode == "Ultimate" ? Accent : Theme.Text);
        Selected(_eco, mode == "Eco"); Selected(_std, mode == "Standard"); Selected(_ult, mode == "Ultimate");
        _eco.Enabled = mux == 1 && !_muxPending; // Eco needs the hybrid path
    }

    void GpuEco()
    {
        if (MessageBox.Show(this, "Turn the NVIDIA GPU off?\n\nClose games and apps using it first: they will lose the GPU.", "Eco", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
        Report(_acpi.Set(AtkAcpi.GpuEco, 1), "GPU Eco"); RefreshGpu();
    }

    void GpuStandard()
    {
        if (_acpi.Get(AtkAcpi.GpuMux) == 0)
        {
            if (!AskRestart("Standard (hybrid)")) return;
            bool ok = _acpi.Set(AtkAcpi.GpuMux, 1); _muxPending = ok;
            Report(ok, "GPU Standard (after restart)");
        }
        else Report(_acpi.Set(AtkAcpi.GpuEco, 0), "GPU Standard");
        RefreshGpu();
    }

    void GpuUltimate()
    {
        if (_acpi.Get(AtkAcpi.GpuMux) == 0) return;
        if (!AskRestart("Ultimate (NVIDIA GPU drives the panel)")) return;
        // The NVIDIA GPU must be on before the panel is handed to it, or the next boot has no picture.
        if (_acpi.Get(AtkAcpi.GpuEco) == 1 && !_acpi.Set(AtkAcpi.GpuEco, 0)) { Report(false, "GPU Eco off (needed before Ultimate)"); return; }
        bool ok = _acpi.Set(AtkAcpi.GpuMux, 0); _muxPending = ok;
        Report(ok, "GPU Ultimate (after restart)");
        RefreshGpu();
    }

    bool AskRestart(string to) =>
        MessageBox.Show(this, $"Switch to {to}?\n\nThis changes the display MUX and takes effect after you restart Windows.", "GPU mode",
            MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK;

    // ------------------------------------------------------------------ display and battery

    void SetHz()
    {
        if (_displayDev == null || _hz.SelectedItem is not string s) return;
        Report(Display.SetRefresh(_displayDev, int.Parse(s.Split(' ')[0])), $"Refresh rate {s}");
    }

    void SetLimit(int v)
    {
        bool ok = _acpi.Set(AtkAcpi.BatteryLimit, v);
        if (ok) { _s.BatteryLimit = v; _s.Save(); _limit.Value = v; _limitNow.Text = $"{v}%"; _tCharge.Set($"{v}", "%"); }
        Report(ok, $"Charge limit {v}%");
    }

    // ------------------------------------------------------------------ lighting

    void PaintColours()
    {
        _c1.BackColor = Color.FromArgb(_s.AuraColor1); _c1.ForeColor = Contrast(_c1.BackColor); _c1.Invalidate();
        _c2.BackColor = Color.FromArgb(_s.AuraColor2); _c2.ForeColor = Contrast(_c2.BackColor); _c2.Invalidate();
    }

    void PickColour(int which)
    {
        using var d = new ColorDialog { FullOpen = true, Color = Color.FromArgb(which == 1 ? _s.AuraColor1 : _s.AuraColor2) };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        if (which == 1) _s.AuraColor1 = d.Color.ToArgb(); else _s.AuraColor2 = d.Color.ToArgb();
        PaintColours();
        ApplyEffect();
    }

    void ApplyEffect()
    {
        var mode = (AuraMode)_mode.SelectedItem!; var speed = (AuraSpeed)_speed.SelectedItem!;
        _anim.Stop();
        bool ok = Aura.SetEffect(mode, Color.FromArgb(_s.AuraColor1), Color.FromArgb(_s.AuraColor2), speed);
        if (ok) { _s.AuraMode = mode; _s.AuraSpeed = speed; _s.PerKeyActive = false; _s.Save(); RefreshPerKeyNow(); }
        Report(ok, $"Lighting {mode}");
    }

    void LightsOn()
    {
        var mode = (AuraMode)_mode.SelectedItem!; var speed = (AuraSpeed)_speed.SelectedItem!;
        _anim.Stop();
        bool ok = Aura.LightsOn(mode, Color.FromArgb(_s.AuraColor1), Color.FromArgb(_s.AuraColor2), speed);
        if (ok)
        {
            _s.AuraMode = mode; _s.AuraSpeed = speed; _s.AuraBrightness = 3; _s.AuraPower = null; _s.PerKeyActive = false; _s.Save(); RefreshPerKeyNow();
            _bright.Value = 3;
            for (int z = 0; z < 4; z++) for (int c = 0; c < 4; c++) _power[z, c].Checked = true;
        }
        Report(ok, "Lights on (reset)");
    }

    void SetBrightness(int level)
    {
        bool ok = Aura.SetBrightness(level);
        if (ok) { _s.AuraBrightness = level; _s.Save(); }
        Report(ok, $"Keyboard brightness {level}");
    }

    void ApplyPower()
    {
        bool[] Z(int z) => Enumerable.Range(0, 4).Select(c => _power[z, c].Checked).ToArray();
        var p = new AuraPower { Keyboard = Z(0), Lightbar = Z(1), Logo = Z(2), Rear = Z(3) };
        bool ok = Aura.SetPower(p);
        if (ok) { _s.AuraPower = p; _s.Save(); }
        Report(ok, "Lighting power states");
    }

    // ------------------------------------------------------------------ system

    const string RunKey = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run";

    void SetAutostart(bool on)
    {
        using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: true)!;
        if (on) k.SetValue("AmplithianControl", $"\"{Environment.ProcessPath}\" --tray");
        else k.DeleteValue("AmplithianControl", throwOnMissingValue: false);
        Report(true, on ? "Starts with Windows" : "No longer starts with Windows");
    }

    void RefreshAc()
    {
        var start = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\ArmouryCrateService", "Start", null);
        _ac.Text = start switch
        {
            null => "Armoury Crate: not installed",
            4 => "Armoury Crate: services disabled (good: they would fight this app)",
            _ => "Armoury Crate: services enabled; they may override settings here",
        };
    }

    void RestoreArmouryCrate()
    {
        var script = Path.Combine(AppContext.BaseDirectory, "tools", "Restore-ArmouryCrate.ps1");
        if (!File.Exists(script)) { Report(false, $"Restore script not found at {script}"); return; }
        if (MessageBox.Show(this, "Turn Armoury Crate's services back on, as they were before?\n\nThey will then override fan, performance and lighting settings made here.",
                "Restore Armoury Crate", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        try
        {
            Process.Start(new ProcessStartInfo("powershell.exe", $"-NoProfile -ExecutionPolicy Bypass -File \"{script}\"") { UseShellExecute = true, Verb = "runas" })?.WaitForExit();
            Report(true, "Armoury Crate restored");
        }
        catch (Exception e) { Report(false, $"Restore: {e.Message}"); }
        RefreshAc();
    }
}
