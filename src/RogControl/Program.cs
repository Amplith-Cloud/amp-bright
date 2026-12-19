namespace RogControl;

static class Program
{
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetDpiForSystem();

    [STAThread]
    static void Main(string[] args)
    {
        if (args.Contains("--selftest")) { SelfTest(); return; }
        using var single = new Mutex(true, @"Local\RogControl.SingleInstance", out bool first);
        if (!first) return;
        ApplicationConfiguration.Initialize();
        Theme.Scale = GetDpiForSystem() / 96f;
        Application.Run(new MainForm(startInTray: args.Contains("--tray")));
    }

    /// <summary>
    /// Writes values the laptop already has (nothing visible changes) and records whether each write
    /// was accepted, to %APPDATA%\RogControl\selftest.txt.
    /// </summary>
    static void SelfTest()
    {
        var log = new System.Text.StringBuilder($"ROG Control self-test {DateTime.Now:s}\n");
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
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RogControl");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "selftest.txt"), log.ToString());
    }
}
