# Third-party notices

GBadge uses these libraries, restored from NuGet at build time and shipped
inside the app package:

| Library | License | Used for |
| --- | --- | --- |
| [Windows App SDK](https://github.com/microsoft/WindowsAppSDK) (`Microsoft.WindowsAppSDK`) | MIT | WinUI 3 user interface |
| `Microsoft.Windows.SDK.BuildTools` | Microsoft Software License | Build tools only |
| [HidSharp](https://www.zer7.com/software/hidsharp) 2.6.4 | Apache License 2.0 | USB HID badges and COM ports |
| [System.Drawing.Common](https://github.com/dotnet/runtime) | MIT | Rendering installed fonts, importing pictures |

The unit tests also use xUnit (Apache License 2.0) and Microsoft.NET.Test.Sdk (MIT).

## Protocol sources

No code from these projects is included. GBadge's implementations were written
from their published descriptions and source code:

| Project | License | What it documents |
| --- | --- | --- |
| [led-name-badge-ls32](https://github.com/jnweiger/led-name-badge-ls32) | GPL-2.0 | USB HID badge protocol |
| [Badge Magic](https://github.com/fossasia/badgemagic-android) | Apache-2.0 | Bluetooth badge protocol |
| [Device::MiniLED](https://metacpan.org/dist/Device-MiniLED) | Artistic-2.0 | PL2303 "Mini LED" badge protocol |
| [LEDBadgeProgrammer](https://github.com/DirkReiners/LEDBadgeProgrammer) | BSD | PL2303 "B1248W" badge protocol |
| Linux kernel `drivers/usb/serial/pl2303.c` | GPL-2.0 | PL2303 chip start-up and line settings |
