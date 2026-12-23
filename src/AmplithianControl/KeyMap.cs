using System.Text.Json;
using AmplithianControl.Native;

namespace AmplithianControl;

/// <summary>
/// Which key each keyboard LED sits under, learnt on this laptop (LED lit, user presses the key).
/// Kept in %APPDATA%\AmplithianControl\keymap.json.
/// </summary>
public sealed class KeyMap
{
    /// <summary>LED index to key name.</summary>
    public Dictionary<int, string> Labels { get; set; } = new() { [21] = "Esc" }; // 21 = Esc, seen 2026-12-21
    /// <summary>LEDs that lit nothing when tried: hidden from the editor.</summary>
    public HashSet<int> Absent { get; set; } = new();
    /// <summary>The last LED the mapping reached, to resume from.</summary>
    public int LearnedUpTo { get; set; } = -1;

    public bool IsMapped => LearnedUpTo >= Aura.TotalLeds - 1;

    static readonly string File_ = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AmplithianControl", "keymap.json");
    static readonly JsonSerializerOptions Opts = new() { WriteIndented = true };

    public static KeyMap Load()
    {
        try { return File.Exists(File_) ? JsonSerializer.Deserialize<KeyMap>(File.ReadAllText(File_), Opts) ?? new() : new(); }
        catch { return new(); }
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(File_)!);
        File.WriteAllText(File_, JsonSerializer.Serialize(this, Opts));
    }

    public string Name(int led) => Labels.TryGetValue(led, out var n) ? n : (led >= Aura.BarStart ? $"Bar {led - Aura.BarStart + 1}" : led >= Aura.KeyLeds ? $"Zone {led - Aura.KeyLeds + 1}" : $"#{led}");
}
