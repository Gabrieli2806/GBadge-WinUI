# GBadge (GBadge-WinUI)

Instructions for AI agents working in this repository. `README.md` is the
user-facing overview and documents the badge protocol. Shared design rules for
all of the owner's apps live in `../CLAUDE.md`.

## What it is

A WinUI 3 desktop app (`GBadge.Windows`, .NET 11, Windows App SDK 1.8, x64
only, packaged as MSIX) that designs messages for 11 × 44 LED name badges and
sends them over USB HID (VID 0416, PID 5020), Bluetooth LE (`LSLED`, service
FEE0, characteristic FEE1), or, for the older B1248W family, a Prolific PL2303
USB-serial port (VID 067B, PID 2303). The look copies Airloop (`../DysonControl-WinUI`)
and InputMapper (`../InputController-WinUI`): Mica, NavigationView, `TitleBar`,
8 px cards, page titles with an accent tile, caps section headers, the same
Settings/About layout.

Pages: **Messages** (preview, 8 slots, text or drawing editor, effect),
**Badge** (found badges, Bluetooth scan, brightness, slow transfer, test and
blank, help), **Settings** (theme, backdrop, preview LED colour, About).

## Status

- Builds clean (Debug and Release MSIX); 88 unit tests pass.
- **Tested on hardware (owner's badge):** a PL2303HXA badge (067B:2303,
  44 × 11, "Mini LED" protocol) on WinUSB. Confirmed by the owner: pixel-tile
  text with accents and icons, two messages, scroll and hold, automatic
  protocol detection. Found with `gbadge probe` (variant V5, 38400 baud; the
  badge echoes every byte at 38400 and nothing else).
- Prolific's 3.9.6.0 driver refuses that chip ("PHASED OUT SINCE 2012"); the
  owner's badge was switched to WinUSB with `GBadge.Windows/Tools/pl2303-driver.ps1`.
- Unverified on hardware: snow and flash on Mini LED, the 64-tile memory limit
  (from the vendor's "2 pictures of 12 × 384"), the B1248W protocol, the
  COM-port path (older Prolific driver), the HID and Bluetooth paths, and how
  closely the preview matches each firmware.
- Intended to be published as open source; `README.md` says which badge was
  tested and which paths are untested. Keep that table honest. No license file
  yet: the owner has not chosen one.
- MCP server (`Services/BadgeMcp.cs`, G2806.Common.Mcp): `gbadge` on
  `http://127.0.0.1:47881/mcp`, off until the user turns it on in Settings
  (`McpEnabled`). Tools: `get_badge` (read only), `show_text` (sends text without
  touching the user's design), `send_design`, `clear_badge`. `mcp-check.py gbadge`
  passes 55/55; a real send through MCP is untested (no badge was plugged in).
- Not done: Store submission script, a release build of the CLI.

## Rule: install after every change

```powershell
powershell -ExecutionPolicy Bypass -File install-dev.ps1
```

It is a five-line wrapper around the `Install-Dev.ps1` of the G2806.Common
package. It builds a signed Release MSIX with a local test certificate (one UAC
prompt the first time, to trust `CN=334A4A5F-C172-4419-93DE-B4E9376FFA14`),
closes the running app, installs and launches it. It edits no file: the version
is `<AppVersion>` in the csproj (three parts), and the installed one is
`x.y.z.N` (About shows `x.y.z (dev N)`); bump `<AppVersion>` with the package's
`Set-AppVersion.ps1` for a release. The manifest's `Identity/@Version` stays
`1.0.0.0`; the build stamps a copy. A change is not done until this succeeded;
report the installed version. Docs-only changes do not need it.

## Commands

| Task | Command |
| --- | --- |
| Build, install, launch | `powershell -ExecutionPolicy Bypass -File install-dev.ps1` |
| Fast compile check | `dotnet build GBadge.Windows/GBadge.Windows.csproj -c Debug -p:Platform=x64 -r win-x64 -p:GenerateAppxPackageOnBuild=false` |
| Unit tests | `dotnet test tests/GBadge.Tests` |
| Command-line sender | `dotnet build tools/GBadge.Cli`, then `tools/GBadge.Cli/bin/Debug/net11.0-windows/gbadge.exe send "text"` |
| Switch a PL2303 badge's driver | `GBadge.Windows/Tools/pl2303-driver.ps1 -Driver WinUsb` or `-Driver Prolific`, as administrator (the Badge page does this) |
| Regenerate icons | `npm install`, then `node generate_icons.js` (source: `Assets/gbadge.svg`) |

Always build the project, never a solution, and pass both `Platform` and the
runtime identifier.

## Layout

```
GBadge.Windows/
  Models/              BadgeBitmap (11-row picture, one ushort per column),
                       BadgeMessage + BadgeProject (the .gbadge file), AppSettings
  Services/Badge/      BadgeProtocol (HID/BLE "wang" payload), MiniLedProtocol (PL2303, tested),
                       SerialBadgeProtocol (PL2303 B1248W), Pl2303Badge (picks between the two),
                       BadgeComposer (project -> slots, capacity per format),
                       BadgeTargets (USB HID, BLE, COM-port and WinUSB writers),
                       Pl2303WinUsb (drives the PL2303 chip through WinUSB), BadgeConnectionService,
                       BadgeSender (one send at a time, log and errors), BadgeAgentErrors (MCP texts)
  Services/Rendering/  PixelFont, BadgeIcons, MessageRenderer (text -> pixels), ImageImporter
  Services/Preview/    BadgeAnimation, BadgePlaylist (what the badge shows at time t)
  Services/            ProjectService (the app's DesignDocument: current design, autosave, files), DrawingHistory (undo),
                       SettingsService (facade over the library's JsonSettingsStore), Examples
  Controls/            LedPainter (sprite-blitted LED dots), LedDisplay (animated preview),
                       PixelEditor (drawing surface)
  Views/               MainPage, MessagesPage, DevicePage, SettingsPage, SlotItem
  Strings/             en-us and es Resources.resw
  Tools/               pl2303-driver.ps1 (WinUSB <-> Prolific switch, shipped in the package)
tests/GBadge.Tests/    xUnit; links the pure-logic sources, not the app project
tools/GBadge.Cli/      gbadge.exe: command-line sender for PL2303 badges on WinUSB
```

Start reading at `Services/Badge/BadgeProtocol.cs` (the wire format),
`Services/Badge/BadgeComposer.cs` and `Views/MessagesPage.xaml.cs`.

## Conventions

- **The protocols are the contract.** `BadgeProtocol`, `MiniLedProtocol` and
  `SerialBadgeProtocol` follow the layouts in `README.md` byte for byte, and
  `ProtocolTests`, `MiniLedProtocolTests` and `SerialProtocolTests` pin them.
  `MiniLedProtocol` is the one confirmed on hardware: change it only with a
  test on a real badge.
- **The preview imitates the connected badge.** `BadgeCapabilities.AsPlayed`
  turns a slot into what that format really plays (fallback effects, no border,
  Mini LED flash = held and blinking) and `StepMs` gives the timing, scaled by
  the user's per-format sync factor (`AppSettings.PreviewSpeed`, Sync flyout on
  the Messages page). A finished send restarts the preview. The built-in step
  times are estimates; the sync factor is how users correct them.
- **PL2303 protocol choice** (`AppSettings.SerialProtocol`, Badge page): Auto
  sends the Mini LED wake byte at 38400 and treats an echo as Mini LED, else
  B1248W. The result is remembered per device (`Pl2303Badge.FormatFor`) for
  capacity checks and the editor's "this badge has no such effect" hint
  (`BadgeCapabilities`). Each target builds its own bytes from the
  same slots (`IBadgeTarget.SendAsync(slots, brightness, …)`); capacity is
  checked per `BadgeFormat`.
- **Serial badges are found by HidSharp** (`DeviceList.Local.GetSerialDevices()`
  with VID/PID 067B:2303), which also raises the change event on arrival. A port
  whose friendly name says "PHASED OUT" is shown with `Problem` set and the
  driver instructions. The supported way around that driver is WinUSB
  (`Pl2303WinUsb`, found by SetupAPI on GUID_DEVINTERFACE_USB_DEVICE with
  service `WinUSB`; arrivals come from a `DeviceWatcher`, since HidSharp does
  not report non-HID, non-serial devices). Never patch or ship Prolific drivers.
- **Driver switching** only ever touches VID 067B / PID 2303, runs elevated
  from the Badge page, and rolls back by removing the device and rescanning.
  Do not run it on the owner's machine without asking. Change it only with
  evidence from a real badge, and update the tests and README with it.
- **Empty slots are dropped before sending** and the rest move up: the firmware
  stops at the first message with no length.
- **Animation mode** works in 48-column frames; `BadgeComposer` pads the last one.
- **Strings.** Text the user reads goes through `Loc.Get` / `Loc.GetFormat` or a
  XAML `x:Uid`, with the key in both `Strings/en-us/Resources.resw` and
  `Strings/es/Resources.resw`. The two files keep identical key sets.
  Tooltips are set in code (`Tip(...)` in `MessagesPage`) so they can be localised.
- **XAML compiler.** A `ContextFlyout` with handlers inside a `DataTemplate`
  crashed the XAML compiler (WMC9999); the slot menu is a page resource that
  reads the row from `MenuFlyout.Target.DataContext` in `Opening`.
- **Load-time events.** Sliders, selectors and NumberBoxes raise change events
  while the XAML loads. Pages start with `_loading = true` and clear it at the
  end of the constructor; handlers return while it is set.
- **Static field order.** Static initialisers run in file order. `PixelFont`
  builds its table lazily because the glyph data is declared below it; a test
  caught the crash this caused.
- **Threads.** HID, Bluetooth and timer callbacks are off the UI thread;
  `BadgeConnectionService` raises its events through `UiThread.Post`. The design
  is only touched on the UI thread; autosave serialises there and writes the
  file on the thread pool.
- **Performance.** Editor follow-ups (thumbnails, capacity, preview) are
  coalesced on a 45 ms timer. The preview redraws only changed LEDs from
  pre-rendered sprites and uploads the bitmap only when a frame differs.
- **Pages.** `MessagesPage` is cached (`NavigationCacheMode.Required`); the
  others are recreated. All subscribe to singletons in `Loaded` and unsubscribe
  in `Unloaded`.
- **Settings** in `%LOCALAPPDATA%\GBadge\settings.json`, kept by G2806.Common's
  `JsonSettingsStore` (default options plus `WriteIndented`, PascalCase keys,
  written atomically; a file with bad content is moved to `.corrupt`, one that
  cannot be read is copied to `.unread` before the first save). The current design is
  `current.gbadge` next to it. Swallowed errors go to `app.log`.
- **Packages** are pinned and few: `G2806.Common` (from the local feed in
  `nuget.config`; it brings the Windows App SDK, the shared styles, logging,
  settings store, theme, About and strings), `HidSharp` (same version as
  InputMapper) and `System.Drawing.Common` (installed fonts and image import).
  The test project and the CLI link app sources and must not reference
  `G2806.Common`, so no linked file may name one of its types (`AppLog`, `Loc`,
  `UiThread`, `SettingsService`).
- Do not send to the owner's badge from an agent without asking: a send replaces
  what it shows.
- Comments explain why, in full sentences.

## Git

Commit only when asked. Commit messages follow the style `feat: ...`, `fix: ...`.
