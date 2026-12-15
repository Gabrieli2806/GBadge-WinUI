namespace GBadge.Windows.Services;

/// <summary>Ready-made designs from the Design → Examples menu.</summary>
public static class Examples
{
    public static BadgeProject? Create(string key)
    {
        var project = new BadgeProject();
        switch (key)
        {
            case "hello":
                project.Messages.Add(new BadgeMessage { Text = Loc.Get("ExampleHelloText"), Mode = BadgeMode.ScrollLeft, Speed = 5 });
                break;

            case "name":
                project.Messages.Add(new BadgeMessage { Text = Loc.Get("ExampleNameLine1"), Mode = BadgeMode.ScrollUp, Speed = 4 });
                project.Messages.Add(new BadgeMessage { Text = Loc.Get("ExampleNameLine2"), Bold = true, Mode = BadgeMode.ScrollLeft, Speed = 4, Border = true });
                break;

            case "heart":
                project.Messages.Add(new BadgeMessage
                {
                    Kind = ContentKind.Drawing,
                    Drawing = HeartFrames().ToBase64(),
                    Mode = BadgeMode.Animation,
                    Speed = 5,
                });
                project.Messages.Add(new BadgeMessage { Text = ":heart: :heart: :heart:", Mode = BadgeMode.Laser, Speed = 6 });
                break;

            case "party":
                project.Messages.Add(new BadgeMessage { Text = Loc.Get("ExamplePartyLine1"), Bold = true, Mode = BadgeMode.Curtain, Speed = 6, Flash = true });
                project.Messages.Add(new BadgeMessage { Text = Loc.Get("ExamplePartyLine2"), Mode = BadgeMode.ScrollLeft, Speed = 7, Border = true });
                project.Messages.Add(new BadgeMessage { Text = ":bolt::bolt::bolt:", Mode = BadgeMode.DropDown, Speed = 6 });
                break;

            default:
                return null;
        }
        project.Normalize();
        return project;
    }

    /// <summary>Two 48-column frames: a big heart, then a small one, so it beats.</summary>
    private static BadgeBitmap HeartFrames()
    {
        var big = BadgeIcons.Find("heart")!.Bitmap;
        var small = BadgeBitmap.FromRows(
        [
            ".##.##.",
            "#######",
            "#######",
            ".#####.",
            "..###..",
            "...#...",
        ], 2);

        var frames = new BadgeBitmap(BadgeMessage.AnimationFrameWidth * 2);
        Place(frames, big, 0);
        Place(frames, small, BadgeMessage.AnimationFrameWidth);
        return frames;

        static void Place(BadgeBitmap target, BadgeBitmap picture, int frameStart)
        {
            int at = frameStart + (BadgeMessage.AnimationFrameWidth - picture.Width) / 2;
            for (int x = 0; x < picture.Width; x++) target.SetColumn(at + x, picture.Column(x));
        }
    }
}
