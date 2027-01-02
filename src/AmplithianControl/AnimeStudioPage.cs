using System.Diagnostics;
using AmplithianControl.Native;
using static AmplithianControl.LidGeometry;
using static AmplithianControl.Theme;
using Timer = System.Windows.Forms.Timer;

namespace AmplithianControl;

/// <summary>
/// AniMe Studio inside this app: draw, generate and import animations for the AniMe Vision lid,
/// keep them in a library, and play them on the lid directly (Native/Lid). One page: tools on the
/// left, the lid in the middle, Library / Create / Import / Lid on the right, frames along the bottom.
/// </summary>
sealed class LidEditor : Panel
{
    readonly Settings _s;
    readonly LidPlayer _player;
    readonly Action<bool, string> _report;

    // ---- the animation being edited
    LidProject _p = new();
    int _cur, _version, _savedVersion;
    bool Dirty => _version != _savedVersion;
    public bool HasUnsaved => Dirty || TypedNew;
    readonly List<(int cur, List<byte[]> frames, LidSections sections)> _undo = new(), _redo = new();

    // ---- tools
    string _tool = "pen";
    byte _bright = 255;
    int _size = 1;
    bool _slashMain, _playing;
    int _playIdx;
    byte[]? _overlay, _dragBase;
    bool _drag;
    int _dragStart, _dragLast;
    byte _dragV;

    // ---- import
    LidSource? _imp;
    FitOptions? _impOpts;
    readonly Dictionary<int, byte[]> _impCache = new();
    string? _vidPath;
    double _vidDur;
    CancellationTokenSource? _vidCancel;
    bool _quiet; // setting controls from code: no change handlers

    // ---- live on the lid
    object? _liveOwner;   // the project the lid is following, if any
    readonly Timer _play = new() { Interval = 40 }, _live = new() { Interval = 120 }, _slow = new() { Interval = 1000 };

    // ---- controls
    readonly TextBox _name = TextIn(160);
    readonly Label _state = Lbl("", dim: true);
    readonly Button _undoB, _redoB, _saveB, _playB, _lidB;
    readonly Toggle _startup = Chk("Play at start-up");
    readonly Dictionary<string, Button> _tools = new(), _sizes = new(), _tabs = new();
    readonly Slider _brightS = new() { Minimum = 1, Maximum = 255, Value = 255, Width = S(128) };
    readonly Label _brightL = Cap("Brightness 100%");
    readonly Toggle _solid = Chk("Solid boxes"), _all = Chk("All frames"), _onion = Chk("Ghost previous frame");
    readonly Button _lidView, _slashView;
    readonly Label _subL = Lbl("", dim: true);
    readonly LidView _main = new() { Interactive = true, Cursor = Cursors.Cross }, _sub = new();
    readonly Panel _center = new() { Dock = DockStyle.Fill, BackColor = Back };
    readonly FlowLayoutPanel _viewbar;
    readonly LidTimeline _timeline = new() { Dock = DockStyle.Fill };
    readonly NumericUpDown _fps = Num(1, 50, 25, 58);
    readonly Label _count = Lbl("", dim: true), _secL = Lbl("", dim: true);
    readonly Button _secClear;
    readonly Dictionary<string, Control> _panes = new();
    // library
    readonly DarkList _lib = new() { Dock = DockStyle.Fill, Text = "Nothing saved yet. Draw or import something, then Save." };
    // create
    readonly LidTypePanel _type = new();
    List<byte[]>? _typed;   // the typed words being previewed, in place of the animation
    int _typedRun;
    readonly TextBox _tText = TextIn(176);
    readonly ComboBox _tFont = Combo(LidImport.Fonts, 176), _tMode = Combo(new object[] { "Scroll along the slash", "Hold still" }, 176);
    readonly Slider _tSize = new() { Minimum = 6, Maximum = 18, Value = 12, Width = S(176) }, _tY = new() { Minimum = -5, Maximum = 5, Value = 0, Width = S(176) }, _tSpeed = new() { Minimum = 1, Maximum = 4, Value = 1, Width = S(176) };
    readonly Toggle _tBold = Chk("Bold"), _tCrisp = Chk("Crisp edges");
    readonly ComboBox _eKind = Combo(LidImport.EffectNames.Select(e => (object)new Opt(e.key, e.name)), 176);
    readonly NumericUpDown _eLen = Num(4, 300, 50, 80);
    // import
    readonly FlowLayoutPanel _fit = Flow(), _vid = Flow(), _fitCtl = Flow();
    readonly Label _impInfo = Lbl("", dim: true), _vidNote = Lbl("", dim: true);
    readonly NumericUpDown _vStart = Num(0, 100000, 0, 80, 1), _vLen = Num(0.1m, 600, 10, 80, 1);
    readonly ComboBox _vFps = Combo(new object[] { 10, 15, 20, 25, 30 }, 80);
    readonly ComboBox _iMap = Combo(new object[] { new Opt("lid", "Upright on the lid"), new Opt("strip", "Along the slash"), new Opt("native", "Strix GIF, as is (68×49)"), new Opt("grid", "Strix editor GIF, as is") }, 176);
    readonly Slider _iZoom = new() { Minimum = 30, Maximum = 600, Value = 100, Width = S(176) }, _iX = new() { Minimum = -300, Maximum = 300, Value = 0, Width = S(176) },
        _iY = new() { Minimum = -300, Maximum = 300, Value = 0, Width = S(176) }, _iGain = new() { Minimum = 4, Maximum = 80, Value = 20, Width = S(176) },
        _iThr = new() { Minimum = 0, Maximum = 250, Step = 5, Value = 0, Width = S(176) };
    readonly Toggle _iInv = Chk("Invert");
    readonly DarkList _sources = new() { Width = S(282), Height = S(320), Text = "Looking…" };
    bool _scanned;
    // lid
    readonly Label _lidFound = Lbl("", dim: true), _onLid = Lbl("", font: Theme.Title);
    readonly ComboBox _withCombo = Combo(new object[] { new Opt("Off", "Keyboard lights: on their own"), new Opt("Bursts", "Flash on bursts: bar + logo"), new Opt("Bursts+", "Flash on bursts: keys too"),
        new Opt("Glow", "Glow with lid: bar + logo"), new Opt("Glow+", "Glow with lid: keys too") }, 236);
    readonly ComboBox _startCombo = Combo(Array.Empty<object>(), 260);
    List<LidLibrary.Item> _items = new();

    sealed record Opt(string Key, string Name) { public override string ToString() => Name; }

    public LidEditor(Settings s, LidPlayer player, Action<bool, string> report)
    {
        _s = s; _player = player; _report = report;
        BackColor = Back; Margin = new Padding(S(8)); Dock = DockStyle.Fill; AllowDrop = true;

        // ---- top bar
        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, BackColor = Side, Padding = new Padding(S(10), S(4), S(10), S(4)), WrapContents = true };
        _name.MaxLength = 60; _name.Margin = new Padding(0, S(8), S(8), S(4));
        _name.TextChanged += (_, _) => { if (_quiet) return; _p.Name = _name.Text; MarkDirty(); };
        _saveB = Primary("Save", (_, _) => _ = Save(), 80);
        _undoB = Btn("Undo", (_, _) => Undo(), 60); _redoB = Btn("Redo", (_, _) => Redo(), 60);
        _lidB = Primary("Play on lid", (_, _) => PlayOnLid(), 120);
        _startup.CheckedChanged += (_, _) => { if (!_quiet) _ = SetStartup(_startup.Checked); };
        _withCombo.Margin = new Padding(S(4), S(8), S(8), S(4));
        _withCombo.SelectedIndex = Math.Max(0, _withCombo.Items.Cast<Opt>().ToList().FindIndex(o => o.Key == _s.LidLights + (_s.LidLightsKeys && _s.LidLights != LidLightStyle.Off ? "+" : "")));
        _withCombo.SelectedIndexChanged += (_, _) => KeyboardWithLid();
        top.Controls.AddRange(new Control[] { _name, _saveB, Btn("New", (_, _) => { if (OkToDiscard()) Reset(new LidProject()); }), _undoB, _redoB,
            _lidB, Btn("Stop lid", (_, _) => StopLid()), _withCombo, _startup, Btn("Export GIF…", (_, _) => ExportGif()) });

        // ---- tools on the left
        var tools = Flow(); tools.Dock = DockStyle.Left; tools.AutoSize = false; tools.Width = S(186); tools.AutoScroll = true; tools.BackColor = Card; tools.Padding = new Padding(S(12), S(8), S(4), S(8));
        DarkScroll(tools);
        tools.Controls.Add(Cap("Draw"));
        foreach (var (key, name, k) in new[] { ("pen", "Pen", "B"), ("erase", "Eraser", "E"), ("line", "Line", "L"), ("rect", "Box", "R"), ("fill", "Fill", "G") })
        {
            var b = Btn($"{name}   ({k})", (_, _) => SetTool(key), 128, 30); b.Margin = new Padding(0, S(2), 0, S(2));
            _tools[key] = b; tools.Controls.Add(b);
        }
        var typeB = Btn("Type   (T)", (_, _) => OpenType(), 128, 30); typeB.Margin = new Padding(0, S(2), 0, S(2)); tools.Controls.Add(typeB);
        tools.Controls.Add(_brightL);
        _brightS.Margin = new Padding(0, 0, 0, 0);
        _brightS.Scroll += (_, _) => SetBright((byte)_brightS.Value);
        tools.Controls.Add(_brightS);
        var sw = Row();
        foreach (var v in new byte[] { 255, 180, 110, 50 })
        {
            int g = (int)Math.Round(58 + v * 197 / 255.0);
            var b = Fixed(Btn("", (_, _) => SetBright(v)), 28, 22); b.BackColor = Color.FromArgb(g, g, Math.Min(255, g + 6)); b.Margin = new Padding(0, S(2), S(4), S(2));
            sw.Controls.Add(b);
        }
        tools.Controls.Add(sw);
        tools.Controls.Add(Cap("Brush"));
        var sizes = Row();
        foreach (var n in new[] { 1, 2, 3 }) { var b = Fixed(Btn(n.ToString(), (_, _) => SetSize(n)), 38, 30); b.Margin = new Padding(0, S(2), S(6), S(2)); _sizes[n.ToString()] = b; sizes.Controls.Add(b); }
        tools.Controls.Add(sizes);
        tools.Controls.Add(_solid);
        tools.Controls.Add(Cap("Nudge frame"));
        var nudge = Row();
        foreach (var (t, di, dk, tip) in new[] { ("←", -1, 0, "Along the slash"), ("→", 1, 0, "Along the slash"), ("↑", 0, -1, "Across the slash"), ("↓", 0, 1, "Across the slash") })
        { var b = Fixed(Btn(t, (_, _) => EachTarget(f => Shifted(f, di, dk))), 28, 30); b.Margin = new Padding(0, S(2), S(4), S(2)); nudge.Controls.Add(b); }
        tools.Controls.Add(nudge);
        tools.Controls.Add(Btn("Invert", (_, _) => EachTarget(f => f.Select(v => v != 0 ? (byte)0 : _bright).ToArray()), 128, 30));
        tools.Controls.Add(Btn("Clear frame", (_, _) => EachTarget(_ => Blank()), 128, 30));
        tools.Controls.Add(_all);
        tools.Controls.Add(Lbl("Alt+click picks up a\nbrightness; right-click\nerases.", dim: true));

        // ---- the lid in the middle
        _lidView = Btn("Lid view", (_, _) => SetView(false), 90); _slashView = Btn("Slash view", (_, _) => SetView(true), 90);
        _onion.Checked = true; _onion.CheckedChanged += (_, _) => Render();
        _viewbar = Row(_lidView, _slashView, _onion);
        _viewbar.Location = new Point(S(12), S(6));
        _center.Controls.AddRange(new Control[] { _viewbar, _main, _subL, _sub });
        _center.Resize += (_, _) => LayoutCenter();
        _main.Down += PointerDown; _main.Drag += PointerDrag; _main.Up += PointerUp;

        // ---- right: Library, Create, Import, Lid
        var right = new Panel { Dock = DockStyle.Right, Width = S(330), BackColor = Card };
        var tabs = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, BackColor = Card, Padding = new Padding(S(8), S(6), S(4), S(2)), WrapContents = false };
        foreach (var (key, name) in new[] { ("library", "Library"), ("create", "Create"), ("import", "Import"), ("lid", "Lid") })
        { var b = Btn(name, (_, _) => ShowTab(key), 70, 30); b.Margin = new Padding(0, 0, S(4), 0); _tabs[key] = b; tabs.Controls.Add(b); }
        _panes["library"] = BuildLibrary();
        _panes["create"] = BuildCreate();
        _panes["import"] = BuildImport();
        _panes["lid"] = BuildLid();
        foreach (var p in _panes.Values) { p.Visible = false; right.Controls.Add(p); }
        right.Controls.Add(tabs);

        // ---- frames along the bottom
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = S(144), BackColor = Card, Padding = new Padding(S(10), 0, S(10), S(4)) };
        _playB = Primary("Play", (_, _) => SetPlaying(!_playing), 80);
        _fps.ValueChanged += (_, _) => { if (_quiet) return; _p.Fps = (int)_fps.Value; _play.Interval = 1000 / _p.Fps; MarkDirty(); if (_typed != null) _ = PreviewType(); };
        _fps.Margin = new Padding(0, S(9), S(10), S(4));
        _count.Margin = new Padding(S(4), S(10), 0, 0);
        _state.Margin = new Padding(S(12), S(10), 0, 0);
        var fbar = Row(_playB, Lbl("fps", dim: true), _fps, Btn("+ Frame", (_, _) => AddFrame(false)), Btn("Duplicate", (_, _) => AddFrame(true)),
            Btn("◀", (_, _) => MoveFrame(-1), 34), Btn("▶", (_, _) => MoveFrame(1), 34), Btn("Delete", (_, _) => DelFrame()), _count, _state);
        fbar.Dock = DockStyle.Top;
        // Sections: marked at the current frame (see LidSections)
        _secClear = Btn("Clear", (_, _) => Mark(_ => LidSections.None), 56);
        _secL.Margin = new Padding(S(4), S(10), 0, 0);
        var sbar = Row(Lbl("Sections", dim: true), Btn("Pause from here", (_, _) => Mark(s => s.WithPause(_cur, _p.Frames.Count))),
            Btn("End from here", (_, _) => Mark(s => s.WithEnd(_cur, _p.Frames.Count))), _secClear, _secL);
        sbar.Dock = DockStyle.Top;
        _timeline.Bind(() => _p.Frames, () => _p.Sections);
        _timeline.Picked += n => { if (_imp != null) return; if (_playing) SetPlaying(false); Select(n); };
        bottom.Controls.Add(_timeline);
        bottom.Controls.Add(sbar);
        bottom.Controls.Add(fbar);

        Controls.Add(_center);
        Controls.Add(tools);
        Controls.Add(right);
        Controls.Add(bottom);
        Controls.Add(top);

        _play.Tick += (_, _) => Tick();
        _live.Tick += (_, _) => { _live.Stop(); if (_liveOwner == _p && _player.Wanted) _player.Update(_p.Frames, _p.Fps, _p.Sections); };
        _slow.Tick += (_, _) => RefreshLidState();
        _slow.Start();
        DragEnter += (_, e) => e.Effect = e.Data?.GetDataPresent(DataFormats.FileDrop) == true ? DragDropEffects.Copy : DragDropEffects.None;
        DragDrop += (_, e) => { if (e.Data?.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } f) _ = ImportFile(f[0]); };

        _tText.Text = "STRIX"; _tFont.SelectedIndex = 0; _tMode.SelectedIndex = 0; _tCrisp.Checked = true; _eKind.SelectedIndex = 0;
        _vFps.SelectedItem = 20; _iMap.SelectedIndex = 0;
        SetTool("pen"); SetBright(255); SetSize(1); SetView(false); ShowTab("library");
        Reset(new LidProject());
    }

    // ------------------------------------------------------------------ building the panes

    FlowLayoutPanel Pane() { var p = Flow(); p.AutoSize = false; p.Dock = DockStyle.Fill; p.AutoScroll = true; p.Padding = new Padding(S(12), S(8), S(8), S(8)); DarkScroll(p); return p; }

    Control BuildLibrary()
    {
        var pane = new Panel { Dock = DockStyle.Fill, BackColor = Card, Padding = new Padding(S(12), S(8), S(12), S(8)) };
        var head = Flow(); head.Dock = DockStyle.Top;
        var tops = Row(Btn("Open folder", (_, _) => Reveal(LidLibrary.Dir)), Btn("Add ready-made", (_, _) => AddReadyMade()));
        head.Controls.Add(tops);
        if (Directory.Exists(LidLibrary.OldDir))
            head.Controls.Add(Row(Btn("Copy AniMe Studio's", (_, _) => { int n = LidLibrary.ImportOld(); _report(true, n == 0 ? "AniMe Studio's library: nothing new to copy" : $"Copied {n} animation{(n == 1 ? "" : "s")} from AniMe Studio"); RefreshLibrary(); })));
        var path = Lbl(LidLibrary.Dir.Replace(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "%APPDATA%"), dim: true, font: Small); path.MaximumSize = new Size(S(300), 0);
        head.Controls.Add(path);
        var foot = Row(Btn("Edit", (_, _) => { if (_lib.Selected?.Tag is string f) Open(f); }, 56), Btn("Play on lid", (_, _) => { if (_lib.Selected?.Tag is string f) PlayFolder(f); }),
            Btn("Folder", (_, _) => { if (_lib.Selected?.Tag is string f) Reveal(f); }, 56), Btn("Delete", (_, _) => { if (_lib.Selected?.Tag is string f) Delete(f); }, 56));
        foot.Dock = DockStyle.Bottom;
        _lib.Activated += i => { if (i.Tag is string f) Open(f); };
        pane.Controls.Add(_lib);
        pane.Controls.Add(foot);
        pane.Controls.Add(head);
        return pane;
    }

    Control BuildCreate()
    {
        var p = Pane();
        p.Controls.Add(Cap("Type"));
        _type.Changed += () => _ = PreviewType();
        p.Controls.Add(_type);
        var say = Lbl("What plays here is a preview. Save and Play on lid add it to the animation for you, or choose where it goes:", dim: true); say.MaximumSize = new Size(S(290), 0);
        _type.AddPlaceButtons(say, Row(Primary("Add to end", (_, _) => _ = PlaceType("end")), Btn("Replace animation", (_, _) => _ = PlaceType("replace"))),
            Row(Btn("After this frame", (_, _) => _ = PlaceType("here")), Btn("Preview", (_, _) => _ = PreviewType())));
        p.Controls.Add(_type.Look);
        p.Controls.Add(Cap("Scrolling text"));
        p.Controls.Add(Row(Field("Text", 86), _tText));
        p.Controls.Add(Row(Field("Font", 86), _tFont));
        p.Controls.Add(Row(Field("Height", 86), _tSize));
        p.Controls.Add(Row(Field("Up / down", 86), _tY));
        p.Controls.Add(Row(Field("Motion", 86), _tMode));
        p.Controls.Add(Row(Field("Speed", 86), _tSpeed));
        p.Controls.Add(Row(Field("", 86), _tBold));
        p.Controls.Add(Row(Field("", 86), _tCrisp));
        p.Controls.Add(Row(Primary("Replace animation", (_, _) => Generate(true, true)), Btn("Add to end", (_, _) => Generate(true, false))));
        p.Controls.Add(Cap("Effects"));
        p.Controls.Add(Row(Field("Effect", 86), _eKind));
        p.Controls.Add(Row(Field("Frames", 86), _eLen));
        p.Controls.Add(Row(Primary("Replace animation", (_, _) => Generate(false, true)), Btn("Add to end", (_, _) => Generate(false, false))));
        p.Controls.Add(Lbl("New frames use the brightness set on the left.", dim: true));
        return p;
    }

    Control BuildImport()
    {
        var p = Pane();
        p.Controls.Add(Primary("Choose a picture, GIF or video…", (_, _) => ChooseFile()));
        p.Controls.Add(Lbl("Or drop a file anywhere on this page.", dim: true));
        _fit.Visible = false;
        _fit.Controls.Add(Cap("Fit to the lid"));
        _impInfo.MaximumSize = new Size(S(290), 0);
        _fit.Controls.Add(_impInfo);
        _vid.Visible = false;
        _vid.Controls.Add(Row(Field("Start (s)", 86), _vStart));
        _vid.Controls.Add(Row(Field("Length (s)", 86), _vLen));
        _vid.Controls.Add(Row(Field("Frames/sec", 86), _vFps));
        _vid.Controls.Add(Btn("Re-read clip", (_, _) => _ = ReadClip(true)));
        _vidNote.MaximumSize = new Size(S(290), 0);
        _vid.Controls.Add(_vidNote);
        _fit.Controls.Add(_vid);
        _fit.Controls.Add(Row(Field("Placement", 86), _iMap));
        _fitCtl.Controls.Add(Row(Field("Zoom", 86), _iZoom));
        _fitCtl.Controls.Add(Row(Field("Move ←→", 86), _iX));
        _fitCtl.Controls.Add(Row(Field("Move ↑↓", 86), _iY));
        _fit.Controls.Add(_fitCtl);
        _fit.Controls.Add(Row(Field("Brightness", 86), _iGain));
        _fit.Controls.Add(Row(Field("Hard cutoff", 86), _iThr));
        _fit.Controls.Add(Row(Field("", 86), _iInv));
        _fit.Controls.Add(Row(Primary("Use as new", (_, _) => EndImport("replace")), Btn("Add to end", (_, _) => EndImport("append")), Btn("Cancel", (_, _) => EndImport("cancel"))));
        foreach (var sl in new[] { _iZoom, _iX, _iY, _iGain, _iThr }) sl.ValueChanged += (_, _) => FitChanged();
        _iMap.SelectedIndexChanged += (_, _) => FitChanged();
        _iInv.CheckedChanged += (_, _) => FitChanged();
        p.Controls.Add(_fit);
        p.Controls.Add(Cap("ASUS animations on this PC"));
        var note = Lbl("Includes animations made for other ROG devices. Pick one and refit it to this lid.", dim: true); note.MaximumSize = new Size(S(290), 0);
        p.Controls.Add(note);
        _sources.Clicked += i => { if (i.Tag is string path) _ = ImportFile(path, i.Title); };
        p.Controls.Add(_sources);
        return p;
    }

    Control BuildLid()
    {
        var p = Pane();
        p.Controls.Add(Cap("On the lid now"));
        _onLid.MaximumSize = new Size(S(290), 0);
        p.Controls.Add(_onLid);
        p.Controls.Add(_lidFound);
        p.Controls.Add(Row(Primary("Play this animation", (_, _) => PlayOnLid()), Btn("Stop (dark)", (_, _) => StopLid())));
        p.Controls.Add(Cap("Keyboard with the lid"));
        var with = Lbl("Chosen in the top bar, next to Stop lid. Flash on bursts: fireworks and landing words send colour round the light bar and light the logo. Glow: your colours brighten and dim with the picture. Needs Per-key colours on the Lighting page; holds off while the per-key window is open.", dim: true);
        with.MaximumSize = new Size(S(290), 0);
        p.Controls.Add(with);
        p.Controls.Add(Cap("At start-up"));
        p.Controls.Add(Lbl("Played on the lid whenever this app starts:", dim: true));
        _startCombo.SelectedIndexChanged += (_, _) =>
        {
            if (_quiet) return;
            _s.LidStartup = (_startCombo.SelectedItem as Opt)?.Key is { Length: > 0 } k ? k : null; _s.Save();
            _report(true, _s.LidStartup == null ? "Lid: nothing at start-up" : $"Lid at start-up: {_startCombo.SelectedItem}");
            RefreshLibrary();
        };
        p.Controls.Add(_startCombo);
        p.Controls.Add(Cap("About the lid"));
        foreach (var t in new[]
        {
            "810 white LEDs in a diagonal band: 68 along the slash, 15 across, narrowing by one LED per side on each line. Lid view shows them where they sit; slash view straightens the band so text is easy to draw.",
            "This app writes to the lid directly (USB 0B05:193B). Armoury Crate is not needed, and should stay off: it would fight over the lid.",
            "Animations play at their own frames per second while this app runs. With sections, the intro plays once, the end loops, and the pause plays while the screen is locked; without a pause section the lid holds still then.",
        })
        { var l = Lbl(t, dim: true); l.MaximumSize = new Size(S(290), 0); p.Controls.Add(l); }
        return p;
    }

    /// <summary>Into the page's grid under its heading, as tall as the page allows.</summary>
    public void Attach(TableLayoutPanel grid)
    {
        grid.Controls.Add(this, 0, 1);
        grid.SetColumnSpan(this, 2);
        if (grid.Parent is not Control page) return;
        void Fit()
        {
            var rows = grid.GetRowHeights();
            int h = page.ClientSize.Height - page.Padding.Vertical - (rows.Length > 0 ? rows[0] : S(70)) - Margin.Vertical - S(4);
            int want = Math.Max(S(560), h);
            if (Height != want) { Height = want; grid.PerformLayout(); }
        }
        page.Resize += (_, _) => Fit();
        page.VisibleChanged += (_, _) => { if (page.Visible) { Fit(); RefreshLibrary(); } };
        Fit();
    }

    public override Size GetPreferredSize(Size proposed) => new(S(600), Height);

    // ------------------------------------------------------------------ state

    void Reset(LidProject p)
    {
        _imp?.Dispose(); _imp = null; _fit.Visible = false; CloseVideo();
        StopTyped(); _placed = null; _p = p; _cur = 0; _undo.Clear(); _redo.Clear(); _version = _savedVersion = 0;
        _quiet = true; _name.Text = p.Name; _fps.Value = Math.Clamp(p.Fps, 1, 50); _quiet = false;
        _play.Interval = 1000 / Math.Clamp(p.Fps, 1, 50);
        if (_playing) SetPlaying(false);
        _timeline.Rebuild(); _timeline.Current = 0;
        Render(); SetStatus(); RefreshLibrary();
    }

    (int, List<byte[]>, LidSections) Snapshot() => (_cur, _p.Frames.Select(f => (byte[])f.Clone()).ToList(), _p.Sections);

    void PushUndo() { StopTyped(); _undo.Add(Snapshot()); if (_undo.Count > 40) _undo.RemoveAt(0); _redo.Clear(); MarkDirty(); }

    void RestoreSnap((int cur, List<byte[]> frames, LidSections sections) s)
    {
        StopTyped();
        _p.Frames = s.frames; _p.Sections = s.sections; _cur = Math.Clamp(s.cur, 0, s.frames.Count - 1);
        _timeline.Rebuild(); _timeline.Current = _cur; Render(); MarkDirty();
    }

    void Undo() { if (_undo.Count == 0) return; _redo.Add(Snapshot()); var s = _undo[^1]; _undo.RemoveAt(_undo.Count - 1); RestoreSnap(s); }
    void Redo() { if (_redo.Count == 0) return; _undo.Add(Snapshot()); var s = _redo[^1]; _redo.RemoveAt(_redo.Count - 1); RestoreSnap(s); }

    void MarkDirty()
    {
        _version++;
        SetStatus();
        if (_liveOwner == _p) { _live.Stop(); _live.Start(); }
    }

    void SetStatus(string? msg = null)
    {
        _state.ForeColor = Dirty ? Accent : Dim;
        _state.Text = msg ?? (Dirty ? "● Unsaved changes" : _p.Folder != null ? "Saved in library" : "Not saved yet");
        _undoB.Enabled = _undo.Count > 0; _redoB.Enabled = _redo.Count > 0;
        _count.Text = _p.Frames.Count == 1 ? "1 frame" : $"{_p.Frames.Count} frames";
        _secL.Text = SectionText(); _secClear.Enabled = _p.Sections.Any;
        _quiet = true; _startup.Checked = _p.Folder != null && string.Equals(_s.LidStartup, _p.Folder, StringComparison.OrdinalIgnoreCase); _quiet = false;
    }

    bool OkToDiscard() => !HasUnsaved || MessageBox.Show(this, $"Discard unsaved changes to “{_p.Name}”?", "AniMe Vision", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK;

    /// <summary>
    /// Before the app quits: with unsaved changes, asks whether to save them. False = do not quit
    /// (cancelled, or the save failed). Quitting used to drop them without a word.
    /// </summary>
    public async Task<bool> MayQuit(Func<string, DialogResult>? ask = null)
    {
        if (!HasUnsaved) return true;
        ask ??= text => MessageBox.Show(FindForm(), text, "Amplithian Control", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);
        return ask($"Save the changes to the lid animation “{_name.Text.Trim()}” before quitting?\n\nYes saves it to the library. No quits and loses the changes.") switch
        {
            DialogResult.Yes => await Save(),
            DialogResult.No => true,
            _ => false,
        };
    }

    byte[] Cur => _p.Frames[_cur];

    // ------------------------------------------------------------------ drawing

    void LayoutCenter()
    {
        int pad = S(12), w = Math.Max(S(120), _center.ClientSize.Width - 2 * pad);
        int top = _viewbar.Bottom + S(6);
        bool subSlash = !_slashMain;
        int subW = Math.Min(w, subSlash ? S(300) : S(170));
        int subH = LidView.HeightFor(subSlash, subW);
        int labelH = _subL.PreferredHeight + S(10);
        int avail = Math.Max(S(80), _center.ClientSize.Height - top - pad - subH - labelH);
        int mainW = w;
        int mh = LidView.HeightFor(_slashMain, mainW);
        if (mh > avail) { mainW = Math.Max(S(120), (int)(mainW * (avail / (double)mh))); mh = LidView.HeightFor(_slashMain, mainW); }
        _main.SetBounds(pad, top, mainW, mh);
        _subL.Location = new Point(pad, _main.Bottom + S(8));
        _sub.SetBounds(pad, _subL.Bottom + S(2), subW, subH);
    }

    void Render()
    {
        byte[] f; byte[]? ghost = null;
        if (_imp != null) f = ImpFrame(_playIdx % _imp.Frames.Count);
        else if (_typed != null) f = _typed[_playIdx % _typed.Count];
        else if (_playing) f = _p.Frames[_playIdx % _p.Frames.Count];
        else { f = _overlay ?? Cur; if (_onion.Checked && _cur > 0) ghost = _p.Frames[_cur - 1]; }
        _main.Ghost = ghost; _main.Frame = f; _sub.Frame = f;
    }

    void Tick()
    {
        int n = _imp != null ? _imp.Frames.Count : _typed != null ? _typed.Count : _p.Frames.Count;
        if (n == 0) return;
        _playIdx = (_playIdx + 1) % n;
        Render();
        if (_imp == null && _typed == null) _timeline.Current = _playIdx;
    }

    void SetPlaying(bool p)
    {
        StopTyped();
        _playing = p; _playIdx = _cur; _playB.Text = p ? "Pause" : "Play";
        _play.Interval = 1000 / Math.Clamp(_imp?.Fps ?? _p.Fps, 1, 50);
        _play.Enabled = p || _imp != null;
        if (!p) { _timeline.Current = _cur; Render(); }
    }

    void Select(int n) { StopTyped(); _cur = Math.Clamp(n, 0, _p.Frames.Count - 1); _timeline.Current = _cur; Render(); }

    void SetTool(string t) { _tool = t; foreach (var (k, b) in _tools) Selected(b, k == t); }
    void SetSize(int s) { _size = s; foreach (var (k, b) in _sizes) Selected(b, k == s.ToString()); }
    void SetBright(byte v) { _bright = v; _brightS.Value = v; _brightL.Text = $"BRIGHTNESS {Math.Round(v / 2.55)}%"; }

    void SetView(bool slash)
    {
        _slashMain = slash; _main.Slash = slash; _sub.Slash = !slash;
        Selected(_lidView, !slash); Selected(_slashView, slash);
        _subL.Text = slash ? "Lid view (where the LEDs sit)" : "Slash view (the band straightened: left to right runs down the slash)";
        LayoutCenter(); Render();
    }

    void ShowTab(string t)
    {
        foreach (var (k, b) in _tabs) Selected(b, k == t);
        foreach (var (k, p) in _panes) p.Visible = k == t;
        if (t != "create" && _typed != null) { StopTyped(); Render(); }
        if (t == "import" && !_scanned) _ = ScanSources();
        if (t == "lid") { RefreshLidState(); _lidFound.Text = Lid.Present ? "Lid found (USB 0B05:193B)." : "The lid was not found (USB 0B05:193B)."; }
    }

    // ------------------------------------------------------------------ pointer tools

    void PointerDown(int n, MouseButtons button)
    {
        if (_imp != null || n < 0) return;
        if (_typed != null) { StopTyped(); Render(); return; } // the first click only puts the animation back
        if (_playing) SetPlaying(false);
        var f = Cur;
        if ((ModifierKeys & Keys.Alt) != 0) { if (f[n] != 0) SetBright(f[n]); return; }
        byte v = button == MouseButtons.Right || _tool == "erase" ? (byte)0 : _bright;
        if (_tool == "fill") { PushUndo(); Flood(f, n, v); _timeline.RefreshThumb(_cur); Render(); return; }
        PushUndo();
        _drag = true; _dragV = v; _dragStart = _dragLast = n; _dragBase = (byte[])f.Clone();
        if (_tool is "pen" or "erase") { Stamp(f, I[n], K[n], v, _size); Render(); }
        else Shape(n);
    }

    void PointerDrag(int n)
    {
        if (!_drag || n == _dragLast) return;
        if (_tool is "pen" or "erase") { var f = Cur; byte v = _dragV; Line(_dragLast, n, (i, k) => Stamp(f, i, k, v, _size)); Render(); }
        else Shape(n);
        _dragLast = n;
    }

    void PointerUp()
    {
        if (!_drag) return;
        if (_overlay != null) { _p.Frames[_cur] = _overlay; _overlay = null; }
        _drag = false; _timeline.RefreshThumb(_cur); Render(); MarkDirty();
    }

    void Shape(int end)
    {
        var f = (byte[])_dragBase!.Clone(); byte v = _dragV;
        if (_tool == "line") Line(_dragStart, end, (i, k) => Stamp(f, i, k, v, _size));
        else
        {
            int i0 = Math.Min(I[_dragStart], I[end]), i1 = Math.Max(I[_dragStart], I[end]), k0 = Math.Min(K[_dragStart], K[end]), k1 = Math.Max(K[_dragStart], K[end]);
            for (int k = k0; k <= k1; k++) for (int i = i0; i <= i1; i++)
                if (_solid.Checked || k == k0 || k == k1 || i == i0 || i == i1) Stamp(f, i, k, v, 1);
        }
        _overlay = f; Render();
    }

    // ------------------------------------------------------------------ frames

    void EachTarget(Func<byte[], byte[]> fn)
    {
        if (_imp != null) return;
        PushUndo();
        var targets = _all.Checked ? Enumerable.Range(0, _p.Frames.Count) : new[] { _cur };
        foreach (var n in targets) _p.Frames[n] = fn(_p.Frames[n]);
        _timeline.Rebuild(); Render(); MarkDirty();
    }

    /// <summary>Sets where a section starts, from the current frame.</summary>
    void Mark(Func<LidSections, LidSections> change)
    {
        if (_imp != null) return;
        if (_playing) { int at = _playIdx; SetPlaying(false); Select(at); }
        var to = change(_p.Sections);
        if (to == _p.Sections) return;
        PushUndo(); _p.Sections = to; _timeline.Invalidate(); MarkDirty();
    }

    string SectionText()
    {
        int n = _p.Frames.Count;
        if (!_p.Sections.Any) return "None: the whole animation loops. Pick a frame, then mark where the pause or the end starts.";
        var (p, e) = _p.Sections.Starts(n);
        string Range(int a, int b) => a + 1 == b ? $"{b}" : $"{a + 1}–{b}";
        var parts = new List<string>();
        if (p > 0) parts.Add($"Intro {Range(0, p)} {(e < n ? "once" : "loops")}");
        if (e > p) parts.Add($"Pause {Range(p, e)} while locked");
        if (e < n) parts.Add($"End {Range(e, n)} loops");
        return string.Join("  ·  ", parts);
    }

    void AddFrame(bool dup)
    {
        if (_imp != null) return;
        if (_p.Frames.Count >= MaxFrames) { _report(false, $"An animation can hold up to {MaxFrames} frames"); return; }
        PushUndo();
        _p.Frames.Insert(_cur + 1, dup ? (byte[])Cur.Clone() : Blank());
        _p.Sections = _p.Sections.Shift(_cur, 1, _p.Frames.Count);
        _cur++; _timeline.Rebuild(); Select(_cur); SetStatus();
    }

    void DelFrame()
    {
        if (_imp != null || _p.Frames.Count < 2) return;
        PushUndo(); _p.Frames.RemoveAt(_cur); _p.Sections = _p.Sections.Shift(_cur, -1, _p.Frames.Count); _cur = Math.Min(_cur, _p.Frames.Count - 1);
        _timeline.Rebuild(); Select(_cur); SetStatus();
    }

    void MoveFrame(int d)
    {
        int to = _cur + d;
        if (_imp != null || to < 0 || to >= _p.Frames.Count) return;
        PushUndo(); var f = _p.Frames[_cur]; _p.Frames.RemoveAt(_cur); _p.Frames.Insert(to, f); _cur = to;
        _timeline.Rebuild(); Select(to);
    }

    // ---- typed words (LidType)

    void OpenType()
    {
        if (_imp != null) return;
        ShowTab("create"); ((Panel)_panes["create"]).AutoScrollPosition = Point.Empty;
        _type.StartTyping();
        if (!_type.Empty) _ = PreviewType();
    }

    /// <summary>Back to the animation itself. Also drops a preview still being drawn.</summary>
    void StopTyped()
    {
        _typedRun++;
        if (_typed == null) return;
        _typed = null; _playIdx = _cur; _play.Enabled = _playing || _imp != null;
    }

    async Task<LidType.Result?> DrawTyped()
    {
        var spec = _type.Spec(_bright); int fps = _p.Fps, run = ++_typedRun;
        try
        {
            var r = await Task.Run(() => LidType.Render(spec, fps));
            if (run != _typedRun || IsDisposed) return null; // something newer has happened since
            var secs = r.Frames.Count / (double)fps;
            _type.Info($"{secs:0.0} s, {r.Frames.Count} frames at {fps} fps." + (r.Shrunk ? " Too wide at this height, so the letters were made narrower and shorter to fit." : "") + (r.Hurried ? $" Sped up so every word fits in {MaxFrames} frames." : "") + (r.Cut ? $" Stopped at {MaxFrames} frames: shorten the times." : ""));
            return r;
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.ExternalException or ArgumentException or OutOfMemoryException) { _report(false, "Type: " + e.Message); return null; }
    }

    /// <summary>Plays the typed words in the lid view, without touching the animation.</summary>
    async Task PreviewType()
    {
        if (_imp != null) return;
        if (_type.Empty) { StopTyped(); _type.Info(""); Render(); return; }
        if (await DrawTyped() is not { Frames.Count: > 0 } r) return;
        if (_playing) { _playing = false; _playB.Text = "Play"; _timeline.Current = _cur; }
        _typed = r.Frames; _playIdx = 0; _play.Interval = 1000 / Math.Clamp(_p.Fps, 1, 50); _play.Enabled = true;
        Render();
    }

    /// <summary>
    /// Saving or playing while typed words are previewed means those words: put them in first. In an
    /// empty animation they are all of it; otherwise they go at the end, or in place of the last ones
    /// put in this way or with a button, if those are still there untouched.
    /// </summary>
    void KeepTyped()
    {
        if (_typed is not { Count: > 0 } words || _imp != null) return;
        if (!TypedNew) { StopTyped(); Render(); return; }
        int at = PlacedAt();
        if (at < 0) { ApplyFrames(words, _p.Frames.All(f => f.All(v => v == 0))); Placed(words.Take(_p.Frames.Count - _cur)); return; }
        int old = _placed!.Count, n = Math.Min(words.Count, MaxFrames - (_p.Frames.Count - old));
        PushUndo();
        _p.Frames.RemoveRange(at, old);
        _p.Frames.InsertRange(at, words.Take(n));
        _p.Sections = _p.Sections.Shift(at + old - 1, n - old, _p.Frames.Count);
        Placed(words.Take(n));
        _timeline.Rebuild(); Select(at); MarkDirty(); SetPlaying(true);
        if (n < words.Count) _report(false, $"Only {n} of {words.Count} frames fit: an animation can hold up to {MaxFrames}");
    }

    List<byte[]>? _placed;  // a copy of the typed words last put in the animation
    void Placed(IEnumerable<byte[]> words) => _placed = words.Select(f => (byte[])f.Clone()).ToList();
    /// <summary>Where those are now; -1 if they have been changed or removed.</summary>
    int PlacedAt()
    {
        if (_placed is not { Count: > 0 } w) return -1;
        for (int at = 0; at + w.Count <= _p.Frames.Count; at++)
        {
            int i = 0;
            while (i < w.Count && w[i].AsSpan().SequenceEqual(_p.Frames[at + i])) i++;
            if (i == w.Count) return at;
        }
        return -1;
    }
    /// <summary>Typed words are being previewed that are not in the animation as they are.</summary>
    bool TypedNew => _typed is { Count: > 0 } t && !(PlacedAt() >= 0 && t.Count == _placed!.Count && t.Zip(_placed).All(x => x.First.AsSpan().SequenceEqual(x.Second)));

    async Task PlaceType(string where)
    {
        if (_imp != null) return;
        if (_type.Empty) { _report(false, "Type a word first"); _type.StartTyping(); return; }
        _type.Settle();
        if (await DrawTyped() is not { Frames.Count: > 0 } r) return;
        StopTyped();
        Placed(r.Frames);
        if (where != "here") { ApplyFrames(r.Frames, where == "replace"); return; }
        int room = MaxFrames - _p.Frames.Count, n = Math.Min(room, r.Frames.Count);
        if (n < r.Frames.Count) _report(false, $"Only {n} of {r.Frames.Count} frames fit: an animation can hold up to {MaxFrames}");
        if (n <= 0) return;
        PushUndo();
        _p.Frames.InsertRange(_cur + 1, r.Frames.Take(n));
        _p.Sections = _p.Sections.Shift(_cur, n, _p.Frames.Count);
        _cur++; _timeline.Rebuild(); Select(_cur); MarkDirty(); SetPlaying(true);
    }

    void ApplyFrames(List<byte[]> frames, bool replace, int? fps = null)
    {
        if (frames.Count == 0) return;
        PushUndo();
        if (replace)
        {
            _p.Frames = frames.Take(MaxFrames).ToList(); _p.Sections = LidSections.None; _cur = 0;
            if (fps is { } r) { _p.Fps = Math.Clamp(r, 1, 50); _quiet = true; _fps.Value = _p.Fps; _quiet = false; }
        }
        else
        {
            int room = MaxFrames - _p.Frames.Count;
            _cur = Math.Min(_p.Frames.Count, MaxFrames - 1);
            _p.Frames.AddRange(frames.Take(room));
            if (frames.Count > room) _report(false, $"Stopped at {MaxFrames} frames");
        }
        _timeline.Rebuild(); Select(_cur); MarkDirty();
        SetPlaying(true);
    }

    void Generate(bool text, bool replace)
    {
        if (_imp != null) return;
        var frames = text
            ? LidImport.Text(_tText.Text, _tFont.SelectedItem?.ToString() ?? "Segoe UI", _tSize.Value, _tY.Value, _tMode.SelectedIndex == 0, _tSpeed.Value, _tBold.Checked, _tCrisp.Checked, _bright)
            : LidImport.Effect(((Opt)_eKind.SelectedItem!).Key, (int)_eLen.Value, _bright);
        if (frames.Count == 0) { _report(false, "Type some text first"); return; }
        ApplyFrames(frames, replace);
    }

    // ------------------------------------------------------------------ keys

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (!Visible) return base.ProcessCmdKey(ref msg, keyData);
        Control? c = FindForm()?.ActiveControl;
        while (c is ContainerControl { ActiveControl: { } inner }) c = inner;
        bool typing = c is TextBoxBase or UpDownBase or ComboBox;
        if (keyData == (Keys.Control | Keys.S)) { _ = Save(); return true; }
        if (typing) return base.ProcessCmdKey(ref msg, keyData);
        if (keyData == (Keys.Control | Keys.Z)) { Undo(); return true; }
        if (keyData == (Keys.Control | Keys.Y)) { Redo(); return true; }
        if (_imp != null || (keyData & Keys.Modifiers) != 0) return base.ProcessCmdKey(ref msg, keyData);
        var key = keyData & Keys.KeyCode;
        if (c is Slider && key is Keys.Left or Keys.Right or Keys.Up or Keys.Down) return base.ProcessCmdKey(ref msg, keyData);
        switch (key)
        {
            case Keys.Space: SetPlaying(!_playing); return true;
            case Keys.B: SetTool("pen"); return true;
            case Keys.E: SetTool("erase"); return true;
            case Keys.L: SetTool("line"); return true;
            case Keys.R: SetTool("rect"); return true;
            case Keys.G: SetTool("fill"); return true;
            case Keys.T: OpenType(); return true;
            case Keys.N: AddFrame(false); return true;
            case Keys.D: AddFrame(true); return true;
            case Keys.Oemcomma or Keys.Left: if (_playing) SetPlaying(false); Select(_cur - 1); return true;
            case Keys.OemPeriod or Keys.Right: if (_playing) SetPlaying(false); Select(_cur + 1); return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    // ------------------------------------------------------------------ library

    void RefreshLibrary()
    {
        try { _items = LidLibrary.List(); }
        catch (Exception e) { _report(false, "Library: " + e.Message); _items = new(); }
        string? playing = _player.Wanted ? _player.What : null;
        _lib.SetItems(_items.Select(i => new DarkList.Item(i.Name, $"{i.Frames} frame{(i.Frames == 1 ? "" : "s")} · {i.Fps} fps{(i.FromAniMeStudio ? " · AniMe Studio" : "")}", Picture: LidView.Picture(i.First, S(96)), Tag: i.Folder,
            Badge: Same(i.Folder, playing) ? "ON LID" : Same(i.Folder, _s.LidStartup) ? "START-UP" : null)), _lib.Selected?.Tag);
        _lib.Marked = _p.Folder;
        _quiet = true;
        _startCombo.Items.Clear();
        _startCombo.Items.Add(new Opt("", "Nothing"));
        foreach (var i in _items) _startCombo.Items.Add(new Opt(i.Folder, i.Name + (i.FromAniMeStudio ? " (AniMe Studio)" : "")));
        _startCombo.SelectedIndex = Math.Max(0, _startCombo.Items.Cast<Opt>().ToList().FindIndex(o => Same(o.Key, _s.LidStartup ?? "")));
        _quiet = false;
        SetStatus();
    }

    /// <summary>The same folder (paths compared whole, case ignored); false when either is empty.</summary>
    static bool Same(string? a, string? b)
    {
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
        try { return string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return a == b; }
    }

    void Open(string folder)
    {
        if (!OkToDiscard()) return;
        try { Reset(LidLibrary.Load(folder)); }
        catch (Exception e) { _report(false, $"Open: {e.Message}"); return; }
        if (_p.Frames.Count > 1) SetPlaying(true);
    }

    void AddReadyMade()
    {
        try { int n = LidLibrary.AddReadyMade(); _report(true, n == 0 ? "The ready-made animations are already in the library" : $"Added {n} ready-made animation{(n == 1 ? "" : "s")}"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _report(false, "Ready-made animations: " + e.Message); }
        RefreshLibrary();
    }

    void Delete(string folder)
    {
        var name = _items.FirstOrDefault(i => i.Folder == folder)?.Name ?? Path.GetFileName(folder);
        if (MessageBox.Show(this, $"Remove “{name}” from the library?\nIt is moved to the library's .trash folder, not erased.", "AniMe Vision", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        try { LidLibrary.Delete(folder); }
        catch (Exception e) { _report(false, $"Delete: {e.Message}"); return; }
        if (Same(_p.Folder, folder)) { _p.Folder = null; MarkDirty(); }
        if (Same(_s.LidStartup, folder)) { _s.LidStartup = null; _s.Save(); }
        RefreshLibrary();
    }

    async Task<bool> Save()
    {
        if (_imp != null) { _report(false, "Finish or cancel the import first"); return false; }
        KeepTyped();
        _p.Name = LidLibrary.SafeName(_name.Text.Trim());
        var snap = new LidProject { Folder = _p.Folder, Name = _p.Name, Fps = _p.Fps, Frames = _p.Frames.Select(f => (byte[])f.Clone()).ToList(), Sections = _p.Sections };
        var owner = _p; int version = _version;
        _saveB.Enabled = false; SetStatus("Saving…");
        try
        {
            await Task.Run(() => LidLibrary.Save(snap));
            if (owner == _p)
            {
                _p.Folder = snap.Folder; _p.Name = snap.Name;
                _quiet = true; _name.Text = snap.Name; _quiet = false;
                _savedVersion = version;
            }
            _report(true, $"Saved “{snap.Name}”");
            RefreshLibrary();
            return true;
        }
        catch (Exception e) { _report(false, $"Save: {e.Message}"); SetStatus(); return false; }
        finally { _saveB.Enabled = true; }
    }

    void ExportGif()
    {
        using var d = new SaveFileDialog
        {
            Title = "Export GIF", FileName = LidLibrary.SafeName(_name.Text.Trim()) + "_STRIX.gif",
            Filter = "Strix pixel-editor layout, 680×340 (Armoury Crate)|*.gif|Stock animation layout, 68×49|*.gif|Picture of the lid|*.gif",
            InitialDirectory = _p.Folder ?? Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
        };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            int delay = LidGif.DelayMs(_p.Fps);
            byte[] gif = d.FilterIndex switch
            {
                2 => LidGif.Encode(_p.Frames.Select(LidGif.NativeImage).ToList(), NativeW, NativeH, delay),
                3 => LidGif.Encode(_p.Frames.Select(LidGif.PreviewImage).ToList(), LidGif.PvW, LidGif.PvH, delay),
                _ => LidGif.Encode(_p.Frames.Select(f => Upscale(LidGif.GridImage(f))).ToList(), Cols * 10, Rows * 10, delay),
            };
            File.WriteAllBytes(d.FileName, gif);
            _report(true, $"Exported {Path.GetFileName(d.FileName)}");
        }
        catch (Exception e) { _report(false, $"Export: {e.Message}"); }

        static byte[] Upscale(byte[] px)
        {
            var o = new byte[Cols * 10 * Rows * 10];
            for (int y = 0; y < Rows * 10; y++) for (int x = 0; x < Cols * 10; x++) o[y * Cols * 10 + x] = px[(y / 10) * Cols + x / 10];
            return o;
        }
    }

    static void Reveal(string folder)
    {
        Directory.CreateDirectory(folder);
        Process.Start("explorer.exe", folder);
    }

    // ------------------------------------------------------------------ the lid

    void PlayOnLid()
    {
        KeepTyped();
        var what = _p.Folder ?? _p.Name;
        _player.Play(_p.Frames, _p.Fps, what, _p.Sections);
        _liveOwner = _p;
        _report(Lid.Present, Lid.Present ? $"Lid playing “{_p.Name}”, {_p.Frames.Count} frame{(_p.Frames.Count == 1 ? "" : "s")} at {_p.Fps} fps (edits follow)" : "Lid (USB 0B05:193B) not found");
        RefreshLibrary(); RefreshLidState();
    }

    void PlayFolder(string folder)
    {
        try
        {
            var p = LidLibrary.Load(folder);
            _player.Play(p.Frames, p.Fps, folder, p.Sections);
            _liveOwner = Same(folder, _p.Folder) ? _p : null;
            _report(Lid.Present, Lid.Present ? $"Lid playing “{p.Name}”" : "Lid (USB 0B05:193B) not found");
        }
        catch (Exception e) { _report(false, $"Lid: {e.Message}"); }
        RefreshLibrary(); RefreshLidState();
    }

    void KeyboardWithLid()
    {
        string key = ((Opt)_withCombo.SelectedItem!).Key;
        _s.LidLights = Enum.Parse<LidLightStyle>(key.TrimEnd('+'));
        _s.LidLightsKeys = key.EndsWith('+');
        _s.Save();
        _player.Lights.Keys = _s.LidLightsKeys;
        _player.Lights.Style = _s.LidLights;
        bool ready = _s.LidLights == LidLightStyle.Off || _s.PerKeyActive;
        _report(true, ready ? _s.LidLights == LidLightStyle.Off ? "Keyboard lights: on their own" : $"Keyboard with the lid: {_withCombo.SelectedItem}" : "Keyboard with the lid: saved, and starts once Per-key colours is chosen on the Lighting page");
    }

    void StopLid()
    {
        _player.Stop(blank: true);
        _liveOwner = null;
        _report(true, "Lid: stopped (dark)");
        RefreshLibrary(); RefreshLidState();
    }

    async Task SetStartup(bool on)
    {
        if (on)
        {
            if ((_p.Folder == null || Dirty) && !await Save()) { SetStatus(); return; }
            _s.LidStartup = _p.Folder;
        }
        else if (Same(_s.LidStartup, _p.Folder)) _s.LidStartup = null;
        _s.Save();
        _report(true, on ? $"“{_p.Name}” plays on the lid at start-up" : "Nothing plays on the lid at start-up");
        RefreshLibrary();
    }

    void RefreshLidState()
    {
        if (!_player.Wanted) { _onLid.Text = "Nothing is playing"; return; }
        var what = _player.What;
        var name = _items.FirstOrDefault(i => Same(i.Folder, what))?.Name ?? (what != null && Directory.Exists(what) ? Path.GetFileName(what) : what);
        _onLid.Text = $"{name}{(_player.InPause ? " (pause section: screen locked)" : _player.Paused ? " (paused: screen locked)" : _player.Running ? "" : " (not running)")}";
    }

    // ------------------------------------------------------------------ import

    void ChooseFile()
    {
        using var d = new OpenFileDialog
        {
            Title = "Import to the lid",
            Filter = "Pictures, GIFs and videos|*.gif;*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff;*.ico;*.default;*.mp4;*.m4v;*.mov;*.wmv;*.avi;*.mkv;*.webm;*.3gp;*.ts;*.mts|All files|*.*",
        };
        if (d.ShowDialog(this) == DialogResult.OK) _ = ImportFile(d.FileName);
    }

    async Task ImportFile(string path, string? label = null)
    {
        ShowTab("import");
        if (LidVideo.IsVideo(path)) { await ImportVideo(path); return; }
        CloseVideo();
        SetStatus($"Reading {Path.GetFileName(path)}…");
        try
        {
            var name = label ?? Path.GetFileNameWithoutExtension(path);
            var src = await Task.Run(() => LidImport.Decode(File.ReadAllBytes(path), name));
            StartFit(src, $"{name}: {src.Width}×{src.Height}, {src.Frames.Count} frame{(src.Frames.Count == 1 ? "" : "s")}" + (src.Total > src.Frames.Count ? $" (of {src.Total})" : ""));
        }
        catch (Exception e) { _report(false, $"Import: {(e is ArgumentException or OutOfMemoryException ? "not a picture this app can read" : e.Message)}"); }
        finally { SetStatus(); }
    }

    async Task ImportVideo(string path)
    {
        CloseVideo();
        try
        {
            _vidDur = await Task.Run(() => LidVideo.Duration(path));
            _vidPath = path;
            _quiet = true;
            _vStart.Value = 0;
            _vLen.Value = (decimal)Math.Round(Math.Clamp(_vidDur > 0 ? Math.Min(_vidDur, 10) : 10, 0.1, 600), 1);
            _vFps.SelectedItem = 20;
            _quiet = false;
            await ReadClip(false);
        }
        catch (Exception e) { _report(false, $"Video: {e.Message}"); }
    }

    async Task ReadClip(bool keep)
    {
        if (_vidPath is not { } path) return;
        _vidCancel?.Cancel();
        var cts = _vidCancel = new CancellationTokenSource();
        int fps = _vFps.SelectedItem is int f ? f : 20;
        double start = (double)_vStart.Value, len = (double)_vLen.Value;
        try
        {
            var src = await Task.Run(() => LidVideo.Read(path, start, len, fps, (i, n) => { if (i % 5 == 0) BeginInvoke(() => { if (!cts.IsCancellationRequested) SetStatus($"Reading video… {i} of {n} frames"); }); }, cts.Token));
            if (cts.IsCancellationRequested || _vidPath != path) { src.Dispose(); return; }
            _quiet = true;
            _vLen.Value = (decimal)Math.Round(src.Frames.Count / (double)fps, 2);
            _quiet = false;
            _vidNote.Text = $"The video is {(_vidDur > 0 ? $"{_vidDur:0.0} s" : "of unknown length")}. An animation can hold up to {LidVideo.MaxFrames} frames ({LidVideo.MaxFrames / fps} s at {fps}/s).";
            var info = $"{src.Name}: {src.Width}×{src.Height} video, {src.Frames.Count} frames at {fps}/s";
            if (keep && _imp != null) { _imp.Dispose(); _imp = src; _impCache.Clear(); _impInfo.Text = info; _playIdx = 0; _play.Interval = 1000 / src.Fps; Render(); }
            else StartFit(src, info);
            _vid.Visible = true;
        }
        catch (Exception e) { if (!cts.IsCancellationRequested) _report(false, $"Video: {e.Message}"); }
        finally { SetStatus(); }
    }

    void CloseVideo() { _vidCancel?.Cancel(); _vidCancel = null; _vidPath = null; _vid.Visible = false; }

    void StartFit(LidSource src, string info)
    {
        SetPlaying(false);
        _imp?.Dispose();
        _quiet = true;
        var map = FitOptions.Guess(src.Width, src.Height, src.IsVideo);
        _iMap.SelectedIndex = _iMap.Items.Cast<Opt>().ToList().FindIndex(o => o.Key == map);
        _iZoom.Value = 100; _iX.Value = 0; _iY.Value = 0; _iGain.Value = 20; _iThr.Value = 0; _iInv.Checked = false;
        _quiet = false;
        _impInfo.Text = info;
        _imp = src; _impOpts = null; _impCache.Clear(); _playIdx = 0;
        _fit.Visible = true; _vid.Visible = src.IsVideo;
        _fitCtl.Visible = map is "lid" or "strip";
        _play.Interval = 1000 / Math.Clamp(src.Fps, 1, 50); _play.Enabled = true;
        Render();
    }

    FitOptions Opts() => _impOpts ??= new FitOptions((_iMap.SelectedItem as Opt)?.Key ?? "lid", _iZoom.Value / 100.0, _iX.Value / 200.0, _iY.Value / 200.0, _iGain.Value / 20.0, _iThr.Value, _iInv.Checked);

    void FitChanged()
    {
        if (_quiet || _imp == null) return;
        _impOpts = null; _impCache.Clear();
        _fitCtl.Visible = Opts().Map is "lid" or "strip";
        Render();
    }

    byte[] ImpFrame(int i)
    {
        if (_impCache.TryGetValue(i, out var f)) return f;
        return _impCache[i] = LidImport.Sample(_imp!.Frames[i], Opts());
    }

    void EndImport(string how)
    {
        var imp = _imp;
        if (imp == null) return;
        List<byte[]>? frames = null;
        if (how != "cancel") frames = Enumerable.Range(0, imp.Frames.Count).Select(ImpFrame).ToList();
        _imp = null; _fit.Visible = false; CloseVideo(); _impCache.Clear();
        _play.Enabled = _playing;
        if (frames != null)
        {
            if (how == "replace" && _p.Name == "Untitled" && _p.Folder == null) { _p.Name = imp.Name.Length > 60 ? imp.Name[..60] : imp.Name; _quiet = true; _name.Text = _p.Name; _quiet = false; }
            ApplyFrames(frames, how == "replace", imp.Fps);
        }
        else { _timeline.Current = _cur; Render(); }
        imp.Dispose();
    }

    async Task ScanSources()
    {
        _scanned = true;
        try
        {
            var list = await Task.Run(LidLibrary.ScanSources);
            var items = new List<DarkList.Item>();
            string group = "";
            foreach (var s in list)
            {
                if (s.Group != group) { group = s.Group; items.Add(new DarkList.Item(group, Header: true)); }
                items.Add(new DarkList.Item(s.Name, s.Folder, Tag: s.Path));
            }
            _sources.Text = "None found.";
            _sources.SetItems(items);
        }
        catch (Exception e) { _sources.Text = "Could not look: " + e.Message; }
    }

    // ------------------------------------------------------------------ helpers

    static Label Cap(string t) { var l = Lbl(t.ToUpperInvariant(), dim: true, font: Caps); l.Margin = new Padding(0, S(12), 0, S(4)); return l; }
    static FlowLayoutPanel Flow() => new() { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, BackColor = Card, Margin = Padding.Empty };

    /// <summary>A button of exactly this size (small square ones in the tool column).</summary>
    static GameButton Fixed(GameButton b, int w, int h) { b.AutoSize = false; b.MinimumSize = Size.Empty; b.Padding = Padding.Empty; b.Size = new Size(S(w), S(h)); return b; }

    static TextBox TextIn(int w) => new() { Width = S(w), BackColor = Raised, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle, Font = Body, Margin = new Padding(0, S(6), S(8), S(4)) };

    static NumericUpDown Num(decimal min, decimal max, decimal val, int w, int decimals = 0) => new()
    {
        Minimum = min, Maximum = max, Value = val, DecimalPlaces = decimals, Increment = decimals > 0 ? 0.5m : 1, Width = S(w),
        BackColor = Raised, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle, Font = Body, Margin = new Padding(0, S(6), S(8), S(4)),
    };

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _play.Dispose(); _live.Dispose(); _slow.Dispose(); _imp?.Dispose(); _vidCancel?.Cancel(); }
        base.Dispose(disposing);
    }
}
