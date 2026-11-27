# Chronos v0.3.3

Chronos is a lightweight Windows tray utility that makes the whole desktop look like a vintage monitor - a monochrome phosphor terminal or a CGA, EGA or VGA colour CRT - without a custom display driver.

## Display modes
**Monochrome**
- Green P1 - classic terminal
- Green P39 - yellow-green (Apple II)
- Amber P3 - IBM / Wyse terminal
- Deep amber - orange plasma
- White P4 - cool black & white
- Paper white - warm black & white

**Colour CRT**
- CGA - IBM 5153 (punchy, high contrast, cool white)
- EGA - IBM 5154 (bold, saturated)
- VGA - IBM 8513 (rich, softer colour, warm white)

## Features
- Brightness, contrast and black level for every mode
- Hot highlights (monochrome): brightest areas burn towards white
- Colour intensity (colour modes): more or less saturation than the mode's default
- Colour phosphor mask (colour modes): aperture grille (vertical RGB stripes) or shadow mask (RGB dot triads), with strength and size
- Optional CRT scanlines and darker corners (vignette)
- Optional soft phosphor glow
- Tray menu: enable/disable, display-mode picker (monochrome and colour groups), soft-glow toggle, settings
- Tray icon shows the current mode's colour and dims when disabled
- Global toggle: `Ctrl+Alt+M`
- Emergency disable: `Ctrl+Alt+Shift+M`
- Start with Windows and start-enabled options

## Requirements
- 64-bit Windows 10/11 (Windows 10 2004 or later recommended for the soft glow)
- **.NET 10 SDK** (only needed to run from source or build the EXE)

## Run from source
1. Double-click `Run_Chronos.bat`.
2. If Chronos is already running, the BAT closes it cleanly first (normal colours are restored).
3. The project builds, Chronos launches, and the console window closes.
4. Chronos appears in the notification area as a small monitor icon. Right-click it for controls.

## Build the EXE
1. Double-click `Build_EXE.bat` (a running Chronos is closed automatically).
2. The self-contained executable is created at `DIST\Chronos.exe`.
3. The EXE runs on another 64-bit Windows PC without installing .NET.

`Chronos.exe --exit` closes a running Chronos cleanly from a script or shortcut.

## Settings guide
| Setting | What it does | Applies to | Default |
|---|---|---|---|
| Brightness | Overall brightness | All modes | 100% |
| Contrast | Spread between dark and bright | All modes | 100% |
| Black level | Faint glow in black areas, like a tube that never goes fully black | All modes | 4 |
| Hot highlights | The brightest areas burn slightly towards white | Monochrome | 35% |
| Colour intensity | Scales the mode's built-in saturation | CGA / EGA / VGA | 100% |
| Phosphor mask | Off, aperture grille or shadow mask | CGA / EGA / VGA | Aperture grille |
| Mask strength | How visible the RGB mask is | CGA / EGA / VGA | 20 |
| Mask size | Pixels per mask stripe (use 2-3 on 4K screens) | CGA / EGA / VGA | 1 |
| Scanline strength | Darkness of the horizontal lines | All modes | 18 |
| Darker corners / Corner darkness | Darkening of the screen corners | All modes | On / 18 |
| Soft glow | Light bleeds around bright text and UI | All modes | Off |
| Glow strength / radius | How much and how far the light spreads | All modes | 40% / 8 |

**Defaults** in Settings resets all tuning values (display mode and startup options are kept). **Cancel**, **Esc** or closing the window undoes any live changes.

## About the colour modes
Chronos uses the Windows full-screen colour matrix, which can reshape colour (saturation, contrast, white point) but cannot reduce the screen to a fixed palette. CGA, EGA and VGA therefore recreate each standard's *character* - CGA's harsh, saturated look, EGA's bold colour and VGA's richer, softer picture - combined with a colour-CRT phosphor mask, scanlines and glow. They do not limit the screen to 4, 16 or 256 actual colours. True palette reduction and dithering would need the planned GPU renderer.

## How the soft glow works
About 15 times per second each overlay captures its monitor at half resolution, keeps only the bright pixels, collects them into a coarse grid (cell size = **Glow radius**), blurs the grid and draws it back as light spilling around bright text and UI. The Windows colour effect then tints that light to match the current mode. Large bright areas do not glow over themselves, so dark text inside them stays readable.

## Important notes
- Chronos uses the built-in Windows Magnification colour-effect API. It does not install or modify a graphics driver.
- The display mode applies to the whole Windows desktop (all monitors).
- Screenshots and screen sharing show the normal, full-colour desktop without the overlay.
- Exclusive full-screen games or protected video surfaces may bypass the overlay.
- If anything ever looks wrong, press `Ctrl+Alt+Shift+M` to restore the normal display instantly.
- If the process is forcibly terminated while the effect is active, relaunch Chronos and disable the mask, or sign out/restart Windows.
- Settings are stored in `%APPDATA%\Chronos\settings.json`. Settings from earlier versions are kept.

## Changelog
### v0.3.3
- **Fixed:** the built `Chronos.exe` had the generic Windows program icon. The project now includes `Chronos.ico` (green-phosphor monitor, 16-256 px) and embeds it in the EXE through `ApplicationIcon`.
- If Explorer still shows the old icon after rebuilding, Windows is showing a cached copy: rename or move the EXE, or restart Explorer.

### v0.3.2
- **Much smoother darker corners:** the fade now begins at the centre of the screen and spreads evenly all the way to the corners. The steepest change in darkness is about half of v0.3.1, so the gradient is roughly twice as smooth. Stronger triangular dithering hides the remaining shading steps, even in high-contrast modes such as CGA. Corner darkness at each slider position is unchanged.

### v0.3.1
- **Smoother darker corners:** the vignette showed visible oval rings (banding). It is now rendered per pixel with a smooth S-curve falloff and fine dithering, so the darkening fades in seamlessly. The Corner darkness setting and maximum darkness are unchanged.
- The vignette is cached and only rebuilt when the screen size or Corner darkness changes.

### v0.3.0
- **Colour CRT modes:** CGA (IBM 5153), EGA (IBM 5154) and VGA (IBM 8513), each with its own saturation, contrast and white point.
- **Colour phosphor mask:** aperture grille or shadow mask, with strength and size controls (colour modes only).
- New **Colour intensity** setting for colour modes. Hot highlights now applies to monochrome only.
- Tray menu renamed to **Display mode**, grouped into Monochrome and Colour CRT.
- Settings window: new **Colour CRT** section; controls that do not apply to the selected mode are greyed out.
- **Fixed:** `Run_Chronos.bat` failed with "file is locked by Chronos" when Chronos was running. Both BAT files now close a running Chronos cleanly before building.
- New `Chronos.exe --exit` command-line option.

### v0.2.1
- Fixed the Settings window not scrolling to the bottom, mouse-wheel changing sliders, and the soft glow being barely visible.
- Renamed the vignette option to **Darker corners (vignette)**.

### v0.2.0
- Phosphor tuning pass: six phosphors, Rec.709 luminance, black level, hot highlights.
- Optional soft phosphor glow.
- Settings window redesign; Cancel now restores previous settings.

### v0.1.2
- Fixed the opaque green overlay; true per-pixel-alpha click-through overlay.

### v0.1.1
- Retargeted to .NET 10, nullable fixes, tray icon, hotkey warning, improved BAT files.

### v0.1.0
- Initial release.
