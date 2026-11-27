using Microsoft.Win32;
using System.Runtime.InteropServices;

namespace Chronos;

internal sealed class SettingsForm : Form
{
    private static readonly Color Back = Color.FromArgb(22, 25, 30);
    private static readonly Color Accent = Color.FromArgb(100, 255, 130);

    private sealed record MaskOption(string Key, string Label)
    {
        public override string ToString() => Label;
    }

    private static readonly MaskOption[] MaskOptions =
    {
        new("None", "Off"),
        new("ApertureGrille", "Aperture grille - vertical stripes (VGA / Trinitron)"),
        new("ShadowMask", "Shadow mask - dot triads (CGA / EGA)")
    };

    private readonly AppSettings s;
    private readonly AppSettings snapshot;
    private readonly Action preview, overlayRefresh;
    private bool loading;

    // Scrollable host: a plain auto-scroll panel containing an auto-sizing table docked to the top.
    private readonly Panel scroller = new() { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Back };
    private readonly TableLayoutPanel content = new()
    {
        Dock = DockStyle.Top,
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        ColumnCount = 1,
        Padding = new Padding(24, 16, 24, 24),
        GrowStyle = TableLayoutPanelGrowStyle.AddRows,
        BackColor = Back
    };

    private readonly ComboBox phosphor = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly WheelSafeTrackBar brightness;
    private readonly WheelSafeTrackBar contrast;
    private readonly WheelSafeTrackBar blackLevel;
    private readonly WheelSafeTrackBar hotHighlights;
    private readonly WheelSafeTrackBar colourIntensity;
    private readonly ComboBox maskType = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly WheelSafeTrackBar maskStrength;
    private readonly WheelSafeTrackBar maskSize;
    private readonly CheckBox scanlines = new() { Text = "CRT scanlines", AutoSize = true };
    private readonly WheelSafeTrackBar scanStrength;
    private readonly CheckBox vignette = new() { Text = "Darker corners (vignette)", AutoSize = true };
    private readonly WheelSafeTrackBar vignetteStrength;
    private readonly CheckBox glow = new() { Text = "Soft phosphor glow", AutoSize = true };
    private readonly WheelSafeTrackBar glowStrength;
    private readonly WheelSafeTrackBar glowRadius;
    private readonly CheckBox startEnabled = new() { Text = "Start with effect enabled", AutoSize = true };
    private readonly CheckBox startup = new() { Text = "Start Chronos with Windows", AutoSize = true };
    private readonly Label colourNote;
    private readonly List<(Label label, TrackBar bar, string caption, Func<int, string> fmt)> sliderLabels = new();

    public SettingsForm(AppSettings settings, Action preview, Action overlayRefresh)
    {
        s = settings;
        snapshot = settings.Clone();
        this.preview = preview;
        this.overlayRefresh = overlayRefresh;

        // Sliders need the scroller, so they are created here rather than in field initialisers.
        brightness = Slider(25, 175, 25);
        contrast = Slider(50, 150, 10);
        blackLevel = Slider(0, 20, 2);
        hotHighlights = Slider(0, 100, 10);
        colourIntensity = Slider(50, 150, 10);
        maskStrength = Slider(2, 60, 6);
        maskSize = Slider(1, 3, 1);
        scanStrength = Slider(2, 50, 8);
        vignetteStrength = Slider(0, 45, 5);
        glowStrength = Slider(5, 100, 10);
        glowRadius = Slider(4, 16, 2);

        Text = "Chronos Settings";
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Back;
        ForeColor = Color.Gainsboro;
        Font = new Font("Segoe UI", 10);
        MinimumSize = new Size(480, 420);
        int workHeight = Screen.FromPoint(Cursor.Position).WorkingArea.Height;
        ClientSize = new Size(560, Math.Clamp(workHeight - 80, 400, 900));

        phosphor.Items.AddRange(PhosphorProfiles.All.Cast<object>().ToArray());
        phosphor.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        maskType.Items.AddRange(MaskOptions.Cast<object>().ToArray());
        maskType.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        Add(new Label { Text = "CHRONOS", AutoSize = true, Font = new Font("Consolas", 24, FontStyle.Bold), ForeColor = Accent });
        Add(new Label { Text = "Retro display mask - monochrome and colour CRT", AutoSize = true, ForeColor = Color.Silver });

        Add(Section("DISPLAY MODE"));
        Add(phosphor);
        AddSlider("Brightness", brightness, v => $"{v}%");
        AddSlider("Contrast", contrast, v => $"{v}%");
        AddSlider("Black level (tube floor)", blackLevel, v => $"{v}");
        AddSlider("Hot highlights (monochrome only)", hotHighlights, v => $"{v}%");

        Add(Section("COLOUR CRT  (CGA / EGA / VGA)"));
        AddSlider("Colour intensity", colourIntensity, v => $"{v}%");
        Add(new Label { Text = "Phosphor mask", AutoSize = true, Margin = new Padding(0, 8, 0, 0) });
        Add(maskType);
        AddSlider("Mask strength", maskStrength, v => $"{v}");
        AddSlider("Mask size (pixels per stripe)", maskSize, v => $"{v}");
        colourNote = Note("Select CGA, EGA or VGA above to use these settings. Raise Brightness a little if the mask makes the screen too dark.");
        Add(colourNote);

        Add(Section("CRT"));
        Add(scanlines);
        AddSlider("Scanline strength", scanStrength, v => $"{v}");
        Add(vignette);
        AddSlider("Corner darkness", vignetteStrength, v => $"{v}");

        Add(Section("SOFT GLOW"));
        Add(glow);
        AddSlider("Glow strength", glowStrength, v => $"{v}%");
        AddSlider("Glow radius", glowRadius, v => $"{v}");
        Add(Note("Light bleeds around bright text and UI. Most visible on dark themes and terminals."));

        Add(Section("STARTUP"));
        Add(startEnabled);
        Add(startup);

        scroller.Controls.Add(content);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 58,
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(8),
            BackColor = Back
        };
        var save = new Button { Text = "Save", Width = 100, Height = 34 };
        var cancel = new Button { Text = "Cancel", Width = 100, Height = 34 };
        var defaults = new Button { Text = "Defaults", Width = 100, Height = 34 };
        save.Click += (_, _) => SaveAndClose();
        cancel.Click += (_, _) => Close();
        defaults.Click += (_, _) => { s.ResetTuning(); LoadControls(); Push(); };
        buttons.Controls.Add(save);
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(defaults);

        // Add Fill first, then Bottom: WinForms docks the last-added control first,
        // so the buttons take the bottom strip and the scroller fills the rest.
        Controls.Add(scroller);
        Controls.Add(buttons);
        AcceptButton = save;
        CancelButton = cancel;

        LoadControls();

        phosphor.SelectedIndexChanged += (_, _) => Changed();
        maskType.SelectedIndexChanged += (_, _) => Changed();
        foreach (var bar in new TrackBar[] { brightness, contrast, blackLevel, hotHighlights, colourIntensity, maskStrength, maskSize,
                                             scanStrength, vignetteStrength, glowStrength, glowRadius })
            bar.ValueChanged += (_, _) => Changed();
        foreach (var box in new[] { scanlines, vignette, glow })
            box.CheckedChanged += (_, _) => Changed();
    }

    private void Add(Control c) => content.Controls.Add(c);

    private WheelSafeTrackBar Slider(int min, int max, int tick) => new(scroller)
    {
        Minimum = min,
        Maximum = max,
        TickFrequency = tick,
        LargeChange = tick,
        SmallChange = 1,
        Anchor = AnchorStyles.Left | AnchorStyles.Right,
        BackColor = Back
    };

    private static Label Section(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Margin = new Padding(0, 18, 0, 4),
        Font = new Font("Consolas", 11, FontStyle.Bold),
        ForeColor = Accent
    };

    private static Label Note(string text) => new()
    {
        Text = text,
        AutoSize = true,
        MaximumSize = new Size(480, 0),
        ForeColor = Color.Gray,
        Font = new Font("Segoe UI", 8.5f)
    };

    private void AddSlider(string caption, TrackBar bar, Func<int, string> fmt)
    {
        var label = new Label { AutoSize = true, Margin = new Padding(0, 8, 0, 0) };
        sliderLabels.Add((label, bar, caption, fmt));
        Add(label);
        Add(bar);
    }

    private bool SelectedIsColour => (phosphor.SelectedItem as PhosphorProfile)?.IsColour ?? false;
    private string SelectedMaskKey => (maskType.SelectedItem as MaskOption)?.Key ?? "None";

    private void UpdateSliderLabels()
    {
        foreach (var (label, bar, caption, fmt) in sliderLabels) label.Text = $"{caption}: {fmt(bar.Value)}";

        bool colour = SelectedIsColour;
        hotHighlights.Enabled = !colour;
        colourIntensity.Enabled = colour;
        maskType.Enabled = colour;
        maskStrength.Enabled = colour && SelectedMaskKey != "None";
        maskSize.Enabled = colour && SelectedMaskKey != "None";
        colourNote.Visible = !colour;

        scanStrength.Enabled = scanlines.Checked;
        vignetteStrength.Enabled = vignette.Checked;
        glowStrength.Enabled = glow.Checked;
        glowRadius.Enabled = glow.Checked;
    }

    private void LoadControls()
    {
        loading = true;
        s.Normalize();
        phosphor.SelectedItem = PhosphorProfiles.Get(s.Phosphor);
        brightness.Value = s.Brightness;
        contrast.Value = s.Contrast;
        blackLevel.Value = s.BlackLevel;
        hotHighlights.Value = s.HotHighlights;
        colourIntensity.Value = s.ColourIntensity;
        maskType.SelectedItem = MaskOptions.FirstOrDefault(m => m.Key == s.MaskType) ?? MaskOptions[1];
        maskStrength.Value = s.MaskStrength;
        maskSize.Value = s.MaskSize;
        scanlines.Checked = s.Scanlines;
        scanStrength.Value = s.ScanlineStrength;
        vignette.Checked = s.Vignette;
        vignetteStrength.Value = s.VignetteStrength;
        glow.Checked = s.Glow;
        glowStrength.Value = s.GlowStrength;
        glowRadius.Value = s.GlowRadius;
        startEnabled.Checked = s.StartEnabled;
        startup.Checked = s.StartWithWindows;
        UpdateSliderLabels();
        loading = false;
    }

    private void Changed()
    {
        UpdateSliderLabels();
        if (loading) return;
        s.Phosphor = (phosphor.SelectedItem as PhosphorProfile)?.Key ?? PhosphorProfiles.All[0].Key;
        s.Brightness = brightness.Value;
        s.Contrast = contrast.Value;
        s.BlackLevel = blackLevel.Value;
        s.HotHighlights = hotHighlights.Value;
        s.ColourIntensity = colourIntensity.Value;
        s.MaskType = SelectedMaskKey;
        s.MaskStrength = maskStrength.Value;
        s.MaskSize = maskSize.Value;
        s.Scanlines = scanlines.Checked;
        s.ScanlineStrength = scanStrength.Value;
        s.Vignette = vignette.Checked;
        s.VignetteStrength = vignetteStrength.Value;
        s.Glow = glow.Checked;
        s.GlowStrength = glowStrength.Value;
        s.GlowRadius = glowRadius.Value;
        Push();
    }

    private void Push()
    {
        try { preview(); overlayRefresh(); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Chronos", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    private void SaveAndClose()
    {
        Changed();
        s.StartEnabled = startEnabled.Checked;
        s.StartWithWindows = startup.Checked;
        s.Save();
        using (var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
        {
            if (s.StartWithWindows) key.SetValue("Chronos", $"\"{Application.ExecutablePath}\"");
            else key.DeleteValue("Chronos", false);
        }
        DialogResult = DialogResult.OK;
        Close();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // Cancel, Esc or the X button: undo the live preview.
        if (DialogResult != DialogResult.OK)
        {
            s.CopyFrom(snapshot);
            Push();
        }
        base.OnFormClosing(e);
    }
}

/// <summary>
/// TrackBar that passes mouse-wheel scrolling to the settings page instead of changing its value,
/// so scrolling the window never nudges a slider by accident. Drag, click and arrow keys still work.
/// </summary>
internal sealed class WheelSafeTrackBar : TrackBar
{
    private const int WM_MOUSEWHEEL = 0x020A;
    private readonly Control scrollTarget;

    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    public WheelSafeTrackBar(Control scrollTarget) => this.scrollTarget = scrollTarget;

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_MOUSEWHEEL && scrollTarget.IsHandleCreated)
        {
            SendMessage(scrollTarget.Handle, m.Msg, m.WParam, m.LParam);
            return;
        }
        base.WndProc(ref m);
    }
}
