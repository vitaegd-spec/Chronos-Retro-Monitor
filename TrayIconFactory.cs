using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace Chronos;

internal static class TrayIconFactory
{
    [DllImport("user32.dll", SetLastError = true)] private static extern bool DestroyIcon(IntPtr hIcon);

    public static Icon Create(string phosphor, bool enabled = false)
    {
        Color glow = PhosphorProfiles.Get(phosphor).IconColor;
        if (!enabled) glow = Color.FromArgb(150, glow.R / 2 + 40, glow.G / 2 + 40, glow.B / 2 + 40);

        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var bezel = new SolidBrush(Color.FromArgb(45, 48, 52));
            using var screen = new SolidBrush(Color.FromArgb(8, 12, 10));
            using var pen = new Pen(glow, 3f);
            using var stand = new SolidBrush(Color.FromArgb(90, 95, 100));
            g.FillRectangle(bezel, 2, 3, 28, 22);
            g.FillRectangle(screen, 5, 6, 22, 16);
            g.DrawArc(pen, 9, 8, 13, 12, 45, 270);
            g.FillRectangle(stand, 12, 25, 8, 3);
            g.FillRectangle(stand, 8, 28, 16, 2);
        }

        IntPtr hIcon = bmp.GetHicon();
        try { return (Icon)Icon.FromHandle(hIcon).Clone(); }
        finally { DestroyIcon(hIcon); }
    }
}
