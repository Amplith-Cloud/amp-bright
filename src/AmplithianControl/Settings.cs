using System.Text.Json;
using AmplithianControl.Native;

namespace AmplithianControl;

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
    /// <summary>Movement over the per-key colours (runs while the app runs).</summary>
    public AnimKind Animation { get; set; } = AnimKind.None;
    /// <summary>1 slow .. 10 fast.</summary>
    public int AnimSpeed { get; set; } = 5;
    public AnimDirection AnimDirection { get; set; } = AnimDirection.LeftToRight;
    /// <summary>The colour of the wave band and the bar chase.</summary>
    public int AnimColor { get; set; } = unchecked((int)0xFFFFFFFF);
    /// <summary>The lid animation (its library folder) played whenever the app starts; null for none.</summary>
    public string? LidStartup { get; set; }
    /// <summary>What the keyboard's lights do while the lid plays (needs per-key colours).</summary>
    public LidLightStyle LidLights { get; set; } = LidLightStyle.Off;
    /// <summary>The keys too, not only the light bar and the logo.</summary>
    public bool LidLightsKeys { get; set; }
    /// <summary>The main window's last page.</summary>
    public string? Page { get; set; }

    /// <summary>The saved per-key colours padded to the current LED count (older saves are shorter:
    /// the light bar came later), or null when none are saved.</summary>
    public Color[]? PerKey()
    {
        if (PerKeyColors is not { Length: > 0 } saved) return null;
        var c = new Color[Aura.TotalLeds];
        for (int i = 0; i < c.Length; i++) c[i] = Color.FromArgb(i < saved.Length ? saved[i] : AuraColor1);
        return c;
    }

    static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AmplithianControl");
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
