using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.UI;

namespace GBadge.Windows.Controls;

/// <summary>
/// The on-screen badge: 44 x 11 LEDs drawn into one bitmap, playing a
/// message or a playlist. The timer only runs while the control is in the
/// tree and something is playing, and the bitmap is only re-uploaded when a
/// frame actually differs from the last one.
/// </summary>
public sealed partial class LedDisplay : Grid
{
    private const int Cell = 20;

    private readonly Image _image = new() { Stretch = Stretch.Uniform };
    private readonly ushort[] _frame = new ushort[BadgeAnimation.ScreenWidth];
    private readonly Stopwatch _clock = new();
    private LedPainter _painter;
    private WriteableBitmap _bitmap;
    private DispatcherQueueTimer? _timer;
    private BadgeAnimation? _single;
    private BadgePlaylist? _playlist;
    private double _offsetMs;

    public LedDisplay()
    {
        _painter = new LedPainter(BadgeAnimation.ScreenWidth, Cell, LedPainter.ParseColor(SettingsService.Instance.Settings.LedColor));
        _bitmap = _painter.CreateBitmap();
        _image.Source = _bitmap;
        Children.Add(_image);
        AutomationProperties.SetName(this, Loc.Get("BadgePreviewName"));

        Loaded += (_, _) => { if (IsPlaying) EnsureTimer().Start(); };
        Unloaded += (_, _) => _timer?.Stop();
    }

    /// <summary>The message index the playlist is on, for highlighting it in the list.</summary>
    public event Action<int>? PlaylistPositionChanged;

    public bool IsPlaying { get; private set; }

    public void SetColor(Color color)
    {
        _painter = new LedPainter(BadgeAnimation.ScreenWidth, Cell, color);
        _painter.Paint(_frame);
        _bitmap = _painter.CreateBitmap();
        _image.Source = _bitmap;
    }

    public void Play(BadgeAnimation animation, bool restart = true)
    {
        _single = animation;
        _playlist = null;
        Start(restart);
    }

    public void Play(BadgePlaylist playlist, bool restart = true)
    {
        _playlist = playlist;
        _single = null;
        Start(restart);
    }

    public void Pause()
    {
        if (!IsPlaying) return;
        _offsetMs += _clock.Elapsed.TotalMilliseconds;
        _clock.Reset();
        IsPlaying = false;
        _timer?.Stop();
    }

    public void Resume()
    {
        if (IsPlaying || (_single is null && _playlist is null)) return;
        IsPlaying = true;
        _clock.Restart();
        EnsureTimer().Start();
    }

    /// <summary>Shows fixed columns, without animation.</summary>
    public void ShowStatic(ReadOnlySpan<ushort> columns)
    {
        Pause();
        _single = null;
        _playlist = null;
        _frame.AsSpan().Clear();
        columns[..Math.Min(columns.Length, _frame.Length)].CopyTo(_frame);
        Present();
    }

    private void Start(bool restart)
    {
        if (restart) _offsetMs = 0;
        IsPlaying = true;
        _clock.Restart();
        Tick();
        if (IsLoaded) EnsureTimer().Start();
    }

    private DispatcherQueueTimer EnsureTimer()
    {
        if (_timer is not null) return _timer;
        _timer = DispatcherQueue.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(15);
        _timer.Tick += (_, _) => Tick();
        return _timer;
    }

    private int _lastPosition = -2;

    private void Tick()
    {
        double t = _offsetMs + _clock.Elapsed.TotalMilliseconds;
        if (_single is not null)
        {
            _single.Frame(t, _frame);
        }
        else if (_playlist is not null)
        {
            int position = _playlist.Frame(t, _frame);
            if (position != _lastPosition)
            {
                _lastPosition = position;
                PlaylistPositionChanged?.Invoke(position);
            }
        }
        Present();
    }

    private void Present()
    {
        if (_painter.Paint(_frame)) _painter.CopyTo(_bitmap);
    }
}
