namespace GBadge.Cli;

/// <summary>
/// Tries every known PL2303 badge protocol and line rate in turn. Each variant
/// writes its own number ("V1", "V2", …), so whatever the badge shows afterwards
/// says which one it understood. Anything the badge sends back is printed.
/// </summary>
public static class Probe
{
    public static int Run(Pl2303Device device)
    {
        var variants = new (string Label, int Baud, Action<Pl2303Port, string> Send)[]
        {
            ("Bitmap protocol (ledbadge.py) at 4800", 4800, Bitmap),
            ("Bitmap protocol at 9600", 9600, Bitmap),
            ("Bitmap protocol at 38400", 38400, Bitmap),
            ("Text protocol (stoggi) at 38400", 38400, TextStoggi),
            ("Text protocol (ghewgill) at 38400", 38400, TextGhewgill),
            ("Bitmap protocol at 2400", 2400, Bitmap),
            ("Bitmap protocol at 1200", 1200, Bitmap),
        };

        using var port = Pl2303WinUsb.Open(device, 4800);
        for (int i = 0; i < variants.Length; i++)
        {
            var (label, baud, send) = variants[i];
            var tag = $"V{i + 1}";
            Console.Write($"{tag}: {label} ... ");
            try
            {
                port.SetBaudRate(baud);
                port.Read(50);      // drop anything left over
                send(port, tag);
                var reply = port.Read(700);
                Console.WriteLine(reply.Length == 0 ? "sent, no reply" : $"sent, reply: {Convert.ToHexString(reply)}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"failed: {ex.Message}");
            }
            Thread.Sleep(2500);
        }
        return 0;
    }

    private static void Bitmap(Pl2303Port port, string tag)
    {
        var slot = BadgeComposer.ToSlot(new BadgeMessage { Text = tag, Bold = true, Mode = BadgeMode.Still });
        SerialBadgeProtocol.Run([slot], b => port.Write(b), null, CancellationToken.None);
    }

    /// <summary>stoggi/ledbadge: a 0x00, four 64-byte text packets at 0x0600.., then 02 33 01, 200 ms apart.</summary>
    private static void TextStoggi(Pl2303Port port, string tag)
    {
        var buffer = new byte[256];
        var payload = TextPayload(tag, speed: '5', action: 'A');
        payload.CopyTo(buffer, 0);

        Send(port, [0x00], 200);
        for (int pos = 0; pos < 256; pos += 64)
        {
            var packet = new List<byte> { 0x02, 0x31, 0x06, (byte)pos };
            packet.AddRange(buffer[pos..(pos + 64)]);
            packet.Add((byte)packet.Skip(1).Sum(b => b));
            Send(port, [.. packet], 200);
        }
        Send(port, [0x02, 0x33, 0x01], 200);
    }

    /// <summary>ghewgill/ledbadge: 64-byte chunks, command '1' then '2', address from 0x0600, then 02 33 01, no pauses.</summary>
    private static void TextGhewgill(Pl2303Port port, string tag)
    {
        var payload = TextPayload(tag, speed: '5', action: 'A');
        int address = 0x600;
        byte command = 0x31;
        for (int i = 0; i < payload.Length; i += 64)
        {
            var chunk = new byte[64];
            payload.AsSpan(i, Math.Min(64, payload.Length - i)).CopyTo(chunk);
            var packet = new List<byte> { 0x02, command, (byte)(address >> 8), (byte)address };
            packet.AddRange(chunk);
            packet.Add((byte)packet.Skip(1).Sum(b => b));
            Send(port, [.. packet], 0);
            command = 0x32;
            address += 0x40;
        }
        Send(port, [0x02, 0x33, 0x01], 0);
    }

    /// <summary>[speed digit]['1' = message 1][action letter][length][ASCII text]; the badge draws the text itself.</summary>
    private static byte[] TextPayload(string text, char speed, char action)
    {
        var ascii = System.Text.Encoding.ASCII.GetBytes(text);
        return [(byte)speed, (byte)'1', (byte)action, (byte)ascii.Length, .. ascii];
    }

    private static void Send(Pl2303Port port, byte[] bytes, int pauseMs)
    {
        port.Write(bytes);
        if (pauseMs > 0) Thread.Sleep(pauseMs);
    }
}
