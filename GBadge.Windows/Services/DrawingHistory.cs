namespace GBadge.Windows.Services;

/// <summary>The undo and redo steps of the message being drawn. They last until another message is shown.</summary>
public sealed class DrawingHistory
{
    public const int Limit = 60;

    private readonly Stack<string?> _undo = new();
    private readonly Stack<string?> _redo = new();
    private BadgeMessage? _message;

    public bool CanUndo => _undo.Count > 0;

    public bool CanRedo => _redo.Count > 0;

    /// <summary>
    /// Call when a message is put in the editor. Showing the same one again (after an import, or on coming back
    /// to the page) keeps its steps.
    /// </summary>
    public void Show(BadgeMessage message)
    {
        if (ReferenceEquals(message, _message)) return;
        _message = message;
        _undo.Clear();
        _redo.Clear();
    }

    /// <summary>Keeps the drawing as it is before a change.</summary>
    public void Push(string? drawing)
    {
        _undo.Push(drawing);
        while (_undo.Count > Limit)
        {
            // Stack has no RemoveLast; trimming rebuilds it, which only happens at the limit.
            var keep = _undo.Take(Limit).Reverse().ToList();
            _undo.Clear();
            foreach (var k in keep) _undo.Push(k);
        }
        _redo.Clear();
    }

    /// <summary>The drawing one step back, given the current one. Only when <see cref="CanUndo"/>.</summary>
    public string? Undo(string? current)
    {
        _redo.Push(current);
        return _undo.Pop();
    }

    /// <summary>The drawing one step forward, given the current one. Only when <see cref="CanRedo"/>.</summary>
    public string? Redo(string? current)
    {
        _undo.Push(current);
        return _redo.Pop();
    }
}
