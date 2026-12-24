namespace GBadge.Windows.Services.Badge;

/// <param name="Address">The Bluetooth address.</param>
/// <param name="Name">The advertised name; empty when it sent none.</param>
/// <param name="Seen">Heard in this run; false while it is only remembered from another one.</param>
public sealed record BluetoothBadge(ulong Address, string Name, bool Seen);

/// <summary>The Bluetooth badges the app knows: the remembered one and those that were heard. Not thread-safe.</summary>
public sealed class BluetoothBadgeList
{
    private readonly Dictionary<ulong, BluetoothBadge> _badges = [];

    public IReadOnlyCollection<BluetoothBadge> Items => _badges.Values;

    /// <summary>Adds the badge of an earlier run, so it can be sent to without a scan.</summary>
    public void Remember(ulong address, string name) => _badges[address] = new BluetoothBadge(address, name, Seen: false);

    /// <summary>The badge advertised itself or took a send. True when that changed what is known about it.</summary>
    public bool See(ulong address, string name)
    {
        var known = _badges.GetValueOrDefault(address);
        // Not every advertisement carries the name.
        var seen = new BluetoothBadge(address, name.Length > 0 ? name : known?.Name ?? "", Seen: true);
        if (seen == known) return false;
        _badges[address] = seen;
        return true;
    }

    public void Forget(ulong address) => _badges.Remove(address);
}
