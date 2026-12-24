namespace GBadge.Tests;

/// <summary>Sends against a made-up badge and a made-up serial line: nothing here reaches a device.</summary>
public class BadgeSenderTests
{
    private static readonly IReadOnlyList<SlotPayload> Small = [Slot(new BadgeBitmap(12))];

    private readonly List<string> _log = [];
    private readonly BadgeSender _sender;

    public BadgeSenderTests() => _sender = new BadgeSender(key => key, _log.Add);

    private static SlotPayload Slot(BadgeBitmap b) => new(b, BadgeMode.Still, 5, false, false);

    private sealed class FakeTarget(BadgeFormat format, Func<IReadOnlyList<SlotPayload>, CancellationToken, Task> send) : IBadgeTarget
    {
        public BadgeLink Link => BadgeLink.Serial;
        public string Id => "fake";
        public string Name => "fake";
        public string Detail => "";
        public BadgeFormat Format => format;
        public Task SendAsync(IReadOnlyList<SlotPayload> slots, int brightness, IProgress<double>? progress, CancellationToken cancel) => send(slots, cancel);
    }

    private sealed class FakeLine(bool echo) : ISerialLine
    {
        public Action<int>? Written;
        public List<byte[]> Sent = [];
        private byte[] _pending = [];

        public void SetBaudRate(int baudRate) { }

        public void Write(byte[] data)
        {
            Sent.Add(data);
            _pending = echo ? data : [];
            Written?.Invoke(Sent.Count);
        }

        public byte[] Read(int timeoutMs)
        {
            var r = _pending;
            _pending = [];
            return r;
        }
    }

    private Task Send(IBadgeTarget? target, IReadOnlyList<SlotPayload>? slots = null) =>
        _sender.SendAsync(target, slots ?? Small, 100, null, CancellationToken.None);

    [Fact]
    public async Task A_failed_send_leaves_its_cause_in_the_log()
    {
        var target = new FakeTarget(BadgeFormat.MiniLed, (_, _) =>
            throw new BadgeException(BadgeError.WriteFailed, "for the user", new IOException("the pipe has ended")));

        var ex = await Assert.ThrowsAsync<BadgeException>(() => Send(target));

        Assert.Equal("for the user", ex.Message);
        var line = Assert.Single(_log);
        Assert.Contains("the pipe has ended", line);
        Assert.Contains("Serial, MiniLed, WriteFailed", line);
        Assert.Equal(BadgeActivity.None, _sender.Activity);
    }

    [Fact]
    public async Task The_badge_is_busy_for_everyone_while_a_send_runs()
    {
        var finish = new TaskCompletionSource();
        int changes = 0;
        _sender.ActivityChanged += () => changes++;
        var running = Send(new FakeTarget(BadgeFormat.Wang, (_, _) => finish.Task));

        Assert.Equal(BadgeActivity.Sending, _sender.Activity);
        Assert.Null(_sender.TryBegin(BadgeActivity.SwitchingDriver));
        var ex = await Assert.ThrowsAsync<BadgeException>(() => Send(new FakeTarget(BadgeFormat.Wang, (_, _) => Task.CompletedTask)));
        Assert.Equal(BadgeError.Busy, ex.Error);

        finish.SetResult();
        await running;
        Assert.Equal(BadgeActivity.None, _sender.Activity);
        Assert.Equal(2, changes);
    }

    [Fact]
    public async Task Nothing_is_sent_while_the_driver_changes()
    {
        using (_sender.TryBegin(BadgeActivity.SwitchingDriver))
        {
            bool reached = false;
            var target = new FakeTarget(BadgeFormat.Wang, (_, _) => { reached = true; return Task.CompletedTask; });
            var ex = await Assert.ThrowsAsync<BadgeException>(() => Send(target));
            Assert.Equal(BadgeError.SwitchingDriver, ex.Error);
            Assert.Equal("ErrorDriverSwitching", ex.Message);
            Assert.False(reached);
        }
        Assert.Equal(BadgeActivity.None, _sender.Activity);
    }

    [Fact]
    public async Task A_badge_that_does_not_answer_is_a_failed_send()
    {
        var target = new FakeTarget(BadgeFormat.MiniLed, (slots, cancel) => Task.Run(() =>
            Pl2303Badge.Send(new FakeLine(echo: false), SerialProtocolChoice.Auto, slots, null, cancel)));

        var ex = await Assert.ThrowsAsync<BadgeException>(() => Send(target));

        Assert.Equal(BadgeError.NoAnswer, ex.Error);
        Assert.Equal("ErrorNoAnswer", ex.Message);
    }

    [Fact]
    public async Task Closing_waits_for_the_send_and_lets_nothing_new_in()
    {
        var finish = new TaskCompletionSource();
        var running = Send(new FakeTarget(BadgeFormat.Wang, (_, _) => finish.Task));

        var closed = _sender.CloseAsync();
        Assert.False(closed.IsCompleted);

        finish.SetResult();
        await running;
        await closed.WaitAsync(TimeSpan.FromSeconds(5));

        bool reached = false;
        await Assert.ThrowsAsync<BadgeException>(() =>
            Send(new FakeTarget(BadgeFormat.Wang, (_, _) => { reached = true; return Task.CompletedTask; })));
        Assert.False(reached);
    }

    [Fact]
    public async Task Closing_goes_on_when_the_send_fails_and_when_there_is_none()
    {
        Assert.True(new BadgeSender(key => key, _ => { }).CloseAsync().IsCompleted);

        var finish = new TaskCompletionSource();
        var running = Send(new FakeTarget(BadgeFormat.Wang, (_, _) => finish.Task));
        var closed = _sender.CloseAsync();
        finish.SetException(new IOException("unplugged"));
        await Assert.ThrowsAsync<BadgeException>(() => running);
        await closed.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Only_the_user_cancels_a_send()
    {
        // A time-out inside Windows also comes as a cancelled task, and it is a failure to tell.
        var timedOut = new FakeTarget(BadgeFormat.Wang, (_, _) => throw new TaskCanceledException());
        Assert.Equal(BadgeError.Other, (await Assert.ThrowsAsync<BadgeException>(() => Send(timedOut))).Error);

        using var cancel = new CancellationTokenSource();
        var waiting = new FakeTarget(BadgeFormat.Wang, (_, stop) => Task.Delay(Timeout.Infinite, stop));
        var running = _sender.SendAsync(waiting, Small, 100, null, cancel.Token);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
        Assert.Equal(BadgeActivity.None, _sender.Activity);
    }

    [Fact]
    public void Each_format_has_its_own_too_large_message()
    {
        var keys = Enum.GetValues<BadgeFormat>().Select(BadgeComposer.TooLargeKey).ToList();
        Assert.Equal(keys.Count, keys.Distinct().Count());
    }

    [Theory]
    [InlineData(SerialProtocolChoice.MiniLed)]
    [InlineData(SerialProtocolChoice.B1248)]
    public void A_send_that_started_is_not_cancelled_halfway(SerialProtocolChoice protocol)
    {
        var whole = new FakeLine(echo: false);
        Pl2303Badge.Send(whole, protocol, Small, null, CancellationToken.None);

        using var cancel = new CancellationTokenSource();
        var line = new FakeLine(echo: false) { Written = count => { if (count == 2) cancel.Cancel(); } };
        Pl2303Badge.Send(line, protocol, Small, null, cancel.Token);

        Assert.True(cancel.IsCancellationRequested);
        Assert.Equal(whole.Sent.SelectMany(b => b), line.Sent.SelectMany(b => b));
    }

    [Theory]
    [InlineData(SerialProtocolChoice.MiniLed)]
    [InlineData(SerialProtocolChoice.B1248)]
    public void A_send_cancelled_before_it_starts_writes_nothing(SerialProtocolChoice protocol)
    {
        var line = new FakeLine(echo: false);
        Assert.Throws<OperationCanceledException>(() =>
            Pl2303Badge.Send(line, protocol, Small, null, new CancellationToken(canceled: true)));
        Assert.Empty(line.Sent);
    }

    [Fact]
    public void Agents_get_a_keyword_and_a_next_step_for_every_failure()
    {
        foreach (var error in Enum.GetValues<BadgeError>())
            Assert.Matches("^[A-Z_]+: .+\\. .+", BadgeAgentErrors.Text(error));

        Assert.StartsWith("BUSY: ", BadgeAgentErrors.Text(BadgeError.Busy));
        Assert.Contains("Try again in a moment", BadgeAgentErrors.Text(BadgeError.Busy));
        Assert.Contains("768 columns", BadgeAgentErrors.Text(BadgeError.TooLarge, BadgeFormat.MiniLed));
    }

    [Fact]
    public void A_remembered_bluetooth_badge_is_not_seen_until_it_is_heard()
    {
        var badges = new BluetoothBadgeList();
        badges.Remember(1, "LSLED");
        Assert.False(Assert.Single(badges.Items).Seen);

        Assert.True(badges.See(1, ""));      // heard, in an advertisement without a name
        Assert.Equal(new BluetoothBadge(1, "LSLED", Seen: true), Assert.Single(badges.Items));
        Assert.False(badges.See(1, "LSLED"));

        badges.Forget(1);
        Assert.Empty(badges.Items);
    }
}
