using System.Diagnostics;
using Microsoft.Win32;
using RogControl.Native;
using static RogControl.Theme;
using Timer = System.Windows.Forms.Timer;

namespace RogControl;

/// <summary>Every laptop setting on one screen.</summary>
public sealed class MainForm : Form
{
    readonly AtkAcpi _acpi = new();
    readonly Settings _s = Settings.Load();
    readonly Timer _tick = new() { Interval = 2000 };
    readonly NotifyIcon _tray = new();
    readonly Label _status = Lbl("", dim: true);
    bool _muxPending;

    // performance + monitor
    readonly Dictionary<int, Button> _perf = new();
    readonly Label _perfNow = Lbl("", dim: true);
    readonly Label _cpuT = Lbl("—", font: Big), _gpuT = Lbl("—", font: Big);
    readonly Label _fans = Lbl("", dim: true);
    // gpu
    readonly Label _gpuNow = Lbl("", font: Theme.Title);
    readonly Button _eco, _std, _ult;
    // display
    readonly ComboBox _hz = Combo(Array.Empty<object>(), 110);
    readonly CheckBox _overdrive = Chk("Panel overdrive");
    readonly ComboBox _miniLed = Combo(new object[] { "Mode 0", "Mode 1", "Mode 2" }, 110);
    readonly CheckBox _bootSound = Chk("Boot sound");
    string? _displayDev;
    // battery
    readonly TrackBar _limit = new() { Minimum = 40, Maximum = 100, TickFrequency = 10, SmallChange = 5, LargeChange = 10, Width = S(260), BackColor = Theme.Card };
    readonly Label _limitNow = Lbl("", font: Big);
    // lighting
    readonly ComboBox _mode = Combo(Enum.GetValues<AuraMode>().Cast<object>());
    readonly ComboBox _speed = Combo(Enum.GetValues<AuraSpeed>().Cast<object>(), 110);
    readonly Button _c1, _c2;
    readonly TrackBar _bright = new() { Minimum = 0, Maximum = 3, TickFrequency = 1, Width = S(200), BackColor = Theme.Card };
    readonly CheckBox[,] _power = new CheckBox[4, 4];
    // system
    readonly CheckBox _autostart = Chk("Start with Windows (in the tray, settings applied)");
    readonly Label _ac = Lbl("", dim: true);

    public MainForm(bool startInTray)
    {
        _anim = new Animator(_s);
        Text = "ROG Control — Strix SCAR 18";
        BackColor = Back; ForeColor = Theme.Text; Font = Body;
        var wa = Screen.PrimaryScreen!.WorkingArea; // sizes scale with the display, capped to the screen
        ClientSize = new Size(Math.Min(Theme.S(1180), wa.Width * 95 / 100), Math.Min(Theme.S(760), wa.Height * 92 / 100));
        MinimumSize = new Size(Math.Min(Theme.S(1000), wa.Width * 9 / 10), Math.Min(Theme.S(680), wa.Height * 9 / 10));
        StartPosition = FormStartPosition.CenterScreen;
        Icon = SystemIcons.Application;

        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 2, Padding = new Padding(8), BackColor = Back };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 52));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 48));

        // ---- Performance and monitor
        var perf = MakeCard(grid, "Performance", 0, 0);
        var row = Row();
        foreach (var (name, v) in new[] { ("Silent", 2), ("Balanced", 0), ("Turbo", 1) })
        {
            var b = Btn(name, (_, _) => SetPerf(v), 96);
            _perf[v] = b; row.Controls.Add(b);
        }
        perf.Controls.Add(row);
        perf.Controls.Add(_perfNow);
        perf.Controls.Add(Lbl(" "));
        perf.Controls.Add(Row(Lbl("CPU", dim: true), _cpuT, Lbl("    GPU", dim: true), _gpuT));
        perf.Controls.Add(_fans);

        // ---- GPU
        var gpu = MakeCard(grid, "GPU", 1, 0);
        gpu.Controls.Add(_gpuNow);
        _eco = Btn("Eco", (_, _) => GpuEco(), 96);
        _std = Btn("Standard", (_, _) => GpuStandard(), 96);
        _ult = Btn("Ultimate", (_, _) => GpuUltimate(), 96);
        gpu.Controls.Add(Row(_eco, _std, _ult));
        gpu.Controls.Add(Lbl("Eco: NVIDIA GPU off, longest battery.\nStandard: hybrid; the NVIDIA GPU wakes when needed.\nUltimate: NVIDIA GPU drives the panel directly (MUX).\nSwitching to or from Ultimate needs a restart.", dim: true));

        // ---- Display
        var disp = MakeCard(grid, "Display", 1, 1);
        disp.Controls.Add(Row(Lbl("Refresh rate", dim: true), _hz, Btn("Apply", (_, _) => SetHz())));
        disp.Controls.Add(_overdrive);
        _overdrive.CheckedChanged += (_, _) => { if (!_loading) Report(_acpi.Set(AtkAcpi.PanelOverdrive, _overdrive.Checked ? 1 : 0), "Panel overdrive"); };
        disp.Controls.Add(Row(Lbl("Mini LED", dim: true), _miniLed));
        _miniLed.SelectedIndexChanged += (_, _) => { if (!_loading) Report(_acpi.Set(AtkAcpi.MiniLed, _miniLed.SelectedIndex), "Mini LED"); };
        disp.Controls.Add(_bootSound);
        _bootSound.CheckedChanged += (_, _) => { if (!_loading) Report(_acpi.Set(AtkAcpi.BootSound, _bootSound.Checked ? 1 : 0), "Boot sound"); };

        // ---- Battery and system
        var batt = MakeCard(grid, "Battery and system", 0, 1);
        batt.Controls.Add(Row(Lbl("Charge limit", dim: true), _limitNow));
        _limit.Scroll += (_, _) => { _limit.Value = (int)Math.Round(_limit.Value / 5.0) * 5; _limitNow.Text = $"{_limit.Value}%"; };
        batt.Controls.Add(Row(_limit, Btn("Apply", (_, _) => SetLimit(_limit.Value))));
        batt.Controls.Add(Row(Btn("60%", (_, _) => SetLimit(60)), Btn("80%", (_, _) => SetLimit(80)), Btn("100%", (_, _) => SetLimit(100))));
        batt.Controls.Add(Lbl(" "));
        batt.Controls.Add(_autostart);
        _autostart.CheckedChanged += (_, _) => { if (!_loading) SetAutostart(_autostart.Checked); };
        batt.Controls.Add(Row(_ac));
        batt.Controls.Add(Btn("Restore Armoury Crate…", (_, _) => RestoreArmouryCrate()));

        // ---- Lighting
        var light = MakeCard(grid, "Keyboard and light bar", 2, 0, rowSpan: 2);
        _c1 = Btn("Colour 1", (_, _) => PickColour(1), 96);
        _c2 = Btn("Colour 2", (_, _) => PickColour(2), 96);
        light.Controls.Add(Row(Lbl("Effect", dim: true), _mode, Lbl("Speed", dim: true), _speed));
        light.Controls.Add(Row(_c1, _c2, Btn("Apply effect", (_, _) => ApplyEffect())));
        light.Controls.Add(Row(Btn("Lights on (reset)", (_, _) => LightsOn()), Lbl("all lights allowed, full brightness, this effect", dim: true)));
        light.Controls.Add(Row(Lbl("Brightness", dim: true), _bright));
        _bright.Scroll += (_, _) => SetBrightness(_bright.Value);
        light.Controls.Add(Lbl(" "));
        light.Controls.Add(Lbl("Lights on in each state", font: Theme.Title));
        var pg = new TableLayoutPanel { ColumnCount = 5, RowCount = 5, AutoSize = true, BackColor = Theme.Card, Margin = new Padding(0, 4, 0, 4) };
        string[] states = { "Boot", "Awake", "Sleep", "Shutdown" }, zones = { "Keyboard", "Light bar", "Logo", "Rear" };
        pg.Controls.Add(Lbl(""), 0, 0);
        for (int c = 0; c < 4; c++) pg.Controls.Add(Lbl(states[c], dim: true), c + 1, 0);
        for (int z = 0; z < 4; z++)
        {
            pg.Controls.Add(Lbl(zones[z]), 0, z + 1);
            for (int c = 0; c < 4; c++) { _power[z, c] = new CheckBox { AutoSize = true, Margin = new Padding(14, 3, 10, 3) }; pg.Controls.Add(_power[z, c], c + 1, z + 1); }
        }
        light.Controls.Add(pg);
        light.Controls.Add(Btn("Apply power states", (_, _) => ApplyPower()));
        light.Controls.Add(Lbl(" "));
        light.Controls.Add(Lbl("Per-key colours", font: Theme.Title));
        light.Controls.Add(Row(Btn("Per-key colours…", (_, _) => OpenPerKey()), _perKeyNow));

        Controls.Add(grid);
        var foot = new Panel { Dock = DockStyle.Bottom, Height = 28, BackColor = Theme.Card, Padding = new Padding(12, 5, 12, 0) };
        foot.Controls.Add(_status);
        Controls.Add(foot);

        _tray.Icon = Icon; _tray.Text = "ROG Control"; _tray.Visible = true;
        _tray.DoubleClick += (_, _) => ShowFromTray();
        _tray.ContextMenuStrip = new ContextMenuStrip();
        foreach (var (name, v) in new[] { ("Silent", 2), ("Balanced", 0), ("Turbo", 1) })
            _tray.ContextMenuStrip.Items.Add(name, null, (_, _) => SetPerf(v));
        _tray.ContextMenuStrip.Items.Add("-");
        _tray.ContextMenuStrip.Items.Add("Open", null, (_, _) => ShowFromTray());
        _tray.ContextMenuStrip.Items.Add("Quit", null, (_, _) => { _quit = true; Close(); });

        Microsoft.Win32.SystemEvents.PowerModeChanged += (_, e) =>
        {
            Log.Write($"power: {e.Mode}");
            if (e.Mode == Microsoft.Win32.PowerModes.Suspend) _anim.Paused = true;
            if (e.Mode == Microsoft.Win32.PowerModes.Resume) BeginInvoke(() => { _anim.Paused = false; ApplySavedLighting(); });
        };
        // Animation holds still while the screen is locked: nobody is looking, and it saves power.
        Microsoft.Win32.SystemEvents.SessionSwitch += (_, e) =>
        {
            Log.Write($"session: {e.Reason}");
            if (e.Reason == Microsoft.Win32.SessionSwitchReason.SessionLock) _anim.Paused = true;
            if (e.Reason == Microsoft.Win32.SessionSwitchReason.SessionUnlock) _anim.Paused = false;
        };
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (_, _) => Log.Write("display settings changed");
        _tick.Tick += (_, _) => { Poll(); KeepAnimating(); };
        Log.Write($"started{(startInTray ? " in the tray" : "")}");
        LoadState();
        // Saved settings go to the laptop on every start, not only at sign-in: started any other way
        // (after an update, or by hand) the keyboard otherwise kept the old copy's last frame, frozen.
        ApplySaved();
        if (startInTray) { WindowState = FormWindowState.Minimized; ShowInTaskbar = false; }
        else if (Environment.GetCommandLineArgs().Contains("--perkey")) Shown += (_, _) => OpenPerKey();
        _tick.Start();
    }

    bool _loading, _quit;
    PerKeyForm? _perKey;
    readonly Animator _anim;
    readonly Label _perKeyNow = Lbl("", dim: true);

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        // Minimise = tray. Not while the window is being rebuilt: changing ShowInTaskbar rebuilds it,
        // the rebuild raises Resize while still minimised, and setting ShowInTaskbar there rebuilt it
        // again, without end (the stack overflow seen when opening the window from the tray).
        if (_toTray || RecreatingHandle || WindowState != FormWindowState.Minimized || !Visible) return;
        _toTray = true;
        try { Hide(); ShowInTaskbar = false; }
        finally { _toTray = false; }
    }
    bool _toTray;

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_quit && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); return; } // close = tray
        _tray.Visible = false;
        _anim.Stop();
        base.OnFormClosing(e);
    }

    // Restore first, then the taskbar button, then show: the rebuild ShowInTaskbar causes then
    // happens while the window is neither minimised nor visible, so OnResize leaves it alone.
    void ShowFromTray()
    {
        _toTray = true;
        try { WindowState = FormWindowState.Normal; ShowInTaskbar = true; }
        finally { _toTray = false; }
        Show(); Activate();
    }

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

        _mode.SelectedItem = _s.AuraMode ?? AuraMode.Static;
        _speed.SelectedItem = _s.AuraSpeed;
        PaintColours();
        _bright.Value = Math.Clamp(_s.AuraBrightness ?? 3, 0, 3);
        var p = _s.AuraPower ?? new AuraPower();
        var zones = new[] { p.Keyboard, p.Lightbar, p.Logo, p.Rear };
        for (int z = 0; z < 4; z++) for (int c = 0; c < 4; c++) _power[z, c].Checked = zones[z][c];

        _autostart.Checked = Registry.GetValue(RunKey, "RogControl", null) != null;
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
        RefreshPerf();
    }

    /// <summary>Lighting only: at sign-in and after the laptop wakes (per-key colours are not kept by the firmware).</summary>
    void ApplySavedLighting()
    {
        _anim.Stop(); // restarted below if it is wanted: a fresh stream switches the keyboard to per-key again
        if (!_s.PerKeyActive && _s.AuraMode is { } m) Aura.SetEffect(m, Color.FromArgb(_s.AuraColor1), Color.FromArgb(_s.AuraColor2), _s.AuraSpeed);
        if (_s.AuraBrightness is { } b) Aura.SetBrightness(b);
        if (_s.AuraPower is { } p) Aura.SetPower(p);
        if (_s.PerKeyActive && _s.PerKey() is { } pk)
        {
            if (_s.Animation == AnimKind.None) Aura.SetDirect(pk);
            else { _anim.SetBase(pk); _anim.Start(); }
        }
    }

    /// <summary>
    /// Watchdog, every two seconds: if per-key movement is wanted but its thread is not running
    /// (and nothing has paused it, and the per-key editor is not driving the keyboard), start it again.
    /// </summary>
    void KeepAnimating()
    {
        if (!_s.PerKeyActive || _s.Animation == AnimKind.None || _anim.Running || _anim.Paused || _perKey is { IsDisposed: false }) return;
        if (_s.PerKey() is not { } pk) return;
        Log.Write("watchdog: animation wanted but not running; starting it");
        _anim.SetBase(pk); _anim.Start();
    }

    void OpenPerKey()
    {
        if (_perKey is { IsDisposed: false }) { _perKey.Activate(); return; }
        _perKey = new PerKeyForm(_s, _anim, Icon!);
        _perKey.FormClosed += (_, _) => RefreshPerKeyNow();
        _perKey.Applied += RefreshPerKeyNow;
        _perKey.Show(this);
        RefreshPerKeyNow();
    }

    void RefreshPerKeyNow() => _perKeyNow.Text = !_s.PerKeyActive ? "off: the keyboard shows the effect above" : _s.Animation == AnimKind.None ? "on: the keyboard shows your per-key colours" : $"on, moving: {AnimName(_s.Animation)}";

    internal static string AnimName(AnimKind k) => k switch
    {
        AnimKind.None => "No movement", AnimKind.Cloud => "Cloud (colours drifting and blending)", AnimKind.Swirl => "Swirl (colours turning like water)",
        AnimKind.RainbowSweep => "Rainbow sweep", AnimKind.ColourWave => "Colour wave over my colours", AnimKind.Breathe => "Breathe my colours",
        AnimKind.BarChase => "Light bar chase", _ => k.ToString(),
    };

    void Poll()
    {
        var ct = _acpi.Get(AtkAcpi.TempCpu); var gt = _acpi.Get(AtkAcpi.TempGpu);
        _cpuT.Text = ct is > 0 ? $"{ct}°C" : "—";
        _gpuT.Text = gt is > 0 ? $"{gt}°C" : "—";
        string Fan(uint id) => _acpi.Get(id) is { } f ? $"{f * 100:N0} rpm" : "n/a";
        _fans.Text = $"Fans   CPU {Fan(AtkAcpi.CpuFan)}   GPU {Fan(AtkAcpi.GpuFan)}   Mid {Fan(AtkAcpi.MidFan)}";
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
        _gpuNow.Text = $"Now: {mode}" + (_muxPending ? "  (restart pending)" : "");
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
        if (ok) { _s.BatteryLimit = v; _s.Save(); _limit.Value = v; _limitNow.Text = $"{v}%"; }
        Report(ok, $"Charge limit {v}%");
    }

    // ------------------------------------------------------------------ lighting

    void PaintColours()
    {
        _c1.BackColor = Color.FromArgb(_s.AuraColor1); _c1.ForeColor = Contrast(_c1.BackColor);
        _c2.BackColor = Color.FromArgb(_s.AuraColor2); _c2.ForeColor = Contrast(_c2.BackColor);
    }
    static Color Contrast(Color c) => c.R * 0.3 + c.G * 0.59 + c.B * 0.11 > 140 ? Color.Black : Color.White;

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
        if (on) k.SetValue("RogControl", $"\"{Environment.ProcessPath}\" --tray");
        else k.DeleteValue("RogControl", throwOnMissingValue: false);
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
