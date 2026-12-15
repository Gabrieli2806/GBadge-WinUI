namespace GBadge.Tests;

/// <summary>
/// The .gbadge format and the autosave (current.gbadge) go through BadgeProject.ToJson/FromJson. Until 1.0.7
/// the autosave never loaded: ProjectService built its Instance before its own JSON options were set, so the
/// read ran without the enum converter and failed on "Kind": "Text".
/// </summary>
public class ProjectFileTests
{
    [Fact]
    public void A_project_with_a_text_and_a_drawing_message_round_trips()
    {
        var drawing = new BadgeBitmap(48);
        drawing[3, 2] = true;
        drawing[47, 10] = true;
        var project = new BadgeProject { Brightness = 75 };
        project.Messages.Add(new BadgeMessage { Text = "REVIEW TEST", Mode = BadgeMode.Laser, Speed = 3, Flash = true });
        project.Messages.Add(new BadgeMessage { Kind = ContentKind.Drawing, Drawing = drawing.ToBase64(), Mode = BadgeMode.Animation });
        project.Normalize();

        var json = project.ToJson();
        var read = BadgeProject.FromJson(json)!;

        Assert.Contains("\"Kind\": \"Drawing\"", json);
        Assert.Contains("\"Mode\": \"Laser\"", json);
        Assert.Equal(75, read.Brightness);
        Assert.Equal(BadgeProject.SlotCount, read.Messages.Count);
        Assert.Equal("REVIEW TEST", read.Messages[0].Text);
        Assert.Equal(BadgeMode.Laser, read.Messages[0].Mode);
        Assert.True(read.Messages[0].Flash);
        Assert.Equal(ContentKind.Drawing, read.Messages[1].Kind);
        Assert.Equal(drawing.ToBase64(), read.Messages[1].Drawing);
        Assert.Equal(json, read.ToJson());
    }

    [Fact]
    public void An_autosave_as_written_by_earlier_versions_loads()
    {
        // The shape of current.gbadge on the owner's PC: enums by name, fewer than eight slots.
        const string autosave = """
            {
              "Version": 1,
              "Brightness": 100,
              "Messages": [
                { "Kind": "Text", "Text": "Hello! :heart:", "Font": "builtin", "FontSize": 11, "Bold": false,
                  "VerticalOffset": 0, "LetterSpacing": 1, "Invert": false, "Drawing": null,
                  "Mode": "ScrollLeft", "Speed": 5, "Flash": false, "Border": false }
              ]
            }
            """;

        var read = BadgeProject.FromJson(autosave)!;

        Assert.Equal("Hello! :heart:", read.Messages[0].Text);
        Assert.Equal(ContentKind.Text, read.Messages[0].Kind);
        Assert.Equal(BadgeProject.SlotCount, read.Messages.Count);
    }
}
