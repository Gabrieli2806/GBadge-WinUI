namespace GBadge.Windows.Models;

/// <summary>
/// A picture as tall as the badge (11 rows) and as wide as it needs to be.
/// Each column is one <see cref="ushort"/> whose bit <c>y</c> is row <c>y</c>
/// (row 0 at the top), which keeps scrolling, concatenation and the wire
/// encoding to plain array work.
/// </summary>
public sealed class BadgeBitmap
{
    public const int Rows = 11;
    public const ushort ColumnMask = (1 << Rows) - 1;

    public static readonly BadgeBitmap Empty = new(0);

    private ushort[] _columns;

    public BadgeBitmap(int width) => _columns = new ushort[Math.Max(0, width)];

    public BadgeBitmap(ushort[] columns) => _columns = columns;

    public int Width => _columns.Length;

    public ReadOnlySpan<ushort> Columns => _columns;

    public ushort Column(int x) => (uint)x < (uint)_columns.Length ? _columns[x] : (ushort)0;

    public bool this[int x, int y]
    {
        get => (uint)x < (uint)_columns.Length && (uint)y < Rows && (_columns[x] & (1 << y)) != 0;
        set
        {
            if ((uint)x >= (uint)_columns.Length || (uint)y >= Rows) return;
            if (value) _columns[x] |= (ushort)(1 << y);
            else _columns[x] &= (ushort)~(1 << y);
        }
    }

    public void SetColumn(int x, ushort bits)
    {
        if ((uint)x < (uint)_columns.Length) _columns[x] = (ushort)(bits & ColumnMask);
    }

    public bool IsBlank
    {
        get
        {
            foreach (var c in _columns)
                if (c != 0) return false;
            return true;
        }
    }

    public BadgeBitmap Clone() => new((ushort[])_columns.Clone());

    /// <summary>Grows or shrinks on the right; new columns are dark.</summary>
    public void Resize(int width)
    {
        width = Math.Max(0, width);
        if (width == _columns.Length) return;
        Array.Resize(ref _columns, width);
    }

    public void Clear() => Array.Clear(_columns);

    public void Invert()
    {
        for (int i = 0; i < _columns.Length; i++)
            _columns[i] = (ushort)(~_columns[i] & ColumnMask);
    }

    /// <summary>Moves the picture by whole pixels; what falls off is lost.</summary>
    public void Shift(int dx, int dy)
    {
        var moved = new ushort[_columns.Length];
        for (int x = 0; x < _columns.Length; x++)
        {
            int from = x - dx;
            if ((uint)from >= (uint)_columns.Length) continue;
            int c = _columns[from];
            c = dy >= 0 ? c << dy : c >> -dy;
            moved[x] = (ushort)(c & ColumnMask);
        }
        _columns = moved;
    }

    public void FlipHorizontal() => Array.Reverse(_columns);

    public static BadgeBitmap Concat(IReadOnlyList<BadgeBitmap> parts, int gap)
    {
        if (parts.Count == 0) return new BadgeBitmap(0);
        int width = 0;
        for (int i = 0; i < parts.Count; i++) width += parts[i].Width + (i > 0 ? gap : 0);
        var result = new ushort[width];
        int at = 0;
        for (int i = 0; i < parts.Count; i++)
        {
            if (i > 0) at += gap;
            parts[i].Columns.CopyTo(result.AsSpan(at));
            at += parts[i].Width;
        }
        return new BadgeBitmap(result);
    }

    /// <summary>Drops dark columns at both ends.</summary>
    public BadgeBitmap Trimmed()
    {
        int start = 0, end = _columns.Length;
        while (start < end && _columns[start] == 0) start++;
        while (end > start && _columns[end - 1] == 0) end--;
        return new BadgeBitmap(_columns[start..end]);
    }

    /// <summary>
    /// The badge's wire format: the width rounded up to whole bytes, and for
    /// each 8-column group its 11 rows top to bottom, leftmost column in the
    /// high bit.
    /// </summary>
    public byte[] ToBadgeBytes()
    {
        int groups = (Width + 7) / 8;
        var bytes = new byte[groups * Rows];
        for (int g = 0; g < groups; g++)
        {
            for (int y = 0; y < Rows; y++)
            {
                int b = 0;
                for (int bit = 0; bit < 8; bit++)
                {
                    if ((Column(g * 8 + bit) & (1 << y)) != 0)
                        b |= 0x80 >> bit;
                }
                bytes[g * Rows + y] = (byte)b;
            }
        }
        return bytes;
    }

    // ---------------------------------------------------------------- storage

    /// <summary>Compact text form for saved designs: base64 of the columns, little-endian.</summary>
    public string ToBase64()
    {
        var bytes = new byte[_columns.Length * 2];
        for (int i = 0; i < _columns.Length; i++)
        {
            bytes[i * 2] = (byte)_columns[i];
            bytes[i * 2 + 1] = (byte)(_columns[i] >> 8);
        }
        return Convert.ToBase64String(bytes);
    }

    public static BadgeBitmap FromBase64(string? text)
    {
        if (string.IsNullOrEmpty(text)) return new BadgeBitmap(0);
        try
        {
            var bytes = Convert.FromBase64String(text);
            var columns = new ushort[bytes.Length / 2];
            for (int i = 0; i < columns.Length; i++)
                columns[i] = (ushort)((bytes[i * 2] | (bytes[i * 2 + 1] << 8)) & ColumnMask);
            return new BadgeBitmap(columns);
        }
        catch (FormatException)
        {
            return new BadgeBitmap(0);
        }
    }

    /// <summary>Builds a bitmap from rows of '#' (on) and anything else (off); used by the font and icons.</summary>
    public static BadgeBitmap FromRows(IReadOnlyList<string> rows, int topRow = 0)
    {
        int width = 0;
        foreach (var r in rows) width = Math.Max(width, r.Length);
        var bitmap = new BadgeBitmap(width);
        for (int r = 0; r < rows.Count; r++)
        {
            int y = topRow + r;
            if ((uint)y >= Rows) continue;
            var row = rows[r];
            for (int x = 0; x < row.Length; x++)
                if (row[x] == '#') bitmap[x, y] = true;
        }
        return bitmap;
    }
}
