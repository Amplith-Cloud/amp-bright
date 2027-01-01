using System.Text.Json;
using System.Text.RegularExpressions;
using static AmplithianControl.LidGeometry;

namespace AmplithianControl;

/// <summary>An animation for the lid: frames of 810 brightnesses in AniMe Studio's LED order.</summary>
sealed class LidProject
{
    /// <summary>Its folder in a library; null until it is first saved.</summary>
    public string? Folder;
    public string Name = "Untitled";
    public int Fps = 25;
    public List<byte[]> Frames = new() { Blank() };
    public LidSections Sections = LidSections.None;
}

/// <summary>
/// Saved animations, one folder each with project.json (AniMe Studio's "anime-studio/1" format, so
/// either program opens the other's) and the GIFs AniMe Studio wrote. This app's library is
/// %APPDATA%\AmplithianControl\lid-library; AniMe Studio's own library (%USERPROFILE%\AniMeStudio\library)
/// is listed too, and a project opened from there is saved back there.
/// </summary>
static class LidLibrary
{
    public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AmplithianControl", "lid-library");
    public static readonly string OldDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AniMeStudio", "library");
    const string Format = "anime-studio/1", DeviceName = "Strix 68x34 (810 LEDs)";

    public sealed record Item(string Folder, string Name, int Fps, int Frames, DateTime Modified, bool FromAniMeStudio, byte[] First);

    static readonly Regex ValidId = new("^[a-z0-9][a-z0-9-]{0,60}$");

    public static List<Item> List()
    {
        var items = new List<Item>();
        foreach (var (root, old) in new[] { (Dir, false), (OldDir, true) })
        {
            if (!Directory.Exists(root)) continue;
            foreach (var folder in Directory.GetDirectories(root))
            {
                var pj = Path.Combine(folder, "project.json");
                if (!ValidId.IsMatch(Path.GetFileName(folder)) || !File.Exists(pj)) continue;
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllBytes(pj));
                    var r = doc.RootElement;
                    var frames = r.TryGetProperty("frames", out var fr) && fr.ValueKind == JsonValueKind.Array ? fr : default;
                    int count = frames.ValueKind == JsonValueKind.Array ? frames.GetArrayLength() : 0;
                    byte[] first = Blank();
                    if (count > 0) { var b = Convert.FromBase64String(frames[0].GetString() ?? ""); if (b.Length == N) first = b; }
                    items.Add(new Item(folder, Str(r, "name") ?? Path.GetFileName(folder), Int(r, "fps") ?? 25, count, File.GetLastWriteTime(pj), old, first));
                }
                catch (Exception e) when (e is IOException or JsonException or FormatException or InvalidOperationException or UnauthorizedAccessException) { }
            }
        }
        items.Sort((a, b) => b.Modified.CompareTo(a.Modified));
        return items;
    }

    static string? Str(JsonElement r, string name) => r.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    static int? Int(JsonElement r, string name) => r.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int i) ? i : null;

    public static LidProject Load(string folder)
    {
        using var doc = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(folder, "project.json")));
        var r = doc.RootElement;
        var p = new LidProject { Folder = folder, Name = Str(r, "name") ?? Path.GetFileName(folder), Fps = Math.Clamp(Int(r, "fps") ?? 25, 1, 50), Frames = new() };
        foreach (var f in r.GetProperty("frames").EnumerateArray())
        {
            var b = Convert.FromBase64String(f.GetString() ?? "");
            if (b.Length != N) throw new InvalidDataException("a frame is not 810 LEDs");
            p.Frames.Add(b);
            if (p.Frames.Count >= MaxFrames) break;
        }
        if (p.Frames.Count == 0) p.Frames.Add(Blank());
        if (r.TryGetProperty("sections", out var sec) && sec.ValueKind == JsonValueKind.Object)
            p.Sections = new LidSections(Int(sec, "pause") ?? LidSections.Unset, Int(sec, "end") ?? LidSections.Unset).Tidy(p.Frames.Count);
        return p;
    }

    public static string SafeName(string name)
    {
        name = Regex.Replace(name, "[<>:\"/\\\\|?*\\x00-\\x1f]", "").Trim(' ', '.');
        return name.Length == 0 ? "Untitled" : name[..Math.Min(60, name.Length)];
    }

    static string Slug(string name)
    {
        var s = Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        return s.Length == 0 ? "untitled" : s[..Math.Min(40, s.Length)].TrimEnd('-');
    }

    /// <summary>project.json first (that is the project); then the GIFs, as AniMe Studio wrote them.</summary>
    public static void Save(LidProject p)
    {
        p.Name = SafeName(p.Name);
        if (p.Frames.Count is < 1 or > MaxFrames) throw new InvalidOperationException($"an animation needs 1 to {MaxFrames} frames");
        if (p.Folder == null)
        {
            Directory.CreateDirectory(Dir);
            string b = Slug(p.Name), id = b;
            for (int n = 2; Directory.Exists(Path.Combine(Dir, id)); n++) id = $"{b}-{n}";
            p.Folder = Path.Combine(Dir, id);
        }
        Directory.CreateDirectory(p.Folder);
        using (var fs = File.Create(Path.Combine(p.Folder, "project.json")))
        using (var w = new Utf8JsonWriter(fs))
        {
            w.WriteStartObject();
            w.WriteString("format", Format);
            w.WriteString("device", DeviceName);
            w.WriteString("name", p.Name);
            w.WriteNumber("fps", Math.Clamp(p.Fps, 1, 50));
            // Ours, not AniMe Studio's (it ignores them, and drops them if it saves): first frame of each, from 0.
            var sec = p.Sections.Tidy(p.Frames.Count);
            if (sec.Any)
            {
                w.WriteStartObject("sections");
                if (sec.Pause != LidSections.Unset) w.WriteNumber("pause", sec.Pause);
                if (sec.End != LidSections.Unset) w.WriteNumber("end", sec.End);
                w.WriteEndObject();
            }
            w.WriteStartArray("frames");
            foreach (var f in p.Frames) w.WriteStringValue(Convert.ToBase64String(f));
            w.WriteEndArray();
            w.WriteEndObject();
        }
        LidGif.WriteAll(p.Folder, p.Name, p.Frames, p.Fps);
    }

    /// <summary>Moved to the library's .trash folder, not erased (as AniMe Studio does).</summary>
    public static void Delete(string folder)
    {
        var root = Path.GetDirectoryName(folder)!;
        var trash = Path.Combine(root, ".trash");
        Directory.CreateDirectory(trash);
        Directory.Move(folder, Path.Combine(trash, $"{Path.GetFileName(folder)}-{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}"));
    }

    /// <summary>Copies AniMe Studio's projects into this app's library (those not already here). Returns how many.</summary>
    public static int ImportOld()
    {
        if (!Directory.Exists(OldDir)) return 0;
        Directory.CreateDirectory(Dir);
        int n = 0;
        foreach (var folder in Directory.GetDirectories(OldDir))
        {
            var id = Path.GetFileName(folder);
            var to = Path.Combine(Dir, id);
            if (!ValidId.IsMatch(id) || !File.Exists(Path.Combine(folder, "project.json")) || Directory.Exists(to)) continue;
            Directory.CreateDirectory(to);
            foreach (var f in Directory.GetFiles(folder)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
            n++;
        }
        return n;
    }

    /// <summary>Copies the animations that come with the app into the library (those not already here). Returns how many.</summary>
    public static int AddReadyMade()
    {
        const string prefix = "lid/";
        var app = typeof(LidLibrary).Assembly;
        int n = 0;
        foreach (var res in app.GetManifestResourceNames().Where(r => r.StartsWith(prefix, StringComparison.Ordinal)))
        {
            var to = Path.Combine(Dir, res[prefix.Length..]);
            if (Directory.Exists(to)) continue;
            Directory.CreateDirectory(to);
            using var from = app.GetManifestResourceStream(res)!;
            using var file = File.Create(Path.Combine(to, "project.json"));
            from.CopyTo(file);
            n++;
        }
        return n;
    }

    // ------------------------------------------------------------------ ASUS animations on this PC

    public sealed record Source(string Path, string Name, string Group, string Folder);

    /// <summary>ASUS matrix GIFs already on this PC (this lid's and other devices'), as AniMe Studio finds them.</summary>
    public static List<Source> ScanSources()
    {
        var found = new List<Source>();
        var seen = new HashSet<(string, long)>();
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var pdata = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        var roots = new List<(string, string)>();
        var pkgs = Path.Combine(local, "Packages");
        if (Directory.Exists(pkgs))
            foreach (var pkg in Directory.GetDirectories(pkgs, "B9ECED6F.ArmouryCrate_*"))
            {
                var ls = Path.Combine(pkg, "LocalState");
                roots.Add((Path.Combine(ls, "MatrixDeviceData"), "This lid"));
                roots.Add((Path.Combine(ls, "MatrixSyncGifData"), "Other devices"));
                roots.Add((Path.Combine(ls, "ExternalGifData"), "Imported"));
            }
        roots.Add((Path.Combine(pdata, "ASUS", "ROG Live Service", "MatrixContent"), "This lid"));
        roots.Add((Path.Combine(pdata, "ASUS", "ROG Live Service", "MatrixSyncContent"), "Other devices"));
        roots.Add((Path.Combine(pdata, "ASUS", "ACStore", "UserContent"), "Other devices"));
        foreach (var (root, group) in roots)
        {
            if (!Directory.Exists(root)) continue;
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(root, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).ToList(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            foreach (var path in files.OrderBy(f => f, StringComparer.Ordinal))
            {
                var fn = Path.GetFileName(path); var low = fn.ToLowerInvariant();
                if (!(low.EndsWith(".gif") || low.EndsWith(".default")) || low.Contains("thumbnail")) continue;
                long size;
                try { size = new FileInfo(path).Length; } catch (IOException) { continue; }
                if (!seen.Add((Path.GetFileNameWithoutExtension(low), size))) continue;
                found.Add(new Source(path, Path.GetFileNameWithoutExtension(fn), group, Path.GetFileName(Path.GetDirectoryName(path)!)));
            }
        }
        return found.OrderBy(s => s.Group != "This lid").ThenBy(s => s.Group).ThenBy(s => s.Folder).ThenBy(s => s.Name.ToLowerInvariant()).ToList();
    }
}
