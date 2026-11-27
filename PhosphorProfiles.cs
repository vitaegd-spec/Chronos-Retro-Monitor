namespace Chronos;

/// <summary>
/// A display mode.
/// Monochrome: R/G/B is the colour the phosphor emits at full brightness (0..1).
/// Colour: R/G/B is the white-point gain per channel, Saturation and ContrastBoost shape the colour response.
/// </summary>
internal sealed record PhosphorProfile(
    string Key,
    string ShortName,
    string DisplayName,
    float R, float G, float B,
    bool IsColour = false,
    float Saturation = 1f,
    float ContrastBoost = 1f,
    Color? Icon = null)
{
    public Color PeakColor => Color.FromArgb(
        (int)Math.Round(Math.Clamp(R, 0f, 1f) * 255),
        (int)Math.Round(Math.Clamp(G, 0f, 1f) * 255),
        (int)Math.Round(Math.Clamp(B, 0f, 1f) * 255));

    /// <summary>Colour used for the tray icon.</summary>
    public Color IconColor => Icon ?? PeakColor;

    public override string ToString() => DisplayName;
}

internal static class PhosphorProfiles
{
    // Keys "Green", "Amber" and "White" are kept from v0.1.x so existing settings.json files still load.
    public static readonly IReadOnlyList<PhosphorProfile> All = new[]
    {
        // Monochrome phosphors
        new PhosphorProfile("Green",      "Green P1",    "Green P1 - classic terminal",         0.20f, 1.00f, 0.28f),
        new PhosphorProfile("GreenP39",   "Green P39",   "Green P39 - yellow-green (Apple II)", 0.55f, 1.00f, 0.14f),
        new PhosphorProfile("Amber",      "Amber P3",    "Amber P3 - IBM / Wyse terminal",      1.00f, 0.62f, 0.06f),
        new PhosphorProfile("AmberDeep",  "Deep amber",  "Deep amber - orange plasma",          1.00f, 0.45f, 0.00f),
        new PhosphorProfile("White",      "White P4",    "White P4 - cool black & white",       0.88f, 0.94f, 1.00f),
        new PhosphorProfile("PaperWhite", "Paper white", "Paper white - warm black & white",    1.00f, 0.96f, 0.86f),

        // Colour CRT modes
        new PhosphorProfile("CGA", "CGA", "CGA - IBM 5153 (punchy, high contrast)",
            1.00f, 0.96f, 1.00f, IsColour: true, Saturation: 1.75f, ContrastBoost: 1.30f, Icon: Color.FromArgb(255, 85, 255)),
        new PhosphorProfile("EGA", "EGA", "EGA - IBM 5154 (bold 16-colour feel)",
            1.00f, 1.00f, 1.00f, IsColour: true, Saturation: 1.40f, ContrastBoost: 1.15f, Icon: Color.FromArgb(85, 255, 255)),
        new PhosphorProfile("VGA", "VGA", "VGA - IBM 8513 (rich, softer colour)",
            1.00f, 0.97f, 0.92f, IsColour: true, Saturation: 1.12f, ContrastBoost: 1.05f, Icon: Color.FromArgb(120, 170, 255)),
    };

    public static PhosphorProfile Get(string? key) => All.FirstOrDefault(p => p.Key == key) ?? All[0];

    public static bool IsValid(string? key) => All.Any(p => p.Key == key);
}
