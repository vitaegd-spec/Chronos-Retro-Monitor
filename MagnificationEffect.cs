using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Chronos;

internal static class MagnificationEffect
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MagColorEffect
    {
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 25)] public float[] Transform;
    }

    [DllImport("Magnification.dll", SetLastError = true)] private static extern bool MagInitialize();
    [DllImport("Magnification.dll", SetLastError = true)] private static extern bool MagUninitialize();
    [DllImport("Magnification.dll", SetLastError = true)] private static extern bool MagSetFullscreenColorEffect(ref MagColorEffect effect);

    private static bool initialized;

    // Rec.709 / sRGB luminance weights
    private const float WR = 0.2126f, WG = 0.7152f, WB = 0.0722f;

    // Above this luminance the "hot highlight" starts pushing the secondary channels up,
    // so the brightest areas burn towards white like a real phosphor.
    private const float HotKnee = 0.6f;

    public static void Initialize()
    {
        if (!Environment.Is64BitProcess) throw new PlatformNotSupportedException("Chronos must run as a 64-bit application.");
        initialized = MagInitialize();
        if (!initialized) throw new Win32Exception(Marshal.GetLastWin32Error(), "Windows Magnification API could not be initialized.");
    }

    public static void Apply(AppSettings s)
    {
        var p = PhosphorProfiles.Get(s.Phosphor);
        Set(p.IsColour ? BuildColour(p, s) : BuildMono(p, s));
    }

    /// <summary>
    /// Monochrome: per output channel out = black*peak + (1-black) * (L*slope + offset),
    /// where L = contrast-adjusted Rec.709 luminance. Windows clamps the result to 0..1,
    /// which turns the negative hot-highlight offset into a "knee".
    /// </summary>
    private static float[] BuildMono(PhosphorProfile p, AppSettings s)
    {
        float b = Math.Clamp(s.Brightness / 100f, 0.25f, 1.75f);
        float c = Math.Clamp(s.Contrast / 100f, 0.50f, 1.50f);
        float black = Math.Clamp(s.BlackLevel / 100f, 0f, 0.20f);
        float hot = Math.Clamp(s.HotHighlights / 100f, 0f, 1f);

        float[] peak = { p.R, p.G, p.B };
        float[] slope = new float[3];
        float[] offset = new float[3];

        for (int ch = 0; ch < 3; ch++)
        {
            float pk = peak[ch];
            float hotGain = hot * (1f - pk);
            float s1 = pk * b + hotGain / (1f - HotKnee);
            float o1 = -hotGain * HotKnee / (1f - HotKnee);

            float lumSlope = c * s1;
            float lumOffset = (1f - c) * 0.5f * s1 + o1;

            slope[ch] = (1f - black) * lumSlope;
            offset[ch] = black * pk + (1f - black) * lumOffset;
        }

        return new[]
        {
            WR * slope[0], WR * slope[1], WR * slope[2], 0, 0,
            WG * slope[0], WG * slope[1], WG * slope[2], 0, 0,
            WB * slope[0], WB * slope[1], WB * slope[2], 0, 0,
            0,             0,             0,             1, 0,
            offset[0],     offset[1],     offset[2],     0, 1
        };
    }

    /// <summary>
    /// Colour CRT: saturation around Rec.709 luminance, then contrast around mid-grey,
    /// brightness and white-point gain, then a neutral black-level floor.
    /// out_j = black*g_j + (1-black) * g_j * b * (c * sat_j + (1-c)/2)
    /// </summary>
    private static float[] BuildColour(PhosphorProfile p, AppSettings s)
    {
        float b = Math.Clamp(s.Brightness / 100f, 0.25f, 1.75f);
        float c = Math.Clamp(s.Contrast / 100f, 0.50f, 1.50f) * p.ContrastBoost;
        float black = Math.Clamp(s.BlackLevel / 100f, 0f, 0.20f);
        float sat = p.Saturation * Math.Clamp(s.ColourIntensity / 100f, 0.5f, 1.5f);

        float[] w = { WR, WG, WB };
        float[] gain = { p.R, p.G, p.B };
        var m = new float[25];

        for (int i = 0; i < 3; i++)          // input channel (row)
        {
            for (int j = 0; j < 3; j++)      // output channel (column)
            {
                float satIJ = (1f - sat) * w[i] + (i == j ? sat : 0f);
                m[i * 5 + j] = (1f - black) * gain[j] * b * c * satIJ;
            }
        }
        m[3 * 5 + 3] = 1f;                   // alpha passthrough
        for (int j = 0; j < 3; j++)
            m[4 * 5 + j] = black * gain[j] + (1f - black) * gain[j] * b * (1f - c) * 0.5f;
        m[4 * 5 + 4] = 1f;
        return m;
    }

    public static void Reset() => Set(new float[]
    {
        1, 0, 0, 0, 0,
        0, 1, 0, 0, 0,
        0, 0, 1, 0, 0,
        0, 0, 0, 1, 0,
        0, 0, 0, 0, 1
    });

    private static void Set(float[] matrix)
    {
        if (!initialized) return;
        var effect = new MagColorEffect { Transform = matrix };
        if (!MagSetFullscreenColorEffect(ref effect))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Windows rejected the display color effect.");
    }

    public static void Shutdown()
    {
        if (!initialized) return;
        try { Reset(); } finally { MagUninitialize(); initialized = false; }
    }
}
