namespace GBadge.Windows.Services.Rendering;

/// <summary>
/// The built-in proportional pixel font, drawn for the badge's 11 rows:
/// capitals are 7 rows tall (rows 2 to 8, baseline on row 8), descenders use
/// rows 9 and 10, and accents sit in rows 0 and 1 over capitals and rows 2 and
/// 3 over lower case. Accented letters are composed from a base letter and a
/// mark, so Spanish, Portuguese, French and German text reads correctly.
/// </summary>
public static class PixelFont
{
    /// <summary>Row of the first glyph row; glyph rows below are listed from here.</summary>
    private const int GlyphTop = 2;

    // Built on first use: static fields initialise in file order, and the
    // glyph tables this reads are declared further down.
    private static Dictionary<int, BadgeBitmap>? _cache;
    private static Dictionary<int, BadgeBitmap> Cache => _cache ??= BuildAll();

    /// <summary>Box drawn for characters the font does not have.</summary>
    private static readonly BadgeBitmap Missing = BadgeBitmap.FromRows(
        ["#####", "#...#", "#...#", "#...#", "#...#", "#...#", "#####"], GlyphTop);

    public static BadgeBitmap Glyph(int codePoint) =>
        Cache.TryGetValue(codePoint, out var g) ? g : Missing;

    public static bool Has(int codePoint) => Cache.ContainsKey(codePoint);

    // ------------------------------------------------------------ glyph table

    private static Dictionary<int, BadgeBitmap> BuildAll()
    {
        var map = new Dictionary<int, BadgeBitmap>();
        foreach (var (ch, rows) in Glyphs)
            map[ch] = BadgeBitmap.FromRows(rows.Split(' '), GlyphTop);

        foreach (var (ch, baseChar, mark) in Composites)
        {
            if (map.TryGetValue(baseChar, out var b))
                map[ch] = Compose(b, mark, upper: char.IsUpper(ch));
        }
        return map;
    }

    private enum Mark { Acute, Grave, Circumflex, Diaeresis, Tilde, Cedilla, Ring }

    private static readonly Dictionary<Mark, string[]> MarkRows = new()
    {
        [Mark.Acute] = ["..#", ".#."],
        [Mark.Grave] = ["#..", ".#."],
        [Mark.Circumflex] = [".#.", "#.#"],
        [Mark.Diaeresis] = ["#.#", "..."],
        [Mark.Tilde] = [".#.#", "#.#."],
        [Mark.Ring] = [".#.", "#.#"],
    };

    private static BadgeBitmap Compose(BadgeBitmap baseGlyph, Mark mark, bool upper)
    {
        if (mark == Mark.Cedilla)
        {
            var c = baseGlyph.Clone();
            int mid = c.Width / 2;
            c[mid, 9] = true;
            c[mid - 1, 10] = true;
            c[mid, 10] = true;
            return c;
        }

        var rows = MarkRows[mark];
        int markWidth = rows[0].Length;
        int width = Math.Max(baseGlyph.Width, markWidth);
        var result = new BadgeBitmap(width);
        int baseAt = (width - baseGlyph.Width) / 2;
        for (int x = 0; x < baseGlyph.Width; x++) result.SetColumn(baseAt + x, baseGlyph.Column(x));

        // Upper case marks sit above the cap height; lower case ones in the ascender space.
        // A diaeresis over a capital uses only the top row, which keeps a gap above the letter.
        int top = upper ? 0 : 2;
        if (mark == Mark.Diaeresis && !upper) top = 3;
        int markAt = (width - markWidth) / 2;
        for (int r = 0; r < rows.Length; r++)
            for (int x = 0; x < markWidth; x++)
                if (rows[r][x] == '#') result[markAt + x, top + r] = true;
        return result;
    }

    private static readonly (char Char, char Base, Mark Mark)[] Composites =
    [
        ('á', 'a', Mark.Acute), ('é', 'e', Mark.Acute), ('í', 'ı', Mark.Acute), ('ó', 'o', Mark.Acute), ('ú', 'u', Mark.Acute), ('ý', 'v', Mark.Acute),
        ('à', 'a', Mark.Grave), ('è', 'e', Mark.Grave), ('ì', 'ı', Mark.Grave), ('ò', 'o', Mark.Grave), ('ù', 'u', Mark.Grave),
        ('â', 'a', Mark.Circumflex), ('ê', 'e', Mark.Circumflex), ('î', 'ı', Mark.Circumflex), ('ô', 'o', Mark.Circumflex), ('û', 'u', Mark.Circumflex),
        ('ä', 'a', Mark.Diaeresis), ('ë', 'e', Mark.Diaeresis), ('ï', 'ı', Mark.Diaeresis), ('ö', 'o', Mark.Diaeresis), ('ü', 'u', Mark.Diaeresis), ('ÿ', 'y', Mark.Diaeresis),
        ('ñ', 'n', Mark.Tilde), ('ã', 'a', Mark.Tilde), ('õ', 'o', Mark.Tilde),
        ('å', 'a', Mark.Ring), ('ç', 'c', Mark.Cedilla),
        ('Á', 'A', Mark.Acute), ('É', 'E', Mark.Acute), ('Í', 'I', Mark.Acute), ('Ó', 'O', Mark.Acute), ('Ú', 'U', Mark.Acute), ('Ý', 'Y', Mark.Acute),
        ('À', 'A', Mark.Grave), ('È', 'E', Mark.Grave), ('Ì', 'I', Mark.Grave), ('Ò', 'O', Mark.Grave), ('Ù', 'U', Mark.Grave),
        ('Â', 'A', Mark.Circumflex), ('Ê', 'E', Mark.Circumflex), ('Î', 'I', Mark.Circumflex), ('Ô', 'O', Mark.Circumflex), ('Û', 'U', Mark.Circumflex),
        ('Ä', 'A', Mark.Diaeresis), ('Ë', 'E', Mark.Diaeresis), ('Ï', 'I', Mark.Diaeresis), ('Ö', 'O', Mark.Diaeresis), ('Ü', 'U', Mark.Diaeresis),
        ('Ñ', 'N', Mark.Tilde), ('Ã', 'A', Mark.Tilde), ('Õ', 'O', Mark.Tilde),
        ('Å', 'A', Mark.Ring), ('Ç', 'C', Mark.Cedilla),
    ];

    /// <summary>
    /// Rows from <see cref="GlyphTop"/> down, separated by spaces: seven body
    /// rows, then descender rows when the letter has them. '#' is lit.
    /// </summary>
    private static readonly (char, string)[] Glyphs =
    [
        (' ', "... ... ... ... ... ... ..."),
        ('!', "# # # # # . #"),
        ('"', "#.# #.# ... ... ... ... ..."),
        ('#', ".#.#. .#.#. ##### .#.#. ##### .#.#. .#.#."),
        ('$', "..#.. .#### #.#.. .###. ..#.# ####. ..#.."),
        ('%', "##... ##..# ...#. ..#.. .#... #..## ...##"),
        ('&', ".##.. #..#. #.#.. .#... #.#.# #..#. .##.#"),
        ('\'', "# # . . . . ."),
        ('(', "..# .#. #.. #.. #.. .#. ..#"),
        (')', "#.. .#. ..# ..# ..# .#. #.."),
        ('*', "..... ..#.. #.#.# .###. #.#.# ..#.. ....."),
        ('+', "..... ..#.. ..#.. ##### ..#.. ..#.. ....."),
        (',', ".. .. .. .. .. .# .# #."),
        ('-', ".... .... .... #### .... .... ...."),
        ('.', ". . . . . . #"),
        ('/', "....# ....# ...#. ..#.. .#... #.... #...."),
        ('0', ".###. #...# #..## #.#.# ##..# #...# .###."),
        ('1', ".#. ##. .#. .#. .#. .#. ###"),
        ('2', ".###. #...# ....# ...#. ..#.. .#... #####"),
        ('3', "##### ...#. ..#.. ...#. ....# #...# .###."),
        ('4', "...#. ..##. .#.#. #..#. ##### ...#. ...#."),
        ('5', "##### #.... ####. ....# ....# #...# .###."),
        ('6', "..##. .#... #.... ####. #...# #...# .###."),
        ('7', "##### ....# ...#. ..#.. .#... .#... .#..."),
        ('8', ".###. #...# #...# .###. #...# #...# .###."),
        ('9', ".###. #...# #...# .#### ....# ...#. .##.."),
        (':', ". . # . . # ."),
        (';', ".. .. .# .. .. .# .# #."),
        ('<', "...# ..#. .#.. #... .#.. ..#. ...#"),
        ('=', "..... ..... ##### ..... ##### ..... ....."),
        ('>', "#... .#.. ..#. ...# ..#. .#.. #..."),
        ('?', ".###. #...# ....# ...#. ..#.. ..... ..#.."),
        ('@', ".###. #...# #.### #.#.# #.### #.... .####"),
        ('A', ".###. #...# #...# ##### #...# #...# #...#"),
        ('B', "####. #...# #...# ####. #...# #...# ####."),
        ('C', ".###. #...# #.... #.... #.... #...# .###."),
        ('D', "####. #...# #...# #...# #...# #...# ####."),
        ('E', "##### #.... #.... ####. #.... #.... #####"),
        ('F', "##### #.... #.... ####. #.... #.... #...."),
        ('G', ".###. #...# #.... #.### #...# #...# .####"),
        ('H', "#...# #...# #...# ##### #...# #...# #...#"),
        ('I', "### .#. .#. .#. .#. .#. ###"),
        ('J', "..### ...#. ...#. ...#. ...#. #..#. .##.."),
        ('K', "#...# #..#. #.#.. ##... #.#.. #..#. #...#"),
        ('L', "#.... #.... #.... #.... #.... #.... #####"),
        ('M', "#...# ##.## #.#.# #.#.# #...# #...# #...#"),
        ('N', "#...# #...# ##..# #.#.# #..## #...# #...#"),
        ('O', ".###. #...# #...# #...# #...# #...# .###."),
        ('P', "####. #...# #...# ####. #.... #.... #...."),
        ('Q', ".###. #...# #...# #...# #.#.# #..#. .##.#"),
        ('R', "####. #...# #...# ####. #.#.. #..#. #...#"),
        ('S', ".#### #.... #.... .###. ....# ....# ####."),
        ('T', "##### ..#.. ..#.. ..#.. ..#.. ..#.. ..#.."),
        ('U', "#...# #...# #...# #...# #...# #...# .###."),
        ('V', "#...# #...# #...# #...# #...# .#.#. ..#.."),
        ('W', "#...# #...# #...# #.#.# #.#.# #.#.# .#.#."),
        ('X', "#...# #...# .#.#. ..#.. .#.#. #...# #...#"),
        ('Y', "#...# #...# .#.#. ..#.. ..#.. ..#.. ..#.."),
        ('Z', "##### ....# ...#. ..#.. .#... #.... #####"),
        ('[', "### #.. #.. #.. #.. #.. ###"),
        ('\\', "#.... #.... .#... ..#.. ...#. ....# ....#"),
        (']', "### ..# ..# ..# ..# ..# ###"),
        ('^', "..#.. .#.#. #...# ..... ..... ..... ....."),
        ('_', "..... ..... ..... ..... ..... ..... ..... #####"),
        ('`', "#. .# .. .. .. .. .."),
        ('a', "..... ..... .###. ....# .#### #...# .####"),
        ('b', "#.... #.... #.##. ##..# #...# #...# ####."),
        ('c', "..... ..... .###. #.... #.... #...# .###."),
        ('d', "....# ....# .##.# #..## #...# #...# .####"),
        ('e', "..... ..... .###. #...# ##### #.... .###."),
        ('f', "..## .#.. .#.. #### .#.. .#.. .#.."),
        ('g', "..... ..... .#### #...# #...# .#### ....# #...# .###."),
        ('h', "#.... #.... #.##. ##..# #...# #...# #...#"),
        ('i', "# . # # # # #"),
        ('ı', ". . # # # # #"),
        ('j', "..# ... .## ..# ..# ..# ..# #.# .#."),
        ('k', "#... #... #..# #.#. ##.. #.#. #..#"),
        ('l', "#. #. #. #. #. #. .#"),
        ('m', "..... ..... ##.#. #.#.# #.#.# #.#.# #...#"),
        ('n', "..... ..... #.##. ##..# #...# #...# #...#"),
        ('o', "..... ..... .###. #...# #...# #...# .###."),
        ('p', "..... ..... ####. #...# #...# ####. #.... #.... #...."),
        ('q', "..... ..... .#### #...# #...# .#### ....# ....# ....#"),
        ('r', "..... ..... #.##. ##..# #.... #.... #...."),
        ('s', "..... ..... .#### #.... .###. ....# ####."),
        ('t', ".#.. .#.. #### .#.. .#.. .#.. ..##"),
        ('u', "..... ..... #...# #...# #...# #..## .##.#"),
        ('v', "..... ..... #...# #...# #...# .#.#. ..#.."),
        ('w', "..... ..... #...# #...# #.#.# #.#.# .#.#."),
        ('x', "..... ..... #...# .#.#. ..#.. .#.#. #...#"),
        ('y', "..... ..... #...# #...# #...# .#### ....# #...# .###."),
        ('z', "..... ..... ##### ...#. ..#.. .#... #####"),
        ('{', "..# .#. .#. #.. .#. .#. ..#"),
        ('|', "# # # # # # # # #"),
        ('}', "#.. .#. .#. ..# .#. .#. #.."),
        ('~', "..... ..... .#... #.#.# ...#. ..... ....."),
        ('¡', "# . # # # # #"),
        ('¿', "..#.. ..... ..#.. .#... #.... #...# .###."),
        ('º', ".#. #.# .#. ... ### ... ..."),
        ('ª', ".##. #.#. .##. .... #### .... ...."),
        ('°', ".#. #.# .#. ... ... ... ..."),
        ('€', "..### .#... ####. .#... ####. .#... ..###"),
        ('£', "..##. .#..# .#... ###.. .#... .#... #####"),
        ('·', ". . . # . . ."),
        ('•', "... ... .#. ### .#. ... ..."),
        ('×', "..... #...# .#.#. ..#.. .#.#. #...# ....."),
        ('÷', "..... ..#.. ..... ##### ..... ..#.. ....."),
        ('ß', ".##.. #..#. #..#. ###.. #..#. #..#. #.##."),
        ('«', "..... ..#.# .#.#. #.#.. .#.#. ..#.# ....."),
        ('»', "..... #.#.. .#.#. ..#.# .#.#. #.#.. ....."),
    ];
}
