# Berik Duken Windows kassa: handoff (2026-12-09)

This folder is not a git repo. The installed build is `C:\BerikDuken` (0.5.0). Packages are in `installer\out\BerikDuken-<ver>.zip`. Data lives in `C:\ProgramData\BerikKassa` (kassa.db, error.log).

## Build and test
- Build with `C:\Program Files\dotnet\dotnet.exe build src\BerikKassa\BerikKassa.csproj -c Debug|Release -p:Version=x.y.z`. Kill BerikDuken.exe first, otherwise you get MSB3021.
- net48 traps:
  - no list patterns
  - `Path` is ambiguous between System.IO and System.Windows.Shapes; use an alias
  - a StaticResource `BasedOn` must be defined earlier in the file
- Test helpers are in the old session scratchpad, so recreate them if they are lost:
  - `ui.ps1`: UIAutomation `list`/`click`/`sel <AutomationId>`, plus a PrintWindow `shot`/`shotw`
  - `scan.ps1`: posts WM_CHAR, which simulates a scanner
- Never screen-capture the user's desktop or move their real mouse: they work on this PC at the same time.
- Debug environment variables:
  - `BERIK_SHOT`: windowed mode instead of fullscreen
  - `BERIK_PIN=1111`: auto-login
  - `BERIK_OPEN=debts|orders|shift|settings`: opens that dialog

## Done in this thread
- The UI matches the web kassa 1:1 (Theme.xaml). Covered: PIN staff picker with 4-digit auto-submit, payment drawer, debts from server `debts.php`, and order numbers from `push.php`.
- `Core/NumInput.cs`: digit-only fields. `Views/Numpad.cs`: touch numpad in every numeric dialog.
- Global barcode scanner (`MainWindow` PreviewTextInput buffer + Enter → `AddByCode`). A match adds the product to the cart; no match shows «Тауар табылмады».
- Rear LED customer display `Hw/LedDisplay.cs`:
  - protocol: ESC @, ESC s n, ESC Q A digits CR
  - settings: `led_port`, `led_baud`
  - Settings has «Портты табу» and «Таблоны тексеру»
  - **Not tested on real hardware.** This PC has no COM ports, and the user hasn't reported the port yet.
- Fullscreen setting `fullscreen` (default 1); the menu has «Бағдарламаны жабу». Touch panning on scrollers and larger Tool buttons. Checked at 1366×768.
- **Scale and font (built and tested in Debug, NOT yet in the Release/installed build):**
  - `Core/Look.cs` applies `ui_scale` (80–150%, LayoutTransform on each window's template root) and `ui_font` to all windows on Load and live.
  - Settings → «Экран өлшемі және шрифт» has presets and «Әдепкіге қайтару».
  - Verified at 125% + Tahoma. Test values were reset in kassa.db.

## Open
- Build Release with scale/font (0.6.0), repackage, and reinstall.
- LED display: confirm the port and protocol on the user's terminal (15.6" touch all-in-one, Win10, XPrinter).
- At 125%+ on 1366×768 the category row is cut off (it scrolls by touch). Consider wrapping it.
