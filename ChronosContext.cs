using Microsoft.Win32;
using System.Runtime.InteropServices;

namespace Chronos;

internal sealed class ChronosContext : ApplicationContext
{
    private const string Version = "0.3.3";

    private readonly AppSettings settings = AppSettings.Load();
    private readonly NotifyIcon? tray;
    private readonly ToolStripMenuItem enabledItem = new("Enable mask");
    private readonly ToolStripMenuItem glowItem = new("Soft glow");
    private readonly List<ToolStripMenuItem> phosphorItems = new();
    private readonly List<CrtOverlay> overlays = new();
    private readonly HotkeyWindow? hotkeys;

    // Lets "Chronos.exe --exit" (used by the BAT files) close this instance cleanly.
    private readonly Control invoker = new();
    private readonly EventWaitHandle? exitSignal;
    private readonly RegisteredWaitHandle? exitWait;

    private bool enabled;
    private bool exiting;

    public ChronosContext()
    {
        try { MagnificationEffect.Initialize(); }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Chronos startup error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            ExitThread();
            return;
        }

        var menu = new ContextMenuStrip();
        enabledItem.CheckOnClick = true;
        enabledItem.Click += (_, _) => SetEnabled(enabledItem.Checked);
        menu.Items.Add(enabledItem);

        var modes = new ToolStripMenuItem("Display mode");
        modes.DropDownItems.Add(new ToolStripMenuItem("Monochrome") { Enabled = false });
        AddModeItems(modes, PhosphorProfiles.All.Where(p => !p.IsColour));
        modes.DropDownItems.Add(new ToolStripSeparator());
        modes.DropDownItems.Add(new ToolStripMenuItem("Colour CRT") { Enabled = false });
        AddModeItems(modes, PhosphorProfiles.All.Where(p => p.IsColour));
        menu.Items.Add(modes);

        glowItem.CheckOnClick = true;
        glowItem.Checked = settings.Glow;
        glowItem.Click += (_, _) =>
        {
            settings.Glow = glowItem.Checked;
            settings.Save();
            RefreshOverlays();
        };
        menu.Items.Add(glowItem);

        menu.Items.Add("Settings...", null, (_, _) => ShowSettings());
        menu.Items.Add("About", null, (_, _) => MessageBox.Show(
            $"Chronos v{Version}\nRetro display mask - monochrome and colour CRT\n\nToggle: Ctrl+Alt+M\nEmergency disable: Ctrl+Alt+Shift+M",
            "About Chronos"));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitThread());

        tray = new NotifyIcon
        {
            Text = "Chronos - disabled",
            Icon = TrayIconFactory.Create(settings.Phosphor),
            ContextMenuStrip = menu,
            Visible = true
        };
        tray.DoubleClick += (_, _) => SetEnabled(!enabled);

        hotkeys = new HotkeyWindow(Toggle, EmergencyOff);
        if (!hotkeys.AllRegistered)
            tray.ShowBalloonTip(4000, "Chronos", "One or more Chronos hotkeys are already used by another application.", ToolTipIcon.Warning);

        _ = invoker.Handle;   // create the handle so BeginInvoke can marshal to the UI thread
        try
        {
            exitSignal = new EventWaitHandle(false, EventResetMode.AutoReset, Program.ExitSignalName);
            exitWait = ThreadPool.RegisterWaitForSingleObject(exitSignal, (_, _) =>
            {
                try { invoker.BeginInvoke(new Action(ExitThread)); } catch { }
            }, null, Timeout.Infinite, true);
        }
        catch { /* exit signal is a convenience only */ }

        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

        UpdatePhosphorChecks();
        if (settings.StartEnabled) SetEnabled(true);
    }

    private void AddModeItems(ToolStripMenuItem parent, IEnumerable<PhosphorProfile> profiles)
    {
        foreach (var profile in profiles)
        {
            var item = new ToolStripMenuItem(profile.DisplayName) { Tag = profile.Key };
            string key = profile.Key;
            item.Click += (_, _) => SelectPhosphor(key);
            phosphorItems.Add(item);
            parent.DropDownItems.Add(item);
        }
    }

    private void Toggle() => SetEnabled(!enabled);
    private void EmergencyOff() => SetEnabled(false);

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        if (enabled && !exiting) RebuildOverlays();
    }

    private void SelectPhosphor(string key)
    {
        settings.Phosphor = key;
        settings.Save();
        UpdatePhosphorChecks();
        UpdateTray();
        if (enabled)
        {
            Apply();
            RefreshOverlays();   // the colour phosphor mask only shows in colour modes
        }
    }

    private void UpdatePhosphorChecks()
    {
        foreach (var item in phosphorItems) item.Checked = (string?)item.Tag == settings.Phosphor;
        glowItem.Checked = settings.Glow;
    }

    private void SetEnabled(bool value)
    {
        enabled = value;
        enabledItem.Checked = value;
        try
        {
            if (enabled) { Apply(); RebuildOverlays(); }
            else { CloseOverlays(); MagnificationEffect.Reset(); }
        }
        catch (Exception ex)
        {
            enabled = false;
            enabledItem.Checked = false;
            CloseOverlays();
            try { MagnificationEffect.Reset(); } catch { }
            MessageBox.Show(ex.Message, "Chronos", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        UpdateTray();
    }

    private void UpdateTray()
    {
        if (tray is null) return;
        var profile = PhosphorProfiles.Get(settings.Phosphor);
        tray.Text = enabled ? $"Chronos - {profile.ShortName} enabled" : "Chronos - disabled";
        var old = tray.Icon;
        tray.Icon = TrayIconFactory.Create(settings.Phosphor, enabled);
        old?.Dispose();
    }

    private void Apply()
    {
        if (enabled) MagnificationEffect.Apply(settings);
    }

    private void ShowSettings()
    {
        using var form = new SettingsForm(settings, Apply, RefreshOverlays);
        form.ShowDialog();
        UpdatePhosphorChecks();
        UpdateTray();
    }

    private void RefreshOverlays()
    {
        if (!enabled) return;
        foreach (var overlay in overlays) overlay.Render();
    }

    private void RebuildOverlays()
    {
        CloseOverlays();
        foreach (var screen in Screen.AllScreens)
        {
            var overlay = new CrtOverlay(screen, settings);
            overlays.Add(overlay);
            overlay.Show();
        }
    }

    private void CloseOverlays()
    {
        foreach (var overlay in overlays) { overlay.Close(); overlay.Dispose(); }
        overlays.Clear();
    }

    protected override void ExitThreadCore()
    {
        if (!exiting)
        {
            exiting = true;
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            exitWait?.Unregister(null);
            exitSignal?.Dispose();
            if (tray is not null) SetEnabled(false);
            hotkeys?.Dispose();
            if (tray is not null) { tray.Visible = false; tray.Icon?.Dispose(); tray.Dispose(); }
            MagnificationEffect.Shutdown();
            invoker.Dispose();
        }
        base.ExitThreadCore();
    }
}

internal sealed class HotkeyWindow : NativeWindow, IDisposable
{
    private const int WM_HOTKEY = 0x0312;
    private const uint MOD_ALT = 0x0001, MOD_CONTROL = 0x0002, MOD_SHIFT = 0x0004, MOD_NOREPEAT = 0x4000;
    private readonly Action toggle, off;
    private bool disposed;

    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    public bool AllRegistered { get; }

    public HotkeyWindow(Action toggle, Action off)
    {
        this.toggle = toggle;
        this.off = off;
        CreateHandle(new CreateParams());
        bool a = RegisterHotKey(Handle, 1, MOD_ALT | MOD_CONTROL | MOD_NOREPEAT, (uint)Keys.M);
        bool b = RegisterHotKey(Handle, 2, MOD_ALT | MOD_CONTROL | MOD_SHIFT | MOD_NOREPEAT, (uint)Keys.M);
        AllRegistered = a && b;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HOTKEY)
        {
            int id = m.WParam.ToInt32();
            if (id == 1) toggle();
            else if (id == 2) off();
        }
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        UnregisterHotKey(Handle, 1);
        UnregisterHotKey(Handle, 2);
        DestroyHandle();
    }
}

