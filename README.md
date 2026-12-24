# GBadge

Design what your LED name badge shows, from Windows. GBadge is a small native
WinUI 3 app for the common 11 × 44 programmable LED name badges: write text or
draw pixels, pick an effect, watch it play in a live preview, and send it to the
badge. No vendor tool needed, and for the older USB-serial badges no vendor
driver either.

> GBadge is an independent project, not affiliated with the makers of these
> badges. The badge protocols come from open-source reverse-engineering work;
> see [Credits](#credits).

## Which badges work

These badges are sold under many names and look alike, but inside there are
several different chips and protocols. GBadge supports four of them. **Only one
has been tested on a real badge so far**; the others are implemented from the
protocol documentation of the projects listed under [Credits](#credits) and should
work, but have not been confirmed. Reports are very welcome (see
[Help test your badge](#help-test-your-badge)).

| Badge | How Windows sees it | Protocol | Status |
| --- | --- | --- | --- |
| Older badges with a mini-USB port and two buttons on the back, sold with the "Mini LED" software | Prolific PL2303 USB-serial, VID `067B` PID `2303` | Mini LED, 38400 baud | **Tested**: a 44 × 11 badge with a PL2303HXA chip, on WinUSB. Text, accents, icons, 2 messages, scroll and hold |
| Older "B1248W" badges (same look, same chip) | Same | B1248W, 4800 baud | Should work, untested |
| Newer USB badges ("LS32 Custm HID") | HID device, VID `0416` PID `5020` | "wang" | Should work, untested |
| Bluetooth badges | Bluetooth LE device named `LSLED` | "wang" | Should work, untested |

The two PL2303 families look identical from the outside. GBadge
recognises a Mini LED badge by itself, because it echoes what it receives. A badge
that does not answer gets nothing until you choose its protocol on the **Badge**
page, which is what a B1248W badge needs. Either works with WinUSB (recommended, below) or with an older Prolific
driver as a COM port; the COM-port path is untested.

Not supported: other sizes and badges that need a different vendor app.

To find out which one you have, open Device Manager with the badge plugged in
(and switched on) and look for a new entry under **Ports (COM & LPT)** (PL2303),
**Human Interface Devices** (HID) or **Universal Serial Bus devices** (PL2303 on
WinUSB). GBadge's **Badge** page lists what it finds.

## Features

- **Eight messages**, as the badge has: each with its own content, effect,
  speed, flash and moving border. Empty slots are skipped; the badge plays the
  rest in order and its button steps through them.
- **Text** with the built-in pixel font (7-row capitals, descenders, and accents
  for Spanish, Portuguese, French and German: á é í ó ú ñ ü ç ¿ ¡ …), or with any
  font installed in Windows at any pixel size. Bold, inverted, letter spacing and
  vertical position are adjustable.
- **Icons inside text**: heart, smile, star, arrows, music note, check, cross,
  sun, moon, lightning and dot. Type `:heart:` or paste the emoji (♥ ❤️ 🙂 ★ …).
- **Drawing**: a pixel editor with pen and eraser (right button always erases),
  undo/redo, move, mirror, invert, any width, and 48-column animation frames.
- **Import pictures**: PNG, JPG, BMP or GIF, scaled to 11 rows with a threshold
  or dithering. An animated GIF becomes an animation.
- **Effects**: scroll left / right / up / down, still, animation, drop down,
  curtain and laser, previewed as the badge plays them (one message or all of
  them in sequence).
- **A preview that follows your badge**: it plays only what the connected badge
  can do (a Mini LED badge has no curtain, so the preview scrolls too), restarts
  the moment a send finishes so both run together, and **Sync** lets you match
  its speed to the real badge by eye; the setting is kept per kind of badge.
- **Designs as files**: save and open `.gbadge` files (double-click opens them).
  The current design is also kept automatically, so closing the app never loses
  work. A few examples are under **Design → Examples**.
- **Badge tools**: brightness, light every LED to check for dead pixels, blank
  the badge, a slow-transfer option, and the driver switch for PL2303 badges.
- English and Spanish, light and dark theme, Mica, Mica Alt or Acrylic.
- A command-line sender (`gbadge.exe`) for scripts and quick tests.

## Getting started

1. Plug the badge in with a **data** USB cable (many short cables only charge),
   or switch on a Bluetooth badge and press **Scan** on the **Badge** page.
2. If it is a PL2303 badge, the **Badge** page offers **Use the Windows driver
   (WinUSB)**. Press it once and accept the administrator prompt (details below).
3. On **Messages**, pick a slot, type a message or switch to **Drawing**, and
   choose how it plays.
4. Press **Send to badge** (Ctrl+Enter). Everything on the badge is replaced.

The **Badge** page has a checklist for badges that do not show up.

## PL2303 badges and drivers

Windows installs Prolific's current driver (3.9.x) for the PL2303 chip. That
driver deliberately refuses the old PL2303HXA chip (and clones) that most of
these badges use: Device Manager renames the port "PL2303HXA PHASED OUT SINCE
2012" and nothing can open it. GBadge detects this and says so.

There are two ways around it:

**WinUSB (recommended).** WinUSB is Microsoft's generic USB driver and ships
with Windows, so nothing is downloaded. With WinUSB bound to the chip, GBadge
configures the PL2303 itself (the same start-up sequence and line settings the
Linux `pl2303` driver uses) and the badge stops appearing as a COM port.

- In GBadge: **Badge** page › **Use the Windows driver (WinUSB)**. It runs
  [`Tools/pl2303-driver.ps1`](GBadge.Windows/Tools/pl2303-driver.ps1) as
  administrator, which only touches devices with VID `067B` and PID `2303` and
  rolls back a switch that fails halfway.
- By hand: Device Manager › the PL2303 port › Update driver › Browse my computer ›
  Let me pick › Show all devices › Universal Serial Bus devices › **WinUsb Device**.
- To undo: **Back to the Prolific driver** on the same page, or uninstall the
  device in Device Manager and plug it back in.

**An older Prolific driver (3.3.x).** The badge then stays a COM port and GBadge
uses it as one, with the same protocol detection. Some Windows 11 builds reject these old drivers, and Windows
Update may put the new one back; the open-source
[pl2303-legacy](https://github.com/johnstevenson/pl2303-legacy) project helps
with both. This path has not been tested with GBadge.

What the PL2303 badges can and cannot do:

- Brightness is set with the badge's own button; there is no command for it.
- Mini LED badges have scroll, hold, snow (GBadge's "drop down") and flash, five
  speeds (GBadge's eight are mapped onto them) and no moving border. Other effects
  play as scroll; the editor says so. Messages are sent as 12 × 12 picture tiles
  of the exact preview, so any font, accent, icon or drawing comes out as designed;
  up to 64 different tiles fit (identical ones, such as blank space, are stored
  once), about 1,500 columns per message.
- B1248W badges have every effect but laser (which plays as still).

## Command line

```powershell
gbadge list
gbadge send "Hello :heart:" "Second message" --mode ScrollLeft --speed 5
gbadge send "HOLA" --font "Arial" --size 11 --mode Still
gbadge test
```

Each text becomes one message slot. It talks to PL2303 badges on WinUSB and
recognises Mini LED ones (for a B1248W badge, use `--protocol b1248`); `gbadge probe` tries
every known protocol and line rate, each writing its own number, which is how
the tested badge's protocol was found. Build it with
`dotnet build tools/GBadge.Cli`; the exe is `tools/GBadge.Cli/bin/Debug/net11.0-windows/gbadge.exe`.

## Building

Requires Windows 10 2004 (build 19041) or later, the .NET 11 SDK and the Windows App SDK 1.8
build tools (restored from NuGet).

```powershell
# Build, sign with a local test certificate, install and launch
powershell -ExecutionPolicy Bypass -File install-dev.ps1

# Compile only
dotnet build GBadge.Windows/GBadge.Windows.csproj -c Debug -p:Platform=x64 -r win-x64 -p:GenerateAppxPackageOnBuild=false

# Unit tests (protocols, font, renderer, preview)
dotnet test tests/GBadge.Tests

# Command-line sender
dotnet build tools/GBadge.Cli

# Regenerate every icon from Assets/gbadge.svg
npm install
node generate_icons.js
```

The first `install-dev.ps1` run creates a self-signed certificate and asks once
(UAC) to trust it, since Windows only installs signed packages.

## How the protocols work

### USB HID and Bluetooth badges

One send writes a 64-byte header followed by every message's pixels, padded to
a multiple of 64 bytes (at most 8 KB):

| Bytes | Meaning |
| --- | --- |
| 0–4 | `wang` and a zero |
| 5 | brightness: `00` 100 %, `10` 75 %, `20` 50 %, `40` 25 % |
| 6 | flash, one bit per message |
| 7 | border, one bit per message |
| 8–15 | per message: `(speed − 1) << 4 \| mode` |
| 16–31 | per message: length in 8-column groups, big-endian |
| 38–43 | date and time: year % 100, month, day, hour, minute, second |

Pixels go in 8-column groups, 11 bytes each (one per row, top to bottom, the
leftmost column in the high bit). Over USB the payload is written as 64-byte
HID output reports (report ID 0); over Bluetooth, 16 bytes at a time to
characteristic `FEE1`. Code: `GBadge.Windows/Services/Badge/BadgeProtocol.cs`.

### PL2303 "Mini LED" badges

At 38400 baud, 8N1, 200 ms between packets: a `00` byte wakes the badge; data
packets are `02 31 AA BB` + 64 bytes + checksum (sum of every byte after `02`,
modulo 256); `02 33 MM` last shows the messages in bit mask `MM`. Message N
(1–8) is four packets at `06+(N−1) 00/40/80/C0`; the first starts with speed
(`'1'`–`'5'`), `'1'`, effect (`41` hold, `42` scroll, `43` snow, `44` flash,
`45` hold + flash) and length, then 252 bytes of text in all. The badge draws
ASCII with its own font; `80 nn` in the text instead points at a 12 × 12 tile
stored from `0E00` (24 bytes: 12 rows of 2 bytes, leftmost column in the high bit).
GBadge sends every message as tiles. The badge echoes every byte.
Code: `GBadge.Windows/Services/Badge/MiniLedProtocol.cs`, detection in `Pl2303Badge.cs`.

### PL2303 "B1248W" badges

At 4800 baud, 8N1: `Hello`, 50 ms; a 42-byte header, 500 ms; then 12 rows, each
the full width of all messages side by side (one byte per 8 columns, leftmost in
the high bit), 90 ms after each row and 500 ms at every 256 bytes. Header: byte 0
is zero; bytes 1–8 are `marquee 0x80 | speed << 4 | blink 0x08 | effect` per slot;
bytes 9–40 are `[previous width, 0x08, offset, 0x00]` per slot, in bytes; byte 41
is zero. Code: `GBadge.Windows/Services/Badge/SerialBadgeProtocol.cs`.

On WinUSB, `Pl2303WinUsb.cs` configures the chip (vendor start-up sequence,
line coding, flow control off, DTR and RTS on) and writes the bulk endpoint.

## Help test your badge

If you try GBadge with a badge that is not marked tested above, please open an
issue with:

- what the **Badge** page shows (name and the line under it),
- the VID and PID from Device Manager (Properties › Details › Hardware Ids),
- the badge size, and whether sending worked, and which effects looked right,
- a photo of the back of the badge if you can.

## Credits

GBadge reimplements protocols documented by these projects; no code was copied
from them.

- [led-name-badge-ls32](https://github.com/jnweiger/led-name-badge-ls32) and
  [Badge Magic](https://github.com/fossasia/badgemagic-android): the USB HID and
  Bluetooth protocol.
- [Device::MiniLED](https://metacpan.org/dist/Device-MiniLED) by Kerry Schwab: the
  PL2303 "Mini LED" protocol, including picture tiles.
- [LEDBadgeProgrammer](https://github.com/DirkReiners/LEDBadgeProgrammer) by Dirk
  Reiners: the PL2303 "B1248W" protocol. Also
  [ghewgill/ledbadge](https://github.com/ghewgill/ledbadge) and
  [Dave Akerman's write-up](http://www.daveakerman.com/?p=1440).
- The Linux kernel `pl2303` driver: the chip's start-up sequence.

Third-party libraries are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## Privacy

GBadge has no account, no telemetry and does not use the internet. Designs and
settings stay in `%LOCALAPPDATA%\GBadge` and in the files you save.
