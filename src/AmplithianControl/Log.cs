namespace AmplithianControl;

/// <summary>A short diagnostic log in %LOCALAPPDATA%\AmplithianControl\log.txt (kept under 256 KB).</summary>
static class Log
{
    static readonly object Gate = new();
    static readonly string PathName = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AmplithianControl", "log.txt");

    public static void Write(string what)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(PathName)!);
                var f = new FileInfo(PathName);
                if (f.Exists && f.Length > 256 * 1024) File.Move(PathName, PathName + ".old", true);
                File.AppendAllText(PathName, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}  {what}{Environment.NewLine}");
            }
        }
        catch { } // logging must never take the app down
    }
}
