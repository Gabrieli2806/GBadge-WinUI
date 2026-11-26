namespace GBadge.Windows.Services.Rendering;

/// <summary>A small picture that can sit inside text, written as <c>:name:</c> or as its emoji.</summary>
public sealed record BadgeIcon(string Name, string Glyph, BadgeBitmap Bitmap, string[] Aliases);

/// <summary>
/// Full-height (11-row) icons for text messages. Each one has a token
/// (<c>:heart:</c>) and the emoji or symbols that map to it, so pasting ♥ or
/// ❤️ into the text gives the same picture.
/// </summary>
public static class BadgeIcons
{
    public static IReadOnlyList<BadgeIcon> All { get; } = Build();

    private static readonly Dictionary<string, BadgeIcon> ByName =
        All.ToDictionary(i => i.Name, StringComparer.OrdinalIgnoreCase);

    private static readonly Dictionary<string, BadgeIcon> ByAlias = BuildAliases();

    public static BadgeIcon? Find(string name) => ByName.GetValueOrDefault(name);

    public static BadgeIcon? FindAlias(string text) => ByAlias.GetValueOrDefault(text);

    private static Dictionary<string, BadgeIcon> BuildAliases()
    {
        var map = new Dictionary<string, BadgeIcon>(StringComparer.Ordinal);
        foreach (var icon in All)
            foreach (var alias in icon.Aliases)
                map[alias] = icon;
        return map;
    }

    private static List<BadgeIcon> Build()
    {
        var right = Rows(
            "...........",
            "......#....",
            "......##...",
            "......###..",
            "##########.",
            "###########",
            "##########.",
            "......###..",
            "......##...",
            "......#....",
            "...........");
        var left = right.Clone();
        left.FlipHorizontal();

        return
        [
            new("heart", "♥", Rows(
                ".........",
                ".##...##.",
                "####.####",
                "#########",
                "#########",
                "#########",
                ".#######.",
                "..#####..",
                "...###...",
                "....#....",
                "........."), ["♥", "❤", "❤️", "♡", "💗", "💖", "💕"]),
            new("smile", "☺", Rows(
                "...#####...",
                "..#.....#..",
                ".#.......#.",
                "#..##.##..#",
                "#..##.##..#",
                "#.........#",
                "#.#.....#.#",
                "#..#...#..#",
                ".#..###..#.",
                "..#.....#..",
                "...#####..."), ["☺", "☻", "🙂", "😀", "😊", "😄", "😃"]),
            new("star", "★", Rows(
                ".....#.....",
                ".....#.....",
                "....###....",
                "###########",
                ".#########.",
                "..#######..",
                "...#####...",
                "..###.###..",
                "..##...##..",
                ".##.....##.",
                "#.........#"), ["★", "☆", "⭐", "🌟"]),
            new("right", "→", right, ["→", "➡", "➡️", "▶", "►"]),
            new("left", "←", left, ["←", "⬅", "⬅️", "◀", "◄"]),
            new("note", "♫", Rows(
                "....#######",
                "....#######",
                "....#.....#",
                "....#.....#",
                "....#.....#",
                "....#.....#",
                ".####..####",
                "#####.#####",
                ".###...###.",
                "...........",
                "..........."), ["♪", "♫", "♬", "🎵", "🎶"]),
            new("check", "✓", Rows(
                "...........",
                "..........#",
                ".........##",
                "........##.",
                ".......##..",
                "#.....##...",
                "##...##....",
                ".##.##.....",
                "..###......",
                "...#.......",
                "..........."), ["✓", "✔", "✔️", "✅"]),
            new("cross", "✗", Rows(
                ".........",
                "##.....##",
                "###...###",
                ".###.###.",
                "..#####..",
                "...###...",
                "..#####..",
                ".###.###.",
                "###...###",
                "##.....##",
                "........."), ["✗", "✘", "❌", "✖"]),
            new("sun", "☀", Rows(
                ".....#.....",
                ".#...#...#.",
                "..#.....#..",
                "....###....",
                "...#####...",
                "##.#####.##",
                "...#####...",
                "....###....",
                "..#.....#..",
                ".#...#...#.",
                ".....#....."), ["☀", "☀️", "🌞", "☼"]),
            new("moon", "☾", Rows(
                "..####.",
                ".###...",
                "###....",
                "###....",
                "##.....",
                "##.....",
                "##.....",
                "###....",
                "###....",
                ".###...",
                "..####."), ["☾", "☽", "🌙"]),
            new("bolt", "⚡", Rows(
                "....###",
                "...###.",
                "..###..",
                ".###...",
                "#######",
                "...###.",
                "..###..",
                ".###...",
                ".##....",
                "##.....",
                "#......"), ["⚡", "⚡️"]),
            new("dot", "●", Rows(
                ".....",
                ".....",
                ".....",
                ".###.",
                "#####",
                "#####",
                "#####",
                ".###.",
                ".....",
                ".....",
                "....."), ["●", "⬤"]),
        ];
    }

    private static BadgeBitmap Rows(params string[] rows) => BadgeBitmap.FromRows(rows);
}
