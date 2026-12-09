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

## 0.6.0 (git: kassa-win is its own local repo, commit in steps)
- Perf: sync runs off the UI thread (`SyncService.Now` = Task.Run), settings cached in `Db`, SQLite indexes, receipts print in background (`Receipt.Bg`), product tiles are a virtualized row list loaded async (`MainWindow.LoadTiles`), search debounced 180 ms, cart updates coalesced.
- Touch: `Core/Hover.cs` (`Hover.On` so hover never sticks after touch; `Dim` adorner shades the owner window), pressed state on every button, Stylus press-and-hold/flicks off, payment drawer is an opaque window with a 320 px numpad panel on the left.
- Look: `Core/Look.cs` applies `ui_scale` (80-150%) and `ui_fontsize` (85-145%) live. **Font family is fixed to Nunito: the user asked to remove the font choice (2026-12-09).**
- Wording «Смена» as on the web kassa; no F-key hints in tooltips. Categories wrap (max 2 rows, then scroll).
- Units: `product.unit_name` and `product.frac` come from `catalog.php`; fractional products ask for an amount (`Ask.Weight` with the unit), `sale_item.unit` is printed on the receipt. Test products are in bm1 «ТЕСТ».
- Debug env `BERIK_SIZE=1366x768` opens the window offscreen at that size.
- Package: `installer/out/BerikDuken-0.6.0.zip`. `C:\BerikDuken` still has 0.5.0 (not reinstalled).
- UI library decision: none added. WPF UI, MaterialDesignInXaml, HandyControl and ModernWpf (all MIT) bring Fluent/Material looks that fight the web-kassa 1:1 theme and add load time; Theme.xaml stays the single source.

## Open
- Reinstall 0.6.0 to `C:\BerikDuken` and on the real terminal (user's go).
- LED display: confirm the port and protocol on the user's terminal (15.6" touch all-in-one, Win10, XPrinter).
- «Әмбебап тауар» (free item: typed name + price, no stock, needs price-change permission or director PIN; button at the end of the category row and offered when a barcode is not found) exists on the web kassa, not here yet. Needs the push format from the main Duken thread.
- Web pay drawer has a «Жеңілдік» segment inside; here discount is a cart button.

## Price labels (2026-12-09, labels thread)
- Menu → «Жапсырма басу» (`Views/LabelWindow.cs`): pick products (search, scanner Enter, category chips), quantities, size 58x40 / 58x30 / 43x25 / 40x30 / 30x20, preview, print.
- `Hw/Label.cs` draws one label with GDI+ (1-bit look, Arial, EAN-13 or Code 128 at whole-dot module width) and prints it either through the Windows driver (`PrintDocument`, custom paper size) or as raw TSPL (`SIZE/GAP/CLS/BITMAP/PRINT`). `Hw/Barcode.cs` has the encoders.
- Settings section «Жапсырма принтері (этикетка)»: `label_printer`, `label_size`, `label_mode` (drv | tspl), `label_gap`, `label_dpi`, `label_shop`, `label_art`, `label_date`; «Тексеру жапсырмасы» prints a sample.
- Debug: `BERIK_OPEN=labels`. Test without a printer: `Label.ToFile` + "Microsoft Print to PDF"; `Label.Render(size, dpi, item)` returns the bitmap.
- **Not tested on a real label printer** (none on the dev PC). The kassa can't create barcodes (no push API); that is done in admin.
