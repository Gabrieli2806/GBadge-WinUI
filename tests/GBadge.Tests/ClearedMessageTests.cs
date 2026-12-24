using GBadge.Windows.Services;

namespace GBadge.Tests;

public class ClearedMessageTests
{
    private readonly BadgeProject _project = BadgeProject.CreateDefault("hello");
    private readonly ClearedMessage _cleared = new();

    [Fact]
    public void A_cleared_message_comes_back_whole_where_its_slot_is_now()
    {
        var message = _project.Messages[0];
        _cleared.Clear(_project, 0);
        Assert.False(_project.Messages[0].HasContent);
        (_project.Messages[0], _project.Messages[1]) = (_project.Messages[1], _project.Messages[0]);

        Assert.Equal(1, _cleared.Undo(_project));
        Assert.Same(message, _project.Messages[1]);
        Assert.False(_cleared.CanUndo(_project));
        Assert.Equal(-1, _cleared.Undo(_project));
    }

    [Fact]
    public void It_never_replaces_something_new()
    {
        _cleared.Clear(_project, 0);
        _project.Messages[0].Text = "written after";
        Assert.False(_cleared.CanUndo(_project));
        Assert.Equal(-1, _cleared.Undo(_project));
        Assert.Equal("written after", _project.Messages[0].Text);
    }

    [Fact]
    public void Another_design_has_nothing_to_put_back()
    {
        _cleared.Clear(_project, 0);
        Assert.False(_cleared.CanUndo(BadgeProject.CreateDefault("other")));
    }
}
