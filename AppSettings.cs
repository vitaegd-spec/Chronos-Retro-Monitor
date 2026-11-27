using System.Text.Json;

namespace Chronos;

public sealed class AppSettings
{
    public static readonly string[] MaskTypes = { "None", "ApertureGrille", "ShadowMask" };

    // Display mode (monochrome phosphor or colour CRT standard)
    public string Phosphor { get; set; } = "Green";
    public int Brightness { get; set; } = 100;
    public int Contrast { get; set; } = 100;
    public int BlackLevel { get; set; } = 4;        // 0..20  - faint floor in black areas
    public int HotHighlights { get; set; } = 35;    // 0..100 - monochrome only: brightest areas burn towards white

    // Colour CRT (CGA / EGA / VGA only)
    public int ColourIntensity { get; set; } = 100; // 50..150 - multiplies the mode's saturation
    public string MaskType { get; set; } = "ApertureGrille";
    public int MaskStrength { get; set; } = 20;     // 2..60
    public int MaskSize { get; set; } = 1;          // 1..3 pixels per phosphor stripe

    // CRT overlay
    public bool Scanlines { get; set; } = true;
    public int ScanlineStrength { get; set; } = 18;
    public bool Vignette { get; set; } = true;
    public int VignetteStrength { get; set; } = 18;

    // Soft glow
    public bool Glow { get; set; }
    public int GlowStrength { get; set; } = 40;     // 5..100
    public int GlowRadius { get; set; } = 8;        // 4..16

    // Startup
    public bool StartEnabled { get; set; }
    public bool StartWithWindows { get; set; }

    private static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Chronos");
    private static string FilePath => Path.Combine(Folder, "settings.json");

    public static AppSettings Load()
    {
        try { return (JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new()).Normalize(); }
        catch { return new(); }
    }

    public AppSettings Normalize()
    {
        if (!PhosphorProfiles.IsValid(Phosphor)) Phosphor = PhosphorProfiles.All[0].Key;
        Brightness = Math.Clamp(Brightness, 25, 175);
        Contrast = Math.Clamp(Contrast, 50, 150);
        BlackLevel = Math.Clamp(BlackLevel, 0, 20);
        HotHighlights = Math.Clamp(HotHighlights, 0, 100);
        ColourIntensity = Math.Clamp(ColourIntensity, 50, 150);
        if (!MaskTypes.Contains(MaskType)) MaskType = "ApertureGrille";
        MaskStrength = Math.Clamp(MaskStrength, 2, 60);
        MaskSize = Math.Clamp(MaskSize, 1, 3);
        ScanlineStrength = Math.Clamp(ScanlineStrength, 2, 50);
        VignetteStrength = Math.Clamp(VignetteStrength, 0, 45);
        GlowStrength = Math.Clamp(GlowStrength, 5, 100);
        GlowRadius = Math.Clamp(GlowRadius, 4, 16);
        return this;
    }

    /// <summary>Restores the look-and-feel defaults. Display mode and startup options are kept.</summary>
    public void ResetTuning()
    {
        var d = new AppSettings();
        Brightness = d.Brightness;
        Contrast = d.Contrast;
        BlackLevel = d.BlackLevel;
        HotHighlights = d.HotHighlights;
        ColourIntensity = d.ColourIntensity;
        MaskType = d.MaskType;
        MaskStrength = d.MaskStrength;
        MaskSize = d.MaskSize;
        Scanlines = d.Scanlines;
        ScanlineStrength = d.ScanlineStrength;
        Vignette = d.Vignette;
        VignetteStrength = d.VignetteStrength;
        Glow = d.Glow;
        GlowStrength = d.GlowStrength;
        GlowRadius = d.GlowRadius;
    }

    public AppSettings Clone() => (AppSettings)MemberwiseClone();

    public void CopyFrom(AppSettings o)
    {
        Phosphor = o.Phosphor;
        Brightness = o.Brightness;
        Contrast = o.Contrast;
        BlackLevel = o.BlackLevel;
        HotHighlights = o.HotHighlights;
        ColourIntensity = o.ColourIntensity;
        MaskType = o.MaskType;
        MaskStrength = o.MaskStrength;
        MaskSize = o.MaskSize;
        Scanlines = o.Scanlines;
        ScanlineStrength = o.ScanlineStrength;
        Vignette = o.Vignette;
        VignetteStrength = o.VignetteStrength;
        Glow = o.Glow;
        GlowStrength = o.GlowStrength;
        GlowRadius = o.GlowRadius;
        StartEnabled = o.StartEnabled;
        StartWithWindows = o.StartWithWindows;
    }

    public void Save()
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(Normalize(), new JsonSerializerOptions { WriteIndented = true }));
    }
}
