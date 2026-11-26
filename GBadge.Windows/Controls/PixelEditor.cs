using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;

namespace GBadge.Windows.Controls;

public enum PixelTool { Pen, Eraser }

/// <summary>
/// Paints badge pixels with the mouse, pen or touch. Left button draws with
/// the current tool; the right button always erases. Starting a stroke on a
/// lit pixel with the pen erases instead, so one tool covers most edits.
/// Guides mark each 44-column screen (or 48-column animation frame).
/// </summary>
public sealed partial class PixelEditor : Grid
{
    public const double CellSize = 18;

    private readonly Image _image = new() { Stretch = Stretch.Fill, IsHitTestVisible = false };
    private readonly Canvas _guides = new() { IsHitTestVisible = false };
    private BadgeBitmap _bitmap = new(BadgeAnimation.ScreenWidth);
    private LedPainter? _painter;
    private WriteableBitmap? _surface;
    private Color _led = LedPainter.ParseColor(SettingsService.Instance.Settings.LedColor);
    private bool? _strokeValue;
    private int _guideEvery = BadgeAnimation.ScreenWidth;

    public PixelEditor()
    {
        Background = new SolidColorBrush(LedPainter.PanelColor);
        HorizontalAlignment = HorizontalAlignment.Left;
        Children.Add(_image);
        Children.Add(_guides);
        AutomationProperties.SetName(this, "Pixel editor");

        PointerPressed += OnPointerPressed;
        PointerMoved += OnPointerMoved;
        PointerReleased += OnPointerReleased;
        PointerCanceled += (_, _) => EndStroke();
        PointerCaptureLost += (_, _) => EndStroke();
        Loaded += (_, _) => Rebuild();      // the screen scale is only known once in the tree
        Rebuild();
    }

    public PixelTool Tool { get; set; } = PixelTool.Pen;

    /// <summary>Raised once per stroke, before the first pixel changes, so the page can keep an undo step.</summary>
    public event Action? StrokeStarted;

    /// <summary>Raised whenever pixels change.</summary>
    public event Action? PixelsChanged;

    public BadgeBitmap Bitmap
    {
        get => _bitmap;
        set
        {
            _bitmap = value.Width > 0 ? value : new BadgeBitmap(BadgeAnimation.ScreenWidth);
            Rebuild();
        }
    }

    public int GuideEvery
    {
        get => _guideEvery;
        set
        {
            _guideEvery = Math.Max(1, value);
            DrawGuides();
        }
    }

    public void SetColor(Color color)
    {
        _led = color;
        Rebuild();
    }

    /// <summary>Call after changing <see cref="Bitmap"/> in place (shift, invert, resize).</summary>
    public void Refresh() => Rebuild();

    private void Rebuild()
    {
        Width = _bitmap.Width * CellSize;
        Height = BadgeBitmap.Rows * CellSize;

        // Rendered at the screen's real resolution so the dots stay sharp at 150 % and up.
        double scale = XamlRoot?.RasterizationScale ?? 1.0;
        int cell = Math.Max(4, (int)Math.Round(CellSize * scale));
        _painter = new LedPainter(_bitmap.Width, cell, _led);
        _painter.Paint(_bitmap.Columns);
        _surface = _painter.CreateBitmap();
        _image.Source = _surface;
        DrawGuides();
    }

    private void Present()
    {
        if (_painter is null || _surface is null) return;
        if (_painter.Paint(_bitmap.Columns)) _painter.CopyTo(_surface);
    }

    private void DrawGuides()
    {
        _guides.Children.Clear();
        var brush = (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"];
        for (int x = _guideEvery; x < _bitmap.Width; x += _guideEvery)
        {
            var line = new Rectangle { Width = 2, Height = BadgeBitmap.Rows * CellSize, Fill = brush, Opacity = 0.8 };
            Canvas.SetLeft(line, x * CellSize - 1);
            _guides.Children.Add(line);
        }
    }

    // ------------------------------------------------------------ input

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(this);
        var (x, y) = Cell(point.Position);
        if (!InRange(x, y)) return;

        bool erase = point.Properties.IsRightButtonPressed || Tool == PixelTool.Eraser
            || (point.PointerDeviceType == PointerDeviceType.Pen && point.Properties.IsEraser);
        _strokeValue = !erase && !_bitmap[x, y];

        CapturePointer(e.Pointer);
        StrokeStarted?.Invoke();
        Apply(x, y);
        e.Handled = true;
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_strokeValue is null) return;
        foreach (var p in e.GetIntermediatePoints(this))
        {
            var (x, y) = Cell(p.Position);
            if (InRange(x, y)) Apply(x, y);
        }
        e.Handled = true;
    }

    private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        ReleasePointerCapture(e.Pointer);
        EndStroke();
    }

    private void EndStroke() => _strokeValue = null;

    private void Apply(int x, int y)
    {
        bool value = _strokeValue ?? true;
        if (_bitmap[x, y] == value) return;
        _bitmap[x, y] = value;
        Present();
        PixelsChanged?.Invoke();
    }

    private static (int X, int Y) Cell(global::Windows.Foundation.Point p) =>
        ((int)Math.Floor(p.X / CellSize), (int)Math.Floor(p.Y / CellSize));

    private bool InRange(int x, int y) => (uint)x < (uint)_bitmap.Width && (uint)y < BadgeBitmap.Rows;
}
