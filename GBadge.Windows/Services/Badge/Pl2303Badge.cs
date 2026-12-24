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
/// recognises it. A B1248 badge never answers, and neither does a badge that hears nothing, so without an echo
/// nothing is sent: the user says which one it is.
/// </summary>
public static class Pl2303Badge
{
    /// <summary>The format a send uses: the user's choice, else Mini LED, the only one that can be detected.</summary>
    public static BadgeFormat FormatFor(SerialProtocolChoice choice) =>
        choice == SerialProtocolChoice.B1248 ? BadgeFormat.B1248 : BadgeFormat.MiniLed;

    /// <summary>How long a send takes; null for B1248, whose pace nobody has measured.</summary>
    public static TimeSpan? Duration(SerialProtocolChoice choice, IReadOnlyList<SlotPayload> slots) =>
        FormatFor(choice) == BadgeFormat.MiniLed ? MiniLedProtocol.Duration(slots) : null;

    /// <exception cref="BadgeNoAnswerException">Automatic, and the badge did not answer; nothing was sent.</exception>
    public static BadgeFormat Send(ISerialLine line, SerialProtocolChoice choice,
        IReadOnlyList<SlotPayload> slots, IProgress<double>? progress, CancellationToken cancel)
    {
        if (choice == SerialProtocolChoice.Auto && !IsMiniLed(line)) throw new BadgeNoAnswerException();
        var format = FormatFor(choice);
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
    public static bool IsMiniLed(ISerialLine line)
    {
        line.SetBaudRate(MiniLedProtocol.BaudRate);
        line.Read(30);      // drop anything left over
        line.Write([0x00]);
        return line.Read(400).Contains((byte)0x00);
    }
}
