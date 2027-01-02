using static AmplithianControl.Theme;
using Timer = System.Windows.Forms.Timer;

namespace AmplithianControl;

/// <summary>
/// The Type controls: the words, how each letter enters (all alike, or picked letter by letter), how long
/// the word stays and how it leaves. Previews itself a moment after any change.
/// </summary>
sealed class LidTypePanel : FlowLayoutPanel
{
    readonly TextBox _text = new() { Width = S(282), MaxLength = 60, BackColor = Raised, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle, Font = Title, Margin = new Padding(0, S(4), 0, S(4)) };
    readonly FlowLayoutPanel _chips = new() { AutoSize = true, MaximumSize = new Size(S(290), 0), WrapContents = true, BackColor = Color.Transparent, Margin = Padding.Empty };
    readonly Label _which = Lbl("", dim: true, font: Small), _info = Lbl("", dim: true);
    readonly ComboBox _in = Combo(LidType.InNames.Select(x => (object)new Pick<LetterIn>(x.key, x.name)), 176), _out = Combo(LidType.OutNames.Select(x => (object)new Pick<LetterOut>(x.key, x.name)), 176),
        _font = Combo(LidImport.Fonts, 176), _lay = Combo(new object[] { "Upright", "Along the slash" }, 176);
    readonly NumericUpDown _enters = Sec(0.1m, 5, 0.6m), _between = Sec(0, 5, 0.2m), _hold = Sec(0, 25, 2), _exits = Sec(0.1m, 5, 0.5m);
    readonly Toggle _bold = Chk("Bold"), _one = Chk("One by one"), _words = Chk("One word at a time");
    readonly Slider _height = new() { Minimum = 30, Maximum = 100, Value = 90, Width = S(176) };
    readonly Timer _soon = new() { Interval = 200 };
    /// <summary>Font, height and the like: shown under the buttons that place the word.</summary>
    public readonly FlowLayoutPanel Look = new() { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, BackColor = Card, Margin = Padding.Empty };
    LetterIn _all = LetterIn.Spring;
    readonly Dictionary<int, LetterIn> _own = new();     // letters that enter their own way, counted without spaces
    int _letter = -1;                                    // the letter being set; -1 for all of them
    bool _quiet;

    sealed record Pick<T>(T Key, string Name) { public override string ToString() => Name; }

    /// <summary>The buttons that put the words in the animation, right under them so they are always in view.</summary>
    public void AddPlaceButtons(params Control[] rows) { int at = Controls.IndexOf(_text); foreach (var r in rows) { Controls.Add(r); Controls.SetChildIndex(r, ++at); } }

    /// <summary>Raised shortly after a change, when a preview is due.</summary>
    public event Action? Changed;

    public LidTypePanel()
    {
        FlowDirection = FlowDirection.TopDown; WrapContents = false; AutoSize = true; BackColor = Card; Margin = Padding.Empty;
        _info.MaximumSize = _which.MaximumSize = new Size(S(290), 0);
        _quiet = true;
        _in.SelectedIndex = _out.SelectedIndex = _lay.SelectedIndex = 0; _font.SelectedItem = "Segoe UI"; _bold.Checked = _words.Checked = true;
        _quiet = false;
        Controls.Add(_text);
        Controls.Add(_chips);
        Controls.Add(_which);
        Controls.Add(Row(Field("Enter", 86), _in));
        Controls.Add(Row(Field("Takes (s)", 86), _enters, Field("Apart (s)", 62), _between));
        Controls.Add(Row(Field("Stays (s)", 86), _hold));
        Controls.Add(Row(Field("Leave", 86), _out));
        Controls.Add(Row(Field("Takes (s)", 86), _exits, _one));
        Controls.Add(_info);
        Look.Controls.Add(Row(Field("Font", 86), _font));
        Look.Controls.Add(Row(Field("Height", 86), _height));
        Look.Controls.Add(Row(Field("Letters", 86), _lay));
        Look.Controls.Add(Row(Field("", 86), _bold));
        Look.Controls.Add(Row(Field("", 86), _words));

        _text.TextChanged += (_, _) => { int n = Letters.Count; foreach (var k in _own.Keys.Where(k => k >= n).ToList()) _own.Remove(k); if (_letter >= n) _letter = -1; Chips(); Soon(); };
        _in.SelectedIndexChanged += (_, _) =>
        {
            if (_quiet || _in.SelectedItem is not Pick<LetterIn> p) return;
            if (_letter < 0) { _all = p.Key; _own.Clear(); } else if (p.Key == _all) _own.Remove(_letter); else _own[_letter] = p.Key;
            Mark(); Soon();
        };
        foreach (var c in new[] { _out, _font, _lay }) c.SelectedIndexChanged += (_, _) => Soon();
        foreach (var n in new[] { _enters, _between, _hold, _exits }) n.ValueChanged += (_, _) => Soon();
        foreach (var t in new[] { _bold, _one, _words }) t.CheckedChanged += (_, _) => Soon();
        _height.ValueChanged += (_, _) => Soon();
        _soon.Tick += (_, _) => { _soon.Stop(); Changed?.Invoke(); };
        Chips();
    }

    List<string> Letters => LidType.Split(_text.Text).Where(c => !string.IsNullOrWhiteSpace(c)).ToList();
    public bool Empty => Letters.Count == 0;
    public string Words { get => _text.Text; set => _text.Text = value; }
    /// <summary>Drop a preview that is due: the word is being placed now.</summary>
    public void Settle() => _soon.Stop();
    public void Info(string s) => _info.Text = s;
    public void StartTyping() { _text.Focus(); _text.SelectAll(); }

    public TypeSpec Spec(byte bright) => new(_text.Text, _font.SelectedItem?.ToString() ?? "Segoe UI", _bold.Checked, _height.Value, _lay.SelectedIndex == 1, _words.Checked,
        Enumerable.Range(0, Letters.Count).Select(How).ToArray(), (double)_enters.Value, (double)_between.Value, (double)_hold.Value,
        ((Pick<LetterOut>)_out.SelectedItem!).Key, (double)_exits.Value, _one.Checked, bright);

    LetterIn How(int k) => _own.TryGetValue(k, out var h) ? h : _all;

    void Soon() { _exits.Enabled = _one.Enabled = _out.SelectedItem is Pick<LetterOut> { Key: not (LetterOut.Stay or LetterOut.Cut) }; if (_quiet) return; _soon.Stop(); _soon.Start(); }

    /// <summary>One button per letter, and "All".</summary>
    void Chips()
    {
        _chips.SuspendLayout();
        foreach (var c in _chips.Controls.Cast<Control>().ToList()) { _chips.Controls.Remove(c); c.Dispose(); }
        var l = Letters;
        for (int k = -1; k < l.Count && l.Count > 0; k++)
        {
            int at = k;
            var b = Btn(k < 0 ? "All" : l[k].Replace("&", "&&"), (_, _) => Choose(at));
            b.AutoSize = false; b.MinimumSize = Size.Empty; b.Padding = Padding.Empty; b.Size = new Size(S(k < 0 ? 44 : 30), S(30)); b.Margin = new Padding(0, S(2), S(4), S(2)); b.Tag = k;
            _chips.Controls.Add(b);
        }
        _chips.ResumeLayout();
        Choose(_letter);
    }

    void Choose(int k)
    {
        _letter = k;
        _quiet = true; _in.SelectedIndex = Array.FindIndex(LidType.InNames, x => x.key == (k < 0 ? _all : How(k))); _quiet = false;
        Mark();
    }

    void Mark()
    {
        foreach (var b in _chips.Controls.OfType<Button>()) { int k = (int)b.Tag!; Selected(b, k == _letter); b.ForeColor = _own.ContainsKey(k) ? Warn : Theme.Text; }
        _which.Text = Empty ? "Type a word above." : _letter < 0 ? "Setting how every letter enters. Click a letter to give it its own way in." : $"Setting only letter {_letter + 1}, “{Letters[_letter]}”. Letters with their own way in are orange.";
    }

    static NumericUpDown Sec(decimal min, decimal max, decimal v) => new()
    {
        Minimum = min, Maximum = max, Value = v, DecimalPlaces = 1, Increment = 0.1m, Width = S(58),
        BackColor = Raised, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle, Font = Body, Margin = new Padding(0, S(6), S(8), S(4)),
    };

    protected override void Dispose(bool disposing) { if (disposing) _soon.Dispose(); base.Dispose(disposing); }
}
