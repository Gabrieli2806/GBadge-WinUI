namespace GBadge.Windows.Services.Badge;

/// <summary>A serial line to a PL2303 badge, over WinUSB or a COM port.</summary>
public interface ISerialLine
{
    void SetBaudRate(int baudRate);

    void Write(byte[] data);

    /// <summary>Whatever arrived within <paramref name="timeoutMs"/>; empty when nothing did.</summary>
    byte[] Read(int timeoutMs);
}

/// <summary>Which of the two PL2303 badge protocols to speak.</summary>
public enum SerialProtocolChoice
{
    /// <summary>Ask the badge: Mini LED badges echo every byte at 38400 baud.</summary>
    Auto,
    MiniLed,
    B1248,
}

/// <summary>
/// Sends to a PL2303 badge in whichever protocol it speaks. The two families
/// look identical from the outside; the Mini LED one answers the 0x00 wake-up
/// byte with an echo at 38400 baud, which is how <see cref="SerialProtocolChoice.Auto"/>
/// tells them apart. What was found is remembered per device for capacity checks.
/// </summary>
public static class Pl2303Badge
{
    private static readonly Dictionary<string, BadgeFormat> Detected = [];

    /// <summary>The format a device is expected to speak: the user's choice, else what was detected, else Mini LED (the tested one).</summary>
    public static BadgeFormat FormatFor(string deviceId, SerialProtocolChoice choice)
    {
        if (choice == SerialProtocolChoice.MiniLed) return BadgeFormat.MiniLed;
        if (choice == SerialProtocolChoice.B1248) return BadgeFormat.B1248;
        lock (Detected) return Detected.GetValueOrDefault(deviceId, BadgeFormat.MiniLed);
    }

    public static BadgeFormat Send(string deviceId, ISerialLine line, SerialProtocolChoice choice,
        IReadOnlyList<SlotPayload> slots, IProgress<double>? progress, CancellationToken cancel)
    {
        var format = choice switch
        {
            SerialProtocolChoice.MiniLed => BadgeFormat.MiniLed,
            SerialProtocolChoice.B1248 => BadgeFormat.B1248,
            _ => Detect(line),
        };
        lock (Detected) Detected[deviceId] = format;

        if (format == BadgeFormat.MiniLed)
        {
            line.SetBaudRate(MiniLedProtocol.BaudRate);
            MiniLedProtocol.Run(slots, line.Write, progress, cancel);
        }
        else
        {
            line.SetBaudRate(SerialBadgeProtocol.BaudRate);
            SerialBadgeProtocol.Run(slots, line.Write, progress, cancel);
        }
        return format;
    }

    /// <summary>
    /// Sends the Mini LED wake-up byte at 38400 and listens. It is harmless to
    /// a B1248 badge: a single zero at the wrong rate, before its "Hello".
    /// </summary>
    public static BadgeFormat Detect(ISerialLine line)
    {
        line.SetBaudRate(MiniLedProtocol.BaudRate);
        line.Read(30);      // drop anything left over
        line.Write([0x00]);
        var reply = line.Read(400);
        return reply.Contains((byte)0x00) ? BadgeFormat.MiniLed : BadgeFormat.B1248;
    }
}
