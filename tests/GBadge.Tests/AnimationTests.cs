namespace GBadge.Tests;

public class AnimationTests
{
    private static BadgeBitmap Solid(int width)
    {
        var b = new BadgeBitmap(width);
        b.Invert();
        return b;
    }

    [Theory]
    [MemberData(nameof(AllModes))]
    public void Every_mode_plays_any_width_without_failing(BadgeMode mode)
    {
        var screen = new ushort[BadgeAnimation.ScreenWidth];
        foreach (int width in new[] { 0, 1, 7, 44, 48, 45, 97, 300 })
        {
            foreach (bool flash in new[] { false, true })
            foreach (bool border in new[] { false, true })
            {
                var animation = new BadgeAnimation(Solid(width), mode, 5, flash, border);
                Assert.True(animation.CycleSteps > 0);
                for (int step = 0; step < animation.CycleSteps + 3; step++)
                {
                    animation.Frame(step * (double)animation.StepMs, screen);
                    foreach (var c in screen) Assert.Equal(0, c & ~BadgeBitmap.ColumnMask);
                }
            }
        }
    }

    public static TheoryData<BadgeMode> AllModes()
    {
        var data = new TheoryData<BadgeMode>();
        foreach (var m in Enum.GetValues<BadgeMode>()) data.Add(m);
        return data;
    }

    [Fact]
    public void Scroll_left_enters_from_the_right_and_leaves_blank()
    {
        var a = new BadgeAnimation(Solid(10), BadgeMode.ScrollLeft, 8, false, false);
        var screen = new ushort[BadgeAnimation.ScreenWidth];

        a.Frame(0, screen);
        Assert.Equal(BadgeBitmap.ColumnMask, screen[^1]);
        Assert.Equal(0, screen[^2]);

        a.Frame((a.CycleSteps - 1) * (double)a.StepMs, screen);
        Assert.All(screen, c => Assert.Equal(0, c));
    }

    [Fact]
    public void Still_centres_short_content()
    {
        var a = new BadgeAnimation(Solid(4), BadgeMode.Still, 5, false, false);
        var screen = new ushort[BadgeAnimation.ScreenWidth];
        a.Frame(0, screen);
        Assert.Equal(0, screen[19]);
        Assert.Equal(BadgeBitmap.ColumnMask, screen[20]);
        Assert.Equal(BadgeBitmap.ColumnMask, screen[23]);
        Assert.Equal(0, screen[24]);
    }

    [Fact]
    public void Faster_speeds_take_less_time()
    {
        var slow = new BadgeAnimation(Solid(20), BadgeMode.ScrollLeft, 1, false, false);
        var fast = new BadgeAnimation(Solid(20), BadgeMode.ScrollLeft, 8, false, false);
        Assert.True(fast.DurationMs < slow.DurationMs);
    }

    [Fact]
    public void Playlist_reports_which_message_plays()
    {
        var first = new BadgeAnimation(Solid(5), BadgeMode.Still, 5, false, false);
        var second = new BadgeAnimation(Solid(5), BadgeMode.Still, 5, false, false);
        var playlist = new BadgePlaylist([first, second]);
        var screen = new ushort[BadgeAnimation.ScreenWidth];
        Assert.Equal(0, playlist.Frame(0, screen));
        Assert.Equal(1, playlist.Frame(first.DurationMs + 1, screen));
        Assert.Equal(0, playlist.Frame(playlist.DurationMs + 1, screen));
    }
}

public class PreviewSyncTests
{
    private static SlotPayload Slot(BadgeMode mode, bool flash = false, bool border = false) =>
        new(new BadgeBitmap(20), mode, 5, flash, border);

    [Fact]
    public void Mini_led_preview_plays_only_what_the_badge_has()
    {
        Assert.Equal(BadgeMode.ScrollLeft, BadgeCapabilities.AsPlayed(Slot(BadgeMode.Curtain), BadgeFormat.MiniLed).Mode);
        Assert.Equal(BadgeMode.DropDown, BadgeCapabilities.AsPlayed(Slot(BadgeMode.DropDown), BadgeFormat.MiniLed).Mode);
        Assert.False(BadgeCapabilities.AsPlayed(Slot(BadgeMode.ScrollLeft, border: true), BadgeFormat.MiniLed).Border);

        // Flash is its own effect there: held and blinking, not scrolling.
        var flashing = BadgeCapabilities.AsPlayed(Slot(BadgeMode.ScrollLeft, flash: true), BadgeFormat.MiniLed);
        Assert.Equal(BadgeMode.Still, flashing.Mode);
        Assert.True(flashing.Flash);

        // Other badges keep everything.
        var wang = BadgeCapabilities.AsPlayed(Slot(BadgeMode.Curtain, border: true), BadgeFormat.Wang);
        Assert.Equal(BadgeMode.Curtain, wang.Mode);
        Assert.True(wang.Border);
        Assert.Equal(BadgeMode.Still, BadgeCapabilities.AsPlayed(Slot(BadgeMode.Laser), BadgeFormat.B1248).Mode);
    }

    [Fact]
    public void Speeds_follow_the_badge_and_the_sync_factor()
    {
        // Mini LED has five speeds, so neighbouring GBadge speeds can share one.
        Assert.Equal(BadgeCapabilities.StepMs(BadgeFormat.MiniLed, 4), BadgeCapabilities.StepMs(BadgeFormat.MiniLed, 5));
        Assert.True(BadgeCapabilities.StepMs(BadgeFormat.MiniLed, 8) < BadgeCapabilities.StepMs(BadgeFormat.MiniLed, 1));
        int normal = BadgeCapabilities.StepMs(BadgeFormat.MiniLed, 5);
        Assert.Equal((int)Math.Round(normal / 2.0), BadgeCapabilities.StepMs(BadgeFormat.MiniLed, 5, 2.0));

        var message = new BadgeMessage { Text = "HI", Speed = 5 };
        var fast = BadgeAnimation.For(message, BadgeFormat.MiniLed, 2.0);
        var slow = BadgeAnimation.For(message, BadgeFormat.MiniLed, 0.5);
        Assert.True(fast.DurationMs < slow.DurationMs);
    }
}
