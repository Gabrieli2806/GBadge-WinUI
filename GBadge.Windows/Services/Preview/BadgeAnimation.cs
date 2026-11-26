namespace GBadge.Windows.Services.Preview;

/// <summary>
/// Plays a message the way the badge firmware does, one 44-column frame at a
/// time. The timing and the drop-down, curtain and laser effects are close
/// approximations: the firmware is not documented, so they were matched by eye.
/// </summary>
public sealed class BadgeAnimation
{
    public const int ScreenWidth = 44;
    private const int Rows = BadgeBitmap.Rows;
    private const int FlashMs = 450;

    private readonly BadgeBitmap _content;
    private readonly BadgeMode _mode;
    private readonly bool _flash;
    private readonly bool _border;
    private readonly List<ushort[]> _pages = [];
    private readonly int _hold;

    public BadgeAnimation(BadgeBitmap content, BadgeMode mode, int speed, bool flash, bool border, int? stepMs = null)
    {
        _content = content;
        _mode = mode;
        _flash = flash;
        _border = border;
        speed = Math.Clamp(speed, BadgeMessage.MinSpeed, BadgeMessage.MaxSpeed);
        StepMs = stepMs ?? Badge.BadgeCapabilities.StepMs(Badge.BadgeFormat.Wang, speed);
        _hold = Math.Max(4, (2600 - speed * 220) / StepMs);
        BuildPages();
        CycleSteps = Math.Max(1, ComputeCycle());
    }

    public static BadgeAnimation For(BadgeMessage message) => For(message, Badge.BadgeFormat.Wang, 1);

    /// <summary>The message as a badge of <paramref name="format"/> will play it, at the user's synced speed.</summary>
    public static BadgeAnimation For(BadgeMessage message, Badge.BadgeFormat format, double speedFactor)
    {
        var slot = Badge.BadgeCapabilities.AsPlayed(Badge.BadgeComposer.ToSlot(message), format);
        return new BadgeAnimation(slot.Bitmap, slot.Mode, slot.Speed, slot.Flash, slot.Border,
            Badge.BadgeCapabilities.StepMs(format, slot.Speed, speedFactor));
    }

    public int StepMs { get; }

    /// <summary>Steps in one full play of the message.</summary>
    public int CycleSteps { get; }

    public double DurationMs => CycleSteps * (double)StepMs;

    /// <summary>The 44 columns shown <paramref name="elapsedMs"/> into a loop of this message.</summary>
    public void Frame(double elapsedMs, Span<ushort> screen)
    {
        int step = (int)(elapsedMs / StepMs) % CycleSteps;
        screen.Clear();
        Draw(step, screen);

        if (_flash && (int)(elapsedMs / FlashMs) % 2 == 1)
            screen.Clear();
        if (_border)
            DrawBorder(step, screen);
    }

    // ------------------------------------------------------------ layout

    private void BuildPages()
    {
        if (_mode == BadgeMode.Animation)
        {
            // Frames are 48 columns; the screen shows the middle 44 of each.
            int frames = Math.Max(1, (_content.Width + BadgeMessage.AnimationFrameWidth - 1) / BadgeMessage.AnimationFrameWidth);
            int inset = (BadgeMessage.AnimationFrameWidth - ScreenWidth) / 2;
            for (int f = 0; f < frames; f++)
            {
                var page = new ushort[ScreenWidth];
                for (int x = 0; x < ScreenWidth; x++)
                    page[x] = _content.Column(f * BadgeMessage.AnimationFrameWidth + inset + x);
                _pages.Add(page);
            }
            return;
        }

        if (_content.Width <= ScreenWidth)
        {
            var page = new ushort[ScreenWidth];
            int at = (ScreenWidth - _content.Width) / 2;
            for (int x = 0; x < _content.Width; x++) page[at + x] = _content.Column(x);
            _pages.Add(page);
            return;
        }

        for (int start = 0; start < _content.Width; start += ScreenWidth)
        {
            var page = new ushort[ScreenWidth];
            int width = Math.Min(ScreenWidth, _content.Width - start);
            int at = (ScreenWidth - width) / 2;
            for (int x = 0; x < width; x++) page[at + x] = _content.Column(start + x);
            _pages.Add(page);
        }
    }

    private int PageSteps => _mode switch
    {
        BadgeMode.ScrollUp or BadgeMode.ScrollDown => Rows + _hold,
        BadgeMode.DropDown => DropSteps + _hold,
        BadgeMode.Curtain => ScreenWidth / 2 * 2 + _hold,
        BadgeMode.Laser => ScreenWidth + _hold,
        _ => _hold,
    };

    private const int DropStagger = 2;
    private static int DropSteps => (Rows - 1) * DropStagger + Rows;

    private int ComputeCycle() => _mode switch
    {
        BadgeMode.ScrollLeft or BadgeMode.ScrollRight => _content.Width + ScreenWidth,
        BadgeMode.Animation => _pages.Count * 5,
        BadgeMode.ScrollUp or BadgeMode.ScrollDown => _pages.Count * PageSteps + Rows,
        _ => _pages.Count * PageSteps,
    };

    // ------------------------------------------------------------ effects

    private void Draw(int step, Span<ushort> screen)
    {
        switch (_mode)
        {
            case BadgeMode.ScrollLeft:
                for (int x = 0; x < ScreenWidth; x++) screen[x] = _content.Column(step + x - (ScreenWidth - 1));
                return;

            case BadgeMode.ScrollRight:
                for (int x = 0; x < ScreenWidth; x++) screen[x] = _content.Column(x + _content.Width - 1 - step);
                return;

            case BadgeMode.Animation:
                _pages[step / 5 % _pages.Count].CopyTo(screen);
                return;

            case BadgeMode.ScrollUp:
            case BadgeMode.ScrollDown:
                DrawVertical(step, screen, up: _mode == BadgeMode.ScrollUp);
                return;
        }

        int pageIndex = Math.Min(step / PageSteps, _pages.Count - 1);
        int local = step - pageIndex * PageSteps;
        var page = _pages[pageIndex];

        switch (_mode)
        {
            case BadgeMode.DropDown:
                DrawDrop(page, local, screen);
                break;
            case BadgeMode.Curtain:
                DrawCurtain(page, local, screen);
                break;
            case BadgeMode.Laser:
                DrawLaser(page, local, screen);
                break;
            default:
                page.CopyTo(screen);
                break;
        }
    }

    /// <summary>Each page slides in, pushing the previous one out; after the last, the screen empties.</summary>
    private void DrawVertical(int step, Span<ushort> screen, bool up)
    {
        int pageIndex = step / PageSteps;
        int local = step - pageIndex * PageSteps;
        ReadOnlySpan<ushort> previous = pageIndex > 0 ? _pages[Math.Min(pageIndex - 1, _pages.Count - 1)] : new ushort[ScreenWidth];
        ReadOnlySpan<ushort> current = pageIndex < _pages.Count ? _pages[pageIndex] : new ushort[ScreenWidth];

        if (local >= Rows)
        {
            current.CopyTo(screen);
            return;
        }

        int k = local + 1;
        for (int x = 0; x < ScreenWidth; x++)
        {
            int mixed = up
                ? (previous[x] >> k) | (current[x] << (Rows - k))
                : (previous[x] << k) | (current[x] >> (Rows - k));
            screen[x] = (ushort)(mixed & BadgeBitmap.ColumnMask);
        }
    }

    /// <summary>Rows fall from the top one after another, the bottom row first.</summary>
    private static void DrawDrop(ushort[] page, int local, Span<ushort> screen)
    {
        if (local >= DropSteps)
        {
            page.CopyTo(screen);
            return;
        }
        for (int r = Rows - 1; r >= 0; r--)
        {
            int start = (Rows - 1 - r) * DropStagger;
            if (local < start) break;
            int at = Math.Min(r, local - start);
            for (int x = 0; x < ScreenWidth; x++)
                if ((page[x] & (1 << r)) != 0) screen[x] |= (ushort)(1 << at);
        }
    }

    /// <summary>Opens from the middle outwards, holds, then closes again.</summary>
    private void DrawCurtain(ushort[] page, int local, Span<ushort> screen)
    {
        const int half = ScreenWidth / 2;
        int open = local < half ? local + 1
            : local < half + _hold ? half
            : Math.Max(0, half - (local - half - _hold) - 1);
        for (int x = half - open; x < half + open; x++) screen[x] = page[x];
    }

    /// <summary>Columns are fired in from the right, left to right, trailing a beam.</summary>
    private static void DrawLaser(ushort[] page, int local, Span<ushort> screen)
    {
        if (local >= ScreenWidth)
        {
            page.CopyTo(screen);
            return;
        }
        for (int x = 0; x < local; x++) screen[x] = page[x];
        ushort beam = page[local];
        for (int x = local; x < ScreenWidth; x++) screen[x] = beam;
    }

    /// <summary>The firmware's marching dotted frame around the edge.</summary>
    private static void DrawBorder(int step, Span<ushort> screen)
    {
        const ushort top = 1, bottom = 1 << (Rows - 1);
        for (int x = 0; x < ScreenWidth; x++)
            screen[x] &= unchecked((ushort)~(top | bottom));
        screen[0] = 0;
        screen[ScreenWidth - 1] = 0;

        // Walk the perimeter clockwise from the top-left corner.
        int perimeter = 2 * ScreenWidth + 2 * (Rows - 2);
        for (int i = 0; i < perimeter; i++)
        {
            if ((i + step) % 4 >= 2) continue;
            int x, y;
            if (i < ScreenWidth) { x = i; y = 0; }
            else if (i < ScreenWidth + Rows - 2) { x = ScreenWidth - 1; y = 1 + i - ScreenWidth; }
            else if (i < 2 * ScreenWidth + Rows - 2) { x = ScreenWidth - 1 - (i - ScreenWidth - (Rows - 2)); y = Rows - 1; }
            else { x = 0; y = Rows - 2 - (i - 2 * ScreenWidth - (Rows - 2)); }
            screen[x] |= (ushort)(1 << y);
        }
    }
}

/// <summary>Several messages played one after another, as the badge cycles through its slots.</summary>
public sealed class BadgePlaylist(IReadOnlyList<BadgeAnimation> items)
{
    public double DurationMs { get; } = Math.Max(1, items.Sum(i => i.DurationMs));

    public int Count => items.Count;

    /// <summary>Fills the screen and returns which message is playing.</summary>
    public int Frame(double elapsedMs, Span<ushort> screen)
    {
        if (items.Count == 0)
        {
            screen.Clear();
            return -1;
        }
        double t = elapsedMs % DurationMs;
        for (int i = 0; i < items.Count; i++)
        {
            if (t < items[i].DurationMs || i == items.Count - 1)
            {
                items[i].Frame(Math.Min(t, items[i].DurationMs - 1), screen);
                return i;
            }
            t -= items[i].DurationMs;
        }
        return -1;
    }
}
