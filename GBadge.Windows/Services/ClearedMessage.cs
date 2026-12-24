namespace GBadge.Windows.Services;

/// <summary>The last message the user cleared, so that it can be put back.</summary>
public sealed class ClearedMessage
{
    private BadgeMessage? _message;
    private BadgeMessage? _blank;

    /// <summary>Empties a slot and keeps what it held.</summary>
    public void Clear(BadgeProject project, int index)
    {
        _message = project.Messages[index];
        project.Messages[index] = _blank = new BadgeMessage();
    }

    /// <summary>False once its place is used again, or in another design.</summary>
    public bool CanUndo(BadgeProject project) => PlaceIn(project) >= 0;

    /// <summary>Puts the message back where its slot is now and returns that slot, or -1 when it no longer can.</summary>
    public int Undo(BadgeProject project)
    {
        int place = PlaceIn(project);
        if (place >= 0) project.Messages[place] = _message!;
        _message = _blank = null;
        return place;
    }

    // By the object, not by its number: the user may have moved the empty slot.
    private int PlaceIn(BadgeProject project) =>
        _blank is null || _blank.HasContent ? -1 : project.Messages.IndexOf(_blank);
}
