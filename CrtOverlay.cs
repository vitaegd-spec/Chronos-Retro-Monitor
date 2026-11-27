using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Chronos;

/// <summary>
/// Click-through, per-pixel-alpha layered window (one per monitor) that draws:
///   - optional soft phosphor glow (blurred highlights of the screen underneath)
///   - colour CRT phosphor mask (CGA / EGA / VGA modes only), scanlines and vignette (cached static layer)
/// The window is rendered with UpdateLayeredWindow from a DIB section that is reused every frame.
/// Because the Windows colour effect is applied to the whole desktop, the white glow drawn here
/// is tinted to the selected phosphor automatically.
/// </summary>
internal sealed class CrtOverlay : Form
{
    private readonly AppSettings settings;
    private readonly Rectangle screenBounds;
    private readonly System.Windows.Forms.Timer glowTimer = new() { Interval = 66 }; // ~15 fps
    private readonly ImageAttributes edgeWrap = new();

    // Full-size frame (DIB section shared between GDI and GDI+)
    private IntPtr frameDc, frameDib, frameOldObj, frameBits;
    private Bitmap? frame;
    private Bitmap? staticLayer;

    // Down-scaled screen capture for the glow
    private IntPtr glowDc, glowDib, glowOldObj, glowBits;
    private int glowW, glowH, glowDivider;  // coarse glow grid size and the Glow radius it was built for
    private int[] glowPixels = Array.Empty<int>();
    private float[] lumA = Array.Empty<float>();
    private float[] lumB = Array.Empty<float>();
    private Bitmap? glowSmall;
    private long lastSignature = long.MinValue;

    #region Win32
    private const int WS_EX_LAYERED = 0x00080000;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int WS_EX_TOPMOST = 0x00000008;
    private const int WM_NCHITTEST = 0x0084;
    private const int HTTRANSPARENT = -1;
    private const int ULW_ALPHA = 0x00000002;
    private const byte AC_SRC_OVER = 0x00;
    private const byte AC_SRC_ALPHA = 0x01;
    private const int HALFTONE = 4;
    private const int SRCCOPY = 0x00CC0020;
    private const uint WDA_EXCLUDEFROMCAPTURE = 0x00000011;

    [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct NativeSize { public int Cx, Cy; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct BlendFunction { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public BitmapInfoHeader bmiHeader;
        public uint bmiColors;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref NativePoint pptDst, ref NativeSize psize,
        IntPtr hdcSrc, ref NativePoint pptSrc, int crKey, ref BlendFunction pblend, int dwFlags);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hDC);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr hObject);
    [DllImport("gdi32.dll")] private static extern bool GdiFlush();
    [DllImport("gdi32.dll")] private static extern int SetStretchBltMode(IntPtr hdc, int mode);
    [DllImport("gdi32.dll")] private static extern bool SetBrushOrgEx(IntPtr hdc, int x, int y, IntPtr lppt);
    [DllImport("gdi32.dll")]
    private static extern bool StretchBlt(IntPtr hdcDest, int xDest, int yDest, int wDest, int hDest,
        IntPtr hdcSrc, int xSrc, int ySrc, int wSrc, int hSrc, int rop);
    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BitmapInfo pbmi, uint usage, out IntPtr ppvBits, IntPtr hSection, uint offset);
    #endregion

    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            p.ExStyle |= WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST;
            return p;
        }
    }

    protected override bool ShowWithoutActivation => true;

    public CrtOverlay(Screen screen, AppSettings settings)
    {
        this.settings = settings;
        screenBounds = screen.Bounds;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = screenBounds;
        ShowInTaskbar = false;
        TopMost = true;
        edgeWrap.SetWrapMode(WrapMode.TileFlipXY);
        glowTimer.Tick += (_, _) => GlowTick();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // Keep the overlay out of screen captures, so the glow never captures (and amplifies) itself.
        // Fails silently on Windows builds older than 10 2004; GDI capture without CAPTUREBLT excludes it anyway.
        try { SetWindowDisplayAffinity(Handle, WDA_EXCLUDEFROMCAPTURE); } catch { }
        AllocateFrame();
        Render();
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }
    protected override void OnPaint(PaintEventArgs e) { }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_NCHITTEST) { m.Result = new IntPtr(HTTRANSPARENT); return; }
        base.WndProc(ref m);
    }

    /// <summary>Rebuilds the static layer, (re)configures the glow and pushes a frame.</summary>
    public void Render()
    {
        if (!IsHandleCreated || frame is null) return;
        BuildStaticLayer();
        ConfigureGlow();
        if (settings.Glow && glowSmall is not null)
        {
            lastSignature = long.MinValue;
            ComposeAndPush(CaptureGlow());
        }
        else
        {
            ComposeAndPush(false);
        }
    }

    #region Static layer (phosphor mask + scanlines + vignette)
    private void BuildStaticLayer()
    {
        staticLayer?.Dispose();
        int w = screenBounds.Width, h = screenBounds.Height;
        staticLayer = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(staticLayer);
        g.CompositingMode = CompositingMode.SourceOver;
        g.Clear(Color.FromArgb(0, 0, 0, 0));
        DrawPhosphorMask(g, w, h);
        DrawScanlines(g, w, h);
        DrawVignette(g, w, h);
    }

    /// <summary>
    /// Colour CRT phosphor mask, tiled from a tiny pattern:
    ///   ApertureGrille - vertical R/G/B stripes (Trinitron-style, VGA era)
    ///   ShadowMask     - R/G/B triads, every second row shifted (dot-triad tube, CGA/EGA era)
    /// Each stripe is a faint pure colour drawn over the desktop, which lifts its own channel and
    /// dims the other two - the same way light comes through a real mask.
    /// </summary>
    private void DrawPhosphorMask(Graphics g, int width, int height)
    {
        if (!PhosphorProfiles.Get(settings.Phosphor).IsColour) return;
        if (settings.MaskType is not ("ApertureGrille" or "ShadowMask")) return;

        int size = Math.Clamp(settings.MaskSize, 1, 3);
        int alpha = Math.Clamp(settings.MaskStrength * 3, 6, 180);
        bool shadow = settings.MaskType == "ShadowMask";

        Color[] stripe =
        {
            Color.FromArgb(alpha, 255, 0, 0),
            Color.FromArgb(alpha, 0, 255, 0),
            Color.FromArgb(alpha, 0, 0, 255)
        };

        int tileW = size * 3;
        int tileH = shadow ? size * 2 : 1;
        int rowShift = shadow ? (size * 3 + 1) / 2 : 0;    // half a triad

        using var tile = new Bitmap(tileW, tileH, PixelFormat.Format32bppArgb);
        for (int y = 0; y < tileH; y++)
        {
            int shift = (y >= size) ? rowShift : 0;
            for (int x = 0; x < tileW; x++)
            {
                int stripeIndex = (((x + shift) % tileW) / size) % 3;
                tile.SetPixel(x, y, stripe[stripeIndex]);
            }
        }

        var oldInterp = g.InterpolationMode;
        var oldOffset = g.PixelOffsetMode;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.SmoothingMode = SmoothingMode.None;
        using (var brush = new TextureBrush(tile, WrapMode.Tile))
        {
            g.FillRectangle(brush, 0, 0, width, height);
        }
        g.InterpolationMode = oldInterp;
        g.PixelOffsetMode = oldOffset;
    }

    private void DrawScanlines(Graphics g, int width, int height)
    {
        if (!settings.Scanlines) return;
        int alpha = Math.Clamp(settings.ScanlineStrength * 3, 6, 150);
        g.SmoothingMode = SmoothingMode.None;
        using var brush = new SolidBrush(Color.FromArgb(alpha, 0, 0, 0));
        for (int y = 1; y < height; y += 3) g.FillRectangle(brush, 0, y, width, 1);
    }

    // Vignette is rendered per pixel once and cached; it only changes with size or strength.
    private Bitmap? vignetteCache;
    private int vignetteCacheStrength = -1;

    /// <summary>
    /// Darker corners, rendered per pixel.
    /// v0.3.2: the falloff now starts at the exact centre of the screen and spreads all the way to the
    /// corners using a near-linear curve. The steepest change in darkness is about half that of v0.3.1
    /// (1.2x vs 2.5x the corner darkness per screen-radius), so the gradient is roughly twice as smooth. Triangular (TPDF) dithering of +/-1 alpha step hides the 8-bit steps even
    /// after the Windows colour effect raises contrast, so no rings remain. Maximum corner darkness is
    /// unchanged.
    /// </summary>
    private void DrawVignette(Graphics g, int width, int height)
    {
        if (!settings.Vignette || settings.VignetteStrength <= 0) return;

        if (vignetteCache is null || vignetteCache.Width != width || vignetteCache.Height != height
            || vignetteCacheStrength != settings.VignetteStrength)
        {
            vignetteCache?.Dispose();
            vignetteCache = BuildVignette(width, height, settings.VignetteStrength);
            vignetteCacheStrength = settings.VignetteStrength;
        }

        var oldInterp = g.InterpolationMode;
        var oldOffset = g.PixelOffsetMode;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.None;
        g.CompositingMode = CompositingMode.SourceOver;
        g.DrawImage(vignetteCache, new Rectangle(0, 0, width, height), 0, 0, width, height, GraphicsUnit.Pixel);
        g.InterpolationMode = oldInterp;
        g.PixelOffsetMode = oldOffset;
    }

    private static Bitmap BuildVignette(int width, int height, int strength)
    {
        // Same maximum darkness as before (strength * 4, capped at 180).
        float maxAlpha = Math.Clamp(strength * 4, 0, 180);

        // Distance normalised so the centre is 0 and each corner is exactly 1.
        // A near-linear curve (r^1.2) spreads the darkening evenly over the whole screen, so the change per
        // pixel is as small as possible everywhere. Mid-edge darkness stays close to v0.3.1.
        const float Exponent = 1.2f;

        float cx = (width - 1) * 0.5f, cy = (height - 1) * 0.5f;
        float invX = cx > 0 ? 1f / cx : 0f, invY = cy > 0 ? 1f / cy : 0f;

        var uSq = new float[width];
        for (int x = 0; x < width; x++)
        {
            float u = (x - cx) * invX;
            uSq[x] = u * u * 0.5f;          // half, so u = v = 1 (corner) gives r^2 = 1
        }

        var pixels = new int[width * height];
        for (int y = 0; y < height; y++)
        {
            float v = (y - cy) * invY;
            float vSq = v * v * 0.5f;
            int row = y * width;
            for (int x = 0; x < width; x++)
            {
                float r2 = uSq[x] + vSq;                         // 0 centre .. 1 corners
                if (r2 > 1f) r2 = 1f;
                float target = MathF.Pow(r2, Exponent * 0.5f) * maxAlpha;

                // Triangular-PDF dither: sum of two independent interleaved-gradient noises (range -1..+1 step).
                float n1 = 52.9829189f * (0.06711056f * x + 0.00583715f * y);
                n1 -= MathF.Floor(n1);
                float n2 = 52.9829189f * (0.06711056f * (x + 113) + 0.00583715f * (y + 71));
                n2 -= MathF.Floor(n2);

                int a = (int)MathF.Floor(target + n1 + n2 - 0.5f);
                if (a <= 0) continue;
                if (a > 255) a = 255;
                pixels[row + x] = a << 24;                      // premultiplied black
            }
        }

        var bmp = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
        var data = bmp.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        try
        {
            if (data.Stride == width * 4)
            {
                Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
            }
            else
            {
                for (int y = 0; y < height; y++)
                    Marshal.Copy(pixels, y * width, data.Scan0 + y * data.Stride, width);
            }
        }
        finally { bmp.UnlockBits(data); }
        return bmp;
    }

    #endregion

    #region Soft glow
    // Pipeline (per tick):
    //  1. HALFTONE-capture the monitor at half resolution (thin text strokes keep most of their brightness).
    //  2. Bright-pass each captured pixel, then average it into a coarse grid (cell size = Glow radius).
    //  3. Blur the coarse grid three times (~gaussian) and turn it into a white, premultiplied alpha mask.
    //  4. Bilinear-upscale the mask over the screen. White at alpha a == "screen" blend of the blurred light,
    //     which the Windows colour effect then tints to the phosphor colour.
    private const int CaptureDivider = 2;
    private const float BrightKnee = 0.30f;

    private int capW, capH, cell;
    private int[] capPixels = Array.Empty<int>();
    private float[] lumLocal = Array.Empty<float>();

    private void ConfigureGlow()
    {
        if (!settings.Glow)
        {
            glowTimer.Stop();
            FreeGlow();
            return;
        }

        int divider = Math.Clamp(settings.GlowRadius, 4, 16);
        if (glowSmall is null || divider != glowDivider)
        {
            FreeGlow();
            glowDivider = divider;
            capW = Math.Max(1, screenBounds.Width / CaptureDivider);
            capH = Math.Max(1, screenBounds.Height / CaptureDivider);
            cell = Math.Max(1, divider / CaptureDivider);
            glowW = Math.Max(1, (capW + cell - 1) / cell);
            glowH = Math.Max(1, (capH + cell - 1) / cell);

            glowDc = CreateCompatibleDC(IntPtr.Zero);
            glowDib = CreateDib(capW, capH, out glowBits);
            if (glowDib == IntPtr.Zero) { DeleteDC(glowDc); glowDc = IntPtr.Zero; return; }
            glowOldObj = SelectObject(glowDc, glowDib);

            capPixels = new int[capW * capH];
            int n = glowW * glowH;
            glowPixels = new int[n];
            lumA = new float[n];
            lumB = new float[n];
            lumLocal = new float[n];
            glowSmall = new Bitmap(glowW, glowH, PixelFormat.Format32bppPArgb);
        }
        glowTimer.Start();
    }

    private void GlowTick()
    {
        try
        {
            if (frame is null || glowSmall is null) return;
            if (CaptureGlow()) ComposeAndPush(true);
        }
        catch
        {
            // Never let a capture problem take down the app - drop back to the static overlay.
            glowTimer.Stop();
            FreeGlow();
            ComposeAndPush(false);
        }
    }

    /// <summary>Captures this monitor and turns its bright areas into a blurred glow mask.
    /// Returns false when the screen has not changed since the previous capture.</summary>
    private bool CaptureGlow()
    {
        if (glowSmall is null || glowDc == IntPtr.Zero) return false;

        IntPtr screenDc = GetDC(IntPtr.Zero);
        try
        {
            SetStretchBltMode(glowDc, HALFTONE);
            SetBrushOrgEx(glowDc, 0, 0, IntPtr.Zero);
            // No CAPTUREBLT flag: layered windows (including this overlay) are not captured.
            StretchBlt(glowDc, 0, 0, capW, capH, screenDc,
                screenBounds.Left, screenBounds.Top, screenBounds.Width, screenBounds.Height, SRCCOPY);
        }
        finally { ReleaseDC(IntPtr.Zero, screenDc); }
        GdiFlush();

        Marshal.Copy(glowBits, capPixels, 0, capPixels.Length);

        int n = glowW * glowH;
        Array.Clear(lumA, 0, n);
        long sig = 17;
        const float inv = 1f / (255f * (1f - BrightKnee));
        const int knee8 = (int)(BrightKnee * 255f);

        for (int y = 0; y < capH; y++)
        {
            int row = y * capW;
            int gRow = (y / cell) * glowW;
            for (int x = 0; x < capW; x++)
            {
                int px = capPixels[row + x];
                int l8 = (54 * ((px >> 16) & 0xFF) + 183 * ((px >> 8) & 0xFF) + 19 * (px & 0xFF)) >> 8;
                if ((x & 7) == 0) sig = unchecked(sig * 31 + l8);
                if (l8 > knee8) lumA[gRow + x / cell] += (l8 - knee8) * inv;
            }
        }
        if (sig == lastSignature) return false;
        lastSignature = sig;

        float cellArea = 1f / (cell * cell);
        for (int i = 0; i < n; i++) lumA[i] *= cellArea;
        Array.Copy(lumA, lumLocal, n);   // un-blurred brightness of each cell

        BoxBlur(lumA, lumB, glowW, glowH);
        BoxBlur(lumA, lumB, glowW, glowH);
        BoxBlur(lumA, lumB, glowW, glowH);

        float s = settings.GlowStrength / 100f;
        float gain = 3.5f * s;          // thin text only fills part of a cell, so boost it
        float maxAlpha = 0.15f + 0.45f * s;
        for (int i = 0; i < n; i++)
        {
            // Light spills outward from bright areas, but large bright areas (white pages) are not
            // washed over themselves - that would only fade the dark text inside them.
            float local = lumLocal[i];
            if (local > 1f) local = 1f;
            float v = lumA[i] * gain * (1f - 0.75f * local);
            if (v > maxAlpha) v = maxAlpha;
            int a = (int)(v * 255f);
            glowPixels[i] = a <= 0 ? 0 : (a << 24) | (a << 16) | (a << 8) | a;   // premultiplied white
        }

        var rect = new Rectangle(0, 0, glowW, glowH);
        var data = glowSmall.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        try { Marshal.Copy(glowPixels, 0, data.Scan0, n); }
        finally { glowSmall.UnlockBits(data); }
        return true;
    }

    private static void BoxBlur(float[] src, float[] tmp, int w, int h)
    {
        for (int y = 0; y < h; y++)
        {
            int row = y * w;
            for (int x = 0; x < w; x++)
            {
                int x0 = x > 0 ? x - 1 : 0, x2 = x < w - 1 ? x + 1 : w - 1;
                tmp[row + x] = (src[row + x0] + src[row + x] + src[row + x2]) * (1f / 3f);
            }
        }
        for (int y = 0; y < h; y++)
        {
            int y0 = (y > 0 ? y - 1 : 0) * w, y1 = y * w, y2 = (y < h - 1 ? y + 1 : h - 1) * w;
            for (int x = 0; x < w; x++)
                src[y1 + x] = (tmp[y0 + x] + tmp[y1 + x] + tmp[y2 + x]) * (1f / 3f);
        }
    }

    private void FreeGlow()
    {
        glowSmall?.Dispose();
        glowSmall = null;
        if (glowDc != IntPtr.Zero)
        {
            if (glowOldObj != IntPtr.Zero) SelectObject(glowDc, glowOldObj);
            DeleteDC(glowDc);
        }
        if (glowDib != IntPtr.Zero) DeleteObject(glowDib);
        glowDc = glowDib = glowOldObj = glowBits = IntPtr.Zero;
        glowDivider = 0;
        lastSignature = long.MinValue;
    }
    #endregion

    #region Frame composition
    private void AllocateFrame()
    {
        int w = screenBounds.Width, h = screenBounds.Height;
        if (w <= 0 || h <= 0) return;
        frameDc = CreateCompatibleDC(IntPtr.Zero);
        frameDib = CreateDib(w, h, out frameBits);
        if (frameDib == IntPtr.Zero) { DeleteDC(frameDc); frameDc = IntPtr.Zero; return; }
        frameOldObj = SelectObject(frameDc, frameDib);
        frame = new Bitmap(w, h, w * 4, PixelFormat.Format32bppPArgb, frameBits);
    }

    private void ComposeAndPush(bool withGlow)
    {
        if (frame is null || !IsHandleCreated) return;
        int w = screenBounds.Width, h = screenBounds.Height;
        var full = new Rectangle(0, 0, w, h);

        using (var g = Graphics.FromImage(frame))
        {
            g.CompositingMode = CompositingMode.SourceCopy;
            g.Clear(Color.FromArgb(0, 0, 0, 0));

            if (withGlow && glowSmall is not null)
            {
                g.InterpolationMode = InterpolationMode.Bilinear;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(glowSmall, full, 0, 0, glowW, glowH, GraphicsUnit.Pixel, edgeWrap);
            }

            if (staticLayer is not null)
            {
                g.CompositingMode = CompositingMode.SourceOver;
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.None;
                g.DrawImage(staticLayer, full, 0, 0, w, h, GraphicsUnit.Pixel);
            }
        }
        GdiFlush();

        IntPtr screenDc = GetDC(IntPtr.Zero);
        try
        {
            var size = new NativeSize { Cx = w, Cy = h };
            var source = new NativePoint { X = 0, Y = 0 };
            var dest = new NativePoint { X = screenBounds.Left, Y = screenBounds.Top };
            var blend = new BlendFunction { BlendOp = AC_SRC_OVER, BlendFlags = 0, SourceConstantAlpha = 255, AlphaFormat = AC_SRC_ALPHA };
            UpdateLayeredWindow(Handle, screenDc, ref dest, ref size, frameDc, ref source, 0, ref blend, ULW_ALPHA);
        }
        finally { ReleaseDC(IntPtr.Zero, screenDc); }
    }

    private static IntPtr CreateDib(int w, int h, out IntPtr bits)
    {
        var bmi = new BitmapInfo
        {
            bmiHeader = new BitmapInfoHeader
            {
                biSize = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
                biWidth = w,
                biHeight = -h,          // top-down, matches GDI+ scan order
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0       // BI_RGB
            }
        };
        return CreateDIBSection(IntPtr.Zero, ref bmi, 0, out bits, IntPtr.Zero, 0);
    }

    private void FreeFrame()
    {
        frame?.Dispose();
        frame = null;
        staticLayer?.Dispose();
        staticLayer = null;
        vignetteCache?.Dispose();
        vignetteCache = null;
        vignetteCacheStrength = -1;
        if (frameDc != IntPtr.Zero)
        {
            if (frameOldObj != IntPtr.Zero) SelectObject(frameDc, frameOldObj);
            DeleteDC(frameDc);
        }
        if (frameDib != IntPtr.Zero) DeleteObject(frameDib);
        frameDc = frameDib = frameOldObj = frameBits = IntPtr.Zero;
    }
    #endregion

    private bool resourcesFreed;

    protected override void Dispose(bool disposing)
    {
        if (resourcesFreed) { base.Dispose(disposing); return; }
        resourcesFreed = true;
        if (disposing)
        {
            glowTimer.Stop();
            glowTimer.Dispose();
            edgeWrap.Dispose();
        }
        FreeGlow();
        FreeFrame();
        base.Dispose(disposing);
    }
}

