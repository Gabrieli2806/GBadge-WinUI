namespace GBadge.Windows.Services.Badge;

public enum BadgeLink { Usb, Serial, Bluetooth }

/// <summary>Why a send did not reach the badge.</summary>
public enum BadgeError
{
    NoBadge,

    /// <summary>Another send is running.</summary>
    Busy,

    /// <summary>The badge's driver is being changed.</summary>
    SwitchingDriver,

    TooLarge,

    /// <summary>The driver Windows uses refuses the badge's chip.</summary>
    Driver,

    OpenFailed,

    /// <summary>A serial badge did not answer, so its protocol is not known.</summary>
    NoAnswer,

    /// <summary>The Bluetooth badge is not in range.</summary>
    NotFound,

    /// <summary>The Bluetooth device has no badge service.</summary>
    NotABadge,

    WriteFailed,

    Other,
}

/// <summary>A send that did not reach the badge, with a message meant for the user.</summary>
public sealed class BadgeException(BadgeError error, string message, Exception? inner = null) : Exception(message, inner)
{
    public BadgeError Error { get; } = error;

    /// <summary>The format that was too small, for <see cref="BadgeError.TooLarge"/>.</summary>
    public BadgeFormat? Format { get; init; }
}

/// <summary>
/// A serial badge was asked for its protocol and did not answer; nothing was sent. <see cref="BadgeSender"/>
/// turns it into the message for the user.
/// </summary>
public sealed class BadgeNoAnswerException() : Exception("The badge did not answer, so its protocol is not known. Choose it.");

/// <summary>A badge the app can write to.</summary>
public interface IBadgeTarget
{
    BadgeLink Link { get; }

    /// <summary>Stable across rescans, so the selection survives a refresh.</summary>
    string Id { get; }

    string Name { get; }

    string Detail { get; }

    /// <summary>
    /// Set when Windows sees the badge but cannot talk to it (a driver that
    /// refuses the chip); the text says what to do about it.
    /// </summary>
    string? Problem => null;

    /// <summary>False for a Bluetooth badge remembered from another run that has not been heard in this one.</summary>
    bool Seen => true;

    /// <summary>Which wire format the badge speaks; it decides capacity and the effects it has.</summary>
    BadgeFormat Format { get; }

    /// <summary>How long a send of these slots takes, or null where nothing fixes its pace.</summary>
    TimeSpan? Duration(IReadOnlyList<SlotPayload> slots) => null;

    /// <summary>
    /// Writes the slots. <paramref name="cancel"/> counts until the first packet: a send that has started runs
    /// to its end, because stopping in the middle leaves the badge half written.
    /// </summary>
    Task SendAsync(IReadOnlyList<SlotPayload> slots, int brightness, IProgress<double>? progress, CancellationToken cancel);
}
