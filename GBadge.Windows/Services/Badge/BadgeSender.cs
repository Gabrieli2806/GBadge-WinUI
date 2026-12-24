using System.Globalization;

namespace GBadge.Windows.Services.Badge;

/// <summary>What the badge is being used for. Only one thing at a time, for every page and agent.</summary>
public enum BadgeActivity { None, Sending, SwitchingDriver }

/// <summary>
/// Runs a send: refuses it when the badge is busy or the messages do not fit, logs why it failed, and turns every
/// failure into a <see cref="BadgeException"/>. Without UI or devices, so it is built into the tests.
/// </summary>
/// <param name="text">The user's text for a resource key.</param>
/// <param name="log">Where failures are written.</param>
public sealed class BadgeSender(Func<string, string> text, Action<string> log)
{
    private readonly Lock _gate = new();
    private BadgeActivity _activity;
    private TaskCompletionSource? _sent;
    private bool _closed;

    public event Action? ActivityChanged;

    public BadgeActivity Activity { get { lock (_gate) return _activity; } }

    /// <summary>What to tell the user while <see cref="Activity"/> is not None.</summary>
    public string BusyText => text(Activity == BadgeActivity.SwitchingDriver ? "ErrorDriverSwitching" : "ErrorBusy");

    /// <summary>Takes the badge until the result is disposed; null when it is taken.</summary>
    public IDisposable? TryBegin(BadgeActivity activity)
    {
        lock (_gate)
        {
            if (_closed || _activity != BadgeActivity.None) return null;
            _activity = activity;
            if (activity == BadgeActivity.Sending) _sent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        ActivityChanged?.Invoke();
        return new Turn(this);
    }

    /// <summary>
    /// The app is closing: nothing new starts from now on. Ends when the send that is running is over, well or
    /// badly; a driver change goes on without the app and is not waited for.
    /// </summary>
    public Task CloseAsync()
    {
        lock (_gate)
        {
            _closed = true;
            return _sent?.Task ?? Task.CompletedTask;
        }
    }

    public async Task SendAsync(IBadgeTarget? target, IReadOnlyList<SlotPayload> slots, int brightness,
        IProgress<double>? progress, CancellationToken cancel)
    {
        if (target is null) throw new BadgeException(BadgeError.NoBadge, text("ErrorNoBadge"));
        if (!BadgeComposer.Fits(slots, target.Format)) throw TooLarge(target.Format);

        using var turn = TryBegin(BadgeActivity.Sending) ?? throw new BadgeException(
            Activity == BadgeActivity.SwitchingDriver ? BadgeError.SwitchingDriver : BadgeError.Busy, BusyText);
        try
        {
            await target.SendAsync(slots, brightness, progress, cancel);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancel.IsCancellationRequested)
        {
            var failure = ex switch
            {
                BadgeException known => known,
                BadgeNoAnswerException => new BadgeException(BadgeError.NoAnswer, text("ErrorNoAnswer"), ex),
                _ => new BadgeException(BadgeError.Other,
                    string.Format(CultureInfo.CurrentCulture, text("ErrorGeneric"), ex.Message), ex),
            };
            // The user's text says what to do; the cause is only here.
            log($"Send failed ({target.Link}, {target.Format}, {failure.Error}): {failure.InnerException?.ToString() ?? failure.Message}");
            if (ReferenceEquals(failure, ex)) throw;
            throw failure;
        }
    }

    private BadgeException TooLarge(BadgeFormat format) =>
        new(BadgeError.TooLarge, text(BadgeComposer.TooLargeKey(format))) { Format = format };

    private sealed class Turn(BadgeSender owner) : IDisposable
    {
        private int _done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 1) return;
            TaskCompletionSource? sent;
            lock (owner._gate)
            {
                owner._activity = BadgeActivity.None;
                sent = owner._sent;
                owner._sent = null;
            }
            sent?.SetResult();
            owner.ActivityChanged?.Invoke();
        }
    }
}
