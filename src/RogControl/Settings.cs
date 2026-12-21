using System.Text.Json;
using RogControl.Native;

namespace RogControl;

/// <summary>What the user last chose; applied again at sign-in. Null means "never set here: leave it".</summary>
public sealed class Settings
{
    public int? PerformanceMode { get; set; }
    public int? BatteryLimit { get; set; }
    public AuraMode? AuraMode { get; set; }
    public int AuraColor1 { get; set; } = unchecked((int)0xFFFF0000);
    public int AuraColor2 { get; set; } = unchecked((int)0xFF0000FF);
    public AuraSpeed AuraSpeed { get; set; } = Native.AuraSpeed.Medium;
    public int? AuraBrightness { get; set; }
    public AuraPower? AuraPower { get; set; }
    /// <summary>True when the per-key colours, not AuraMode, are what the keyboard shows.</summary>
    public bool PerKeyActive { get; set; }
    /// <summary>ARGB per LED, Aura.TotalLeds long.</summary>
    public int[]? PerKeyColors { get; set; }

    static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RogControl");
    static readonly string File_ = Path.Combine(Dir, "settings.json");
    static readonly JsonSerializerOptions Opts = new() { WriteIndented = true };

    public static Settings Load()
    {
        try { return File.Exists(File_) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(File_), Opts) ?? new() : new(); }
        catch { return new(); }
    }

    public void Save()
    {
        Directory.CreateDirectory(Dir);
        File.WriteAllText(File_, JsonSerializer.Serialize(this, Opts));
    }
}
