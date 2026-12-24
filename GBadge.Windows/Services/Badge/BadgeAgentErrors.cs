namespace GBadge.Windows.Services.Badge;

/// <summary>
/// The failures of a send as an AI agent reads them: in English whatever the user's language, a keyword first,
/// then what to do next (docs\mcp-contrato.md).
/// </summary>
public static class BadgeAgentErrors
{
    public static string Text(BadgeError error, BadgeFormat? format = null) => error switch
    {
        BadgeError.NoBadge => "NO_BADGE: No badge is connected. Ask the user to plug one in, or to turn it on and scan for Bluetooth badges in GBadge.",
        BadgeError.Busy => "BUSY: Another send to the badge is running. Try again in a moment; get_badge says when it is over (sending: false).",
        BadgeError.SwitchingDriver => "BUSY: The badge's driver is being changed in GBadge. Try again in a moment.",
        BadgeError.TooLarge => "TOO_LARGE: The messages do not fit this badge" + format switch
        {
            BadgeFormat.MiniLed => $" ({MiniLedProtocol.MaxStoredTiles * MiniLedProtocol.TileSize} columns of different content in all; parts that repeat count once)",
            BadgeFormat.B1248 => $" ({SerialBadgeProtocol.MaxWidthBytes * 8} columns in all)",
            BadgeFormat.Wang => $" ({BadgeProtocol.MaxPayload} bytes in all)",
            _ => "",
        } + ". Send a shorter text; a letter takes about 6 columns.",
        BadgeError.Driver => "DRIVER: Windows uses a driver that refuses this badge's chip. Ask the user to switch it to WinUSB on the Badge page of GBadge.",
        BadgeError.NoAnswer => "NO_ANSWER: The badge did not answer, so nothing was sent. Ask the user to plug it in again or, if that does not help, to choose its protocol on the Badge page of GBadge.",
        BadgeError.OpenFailed => "OPEN_FAILED: Windows could not open the badge. Ask the user to unplug it, plug it back in and close other badge programs, then try again.",
        BadgeError.NotFound => "NOT_FOUND: The Bluetooth badge is not in range. Ask the user to press a button on it to wake it, then try again.",
        BadgeError.NotABadge => "NOT_A_BADGE: The Bluetooth device answered but has no badge service. Ask the user to pick another badge on the Badge page of GBadge.",
        BadgeError.WriteFailed => "WRITE_FAILED: The badge stopped taking data during the send and may be half written. Ask the user to check the cable or the distance, then send again.",
        _ => "SEND_FAILED: The send failed; the cause is in GBadge's log. Try again once, then tell the user.",
    };
}
