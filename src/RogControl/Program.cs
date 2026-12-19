namespace RogControl;

static class Program
{
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetDpiForSystem();

    [STAThread]
    static void Main(string[] args)
    {
        using var single = new Mutex(true, @"Local\RogControl.SingleInstance", out bool first);
        if (!first) return;
        ApplicationConfiguration.Initialize();
        Theme.Scale = GetDpiForSystem() / 96f;
        Application.Run(new MainForm(startInTray: args.Contains("--tray")));
    }
}
