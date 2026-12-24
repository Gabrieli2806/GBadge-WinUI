using GBadge.Windows.Services;

namespace GBadge.Tests;

public class DrawingHistoryTests
{
    [Fact]
    public void Showing_the_same_message_again_keeps_the_steps()
    {
        var message = new BadgeMessage { Kind = ContentKind.Drawing, Drawing = "by hand" };
        var history = new DrawingHistory();
        history.Show(message);

        // An import: one step, the new picture, and the message shown again.
        history.Push(message.Drawing);
        message.Drawing = "imported";
        history.Show(message);

        Assert.True(history.CanUndo);
        Assert.Equal("by hand", history.Undo("imported"));
        Assert.Equal("imported", history.Redo("by hand"));
    }

    [Fact]
    public void Another_message_starts_without_steps()
    {
        var history = new DrawingHistory();
        history.Show(new BadgeMessage());
        history.Push("a");
        history.Show(new BadgeMessage());
        Assert.False(history.CanUndo);
        Assert.False(history.CanRedo);
    }

    [Fact]
    public void The_oldest_steps_go_first()
    {
        var history = new DrawingHistory();
        for (int i = 0; i <= DrawingHistory.Limit; i++) history.Push(i.ToString());
        string? last = null;
        while (history.CanUndo) last = history.Undo(null);
        Assert.Equal("1", last);
    }
}
