namespace GBadge.Tests;

public class PreviewClockTests
{
    [Fact]
    public void An_edit_does_not_send_the_preview_back_to_the_start()
    {
        double now = 100;
        var clock = new PreviewClock(() => now);
        clock.Start(restart: true);
        now += 500;

        clock.Start(restart: false);
        Assert.Equal(500, clock.ElapsedMs);
        now += 50;
        Assert.Equal(550, clock.ElapsedMs);

        clock.Pause();
        now += 1000;
        Assert.Equal(550, clock.ElapsedMs);
        clock.Start(restart: false);
        now += 10;
        Assert.Equal(560, clock.ElapsedMs);

        clock.Start(restart: true);
        Assert.Equal(0, clock.ElapsedMs);
    }
}
