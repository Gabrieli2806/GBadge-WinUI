// gbadge list
// gbadge send "Hello :heart:" ["second message" ...]
//             [--mode ScrollLeft|ScrollRight|ScrollUp|ScrollDown|Still|Animation|DropDown|Curtain|Laser]
//             [--speed 1-8] [--bold] [--flash] [--border] [--font "Arial" --size 11]
//             [--protocol auto|miniled|b1248]
// gbadge test        (every LED on)
// gbadge probe       (tries every known protocol; each writes its own number)
//
// Talks to PL2303 badges bound to WinUSB (switch the driver on GBadge's Badge
// page, or with GBadge.Windows/Tools/pl2303-driver.ps1 -Driver WinUsb). Each
// text argument becomes one message slot; the options apply to all of them.

if (args.Length == 0 || args[0] is "-h" or "--help")
{
    Console.WriteLine("""
        gbadge list
        gbadge send <text> [<text> ...] [--mode M] [--speed 1-8] [--bold] [--flash] [--border]
                    [--font F --size N] [--protocol auto|miniled|b1248]
        gbadge test [--protocol ...]
        gbadge probe
        """);
    return 0;
}

var devices = Pl2303WinUsb.FindDevices();
if (args[0] == "list")
{
    if (devices.Count == 0) Console.WriteLine("No PL2303 badge on WinUSB.");
    foreach (var d in devices) Console.WriteLine($"{d.InstanceId}  {d.DevicePath}");
    return 0;
}

if (devices.Count == 0)
{
    Console.Error.WriteLine("No PL2303 badge on WinUSB. Plug it in, and switch its driver on the Badge page of GBadge (or Tools/pl2303-driver.ps1 -Driver WinUsb).");
    return 3;
}

if (args[0] == "probe") return GBadge.Cli.Probe.Run(devices[0]);

var template = new BadgeMessage();
var texts = new List<string>();
var protocol = SerialProtocolChoice.Auto;
for (int i = 1; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--mode": template.Mode = Enum.Parse<BadgeMode>(args[++i], ignoreCase: true); break;
        case "--speed": template.Speed = int.Parse(args[++i]); break;
        case "--bold": template.Bold = true; break;
        case "--flash": template.Flash = true; break;
        case "--border": template.Border = true; break;
        case "--font": template.Font = args[++i]; break;
        case "--size": template.FontSize = int.Parse(args[++i]); break;
        case "--protocol": protocol = Enum.Parse<SerialProtocolChoice>(args[++i], ignoreCase: true); break;
        default:
            if (args[i].StartsWith("--", StringComparison.Ordinal))
            {
                Console.Error.WriteLine($"Unknown option {args[i]}");
                return 2;
            }
            texts.Add(args[i]);
            break;
    }
}

IReadOnlyList<SlotPayload> slots;
if (args[0] == "test")
{
    slots = BadgeComposer.TestPattern();
}
else if (args[0] == "send" && texts.Count is > 0 and <= BadgeProject.SlotCount)
{
    slots = texts.Select(t =>
    {
        var m = template.Clone();
        m.Text = t;
        return BadgeComposer.ToSlot(m);
    }).ToList();
}
else
{
    Console.Error.WriteLine("Unknown command, or not 1 to 8 messages. Try --help.");
    return 2;
}

try
{
    using var port = Pl2303WinUsb.Open(devices[0], MiniLedProtocol.BaudRate);
    var used = Pl2303Badge.Send(devices[0].DevicePath, port, protocol, slots,
        new Progress<double>(p => Console.Write($"\rSending {p:P0}  ")), CancellationToken.None);
    Console.WriteLine($"\rSent {slots.Count} message(s) using the {used} protocol.");
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"\nFailed: {ex.Message}");
    return 1;
}
