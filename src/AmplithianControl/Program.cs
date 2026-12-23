namespace AmplithianControl;

static class Program
{
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetDpiForSystem();

    [STAThread]
    static void Main(string[] args)
    {
        if (args.Contains("--selftest")) { SelfTest(); return; }
        using var single = new Mutex(true, @"Local\AmplithianControl.SingleInstance", out bool first);
        if (!first) return;
        MoveOldData();
        ApplicationConfiguration.Initialize();
        Theme.Scale = GetDpiForSystem() / 96f;
        Application.Run(new MainForm(startInTray: args.Contains("--tray")));
    }

    /// <summary>
    /// The app was called ROG Control until 0.2. Its settings, key map, lid library and log move to
    /// the new folders once; absolute paths inside settings.json are rewritten to match.
    /// </summary>
    static void MoveOldData()
    {
        foreach (var root in new[] { Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.LocalApplicationData })
        {
            var old = Path.Combine(Environment.GetFolderPath(root), "RogControl");
            var now = Path.Combine(Environment.GetFolderPath(root), "AmplithianControl");
            if (!Directory.Exists(old) || Directory.Exists(now)) continue;
            try
            {
                Directory.Move(old, now);
                var settings = Path.Combine(now, "settings.json");
                if (File.Exists(settings))
                    File.WriteAllText(settings, File.ReadAllText(settings).Replace(@"\\RogControl\\", @"\\AmplithianControl\\"));
            }
            catch { /* left where it is: the app then starts with defaults rather than failing */ }
        }
    }

    /// <summary>
    /// Writes values the laptop already has (nothing visible changes) and records whether each write
    /// was accepted, to %APPDATA%\AmplithianControl\selftest.txt.
    /// </summary>
    static void SelfTest()
    {
        var log = new System.Text.StringBuilder($"Amplithian Control self-test {DateTime.Now:s}\n");
        using var acpi = new Native.AtkAcpi();
        log.AppendLine($"ATKACPI open: {acpi.IsOpen}");
        foreach (var (name, id) in new[] { ("BootSound", Native.AtkAcpi.BootSound), ("PanelOverdrive", Native.AtkAcpi.PanelOverdrive) })
        {
            var v = acpi.Get(id);
            log.AppendLine(v is { } cur ? $"{name}: read {cur}, write same value accepted: {acpi.Set(id, cur)}" : $"{name}: not readable, skipped");
        }
        foreach (var d in Native.Hid.Find(Native.Aura.Vid, Native.Aura.KeyboardPid, 0xFF31))
            log.AppendLine($"HID FF31:{d.Usage:X4} report 0x{d.FeatureReportId:X2} feature {d.FeatureLength}");
        log.AppendLine($"Aura brightness 3 accepted: {Native.Aura.SetBrightness(3)}");
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AmplithianControl");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "selftest.txt"), log.ToString());
    }
}
