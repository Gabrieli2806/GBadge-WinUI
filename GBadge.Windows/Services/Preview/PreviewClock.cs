namespace GBadge.Windows.Services.Preview;

/// <summary>How far into its loop the preview is. <paramref name="nowMs"/> is a clock that never goes back.</summary>
public sealed class PreviewClock(Func<double> nowMs)
{
    private double _offsetMs;
    private double _startedAt;

    public bool IsRunning { get; private set; }

    public double ElapsedMs => _offsetMs + (IsRunning ? nowMs() - _startedAt : 0);

    /// <summary>Runs from the beginning, or from where it is.</summary>
    public void Start(bool restart)
    {
        _offsetMs = restart ? 0 : ElapsedMs;
        _startedAt = nowMs();
        IsRunning = true;
    }

    public void Pause()
    {
        _offsetMs = ElapsedMs;
        IsRunning = false;
    }
}
