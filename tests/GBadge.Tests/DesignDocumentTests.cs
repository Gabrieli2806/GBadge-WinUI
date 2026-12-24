using G2806.Common.Storage;
using GBadge.Windows.Services;

namespace GBadge.Tests;

/// <summary>What keeps a design from being lost. Everything runs in a temporary folder.</summary>
public sealed class DesignDocumentTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gbadge-tests-").FullName;
    private string? _remembered;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Autosave => Path.Combine(_folder, "current.gbadge");

    private static BadgeProject Design(string text) => BadgeProject.CreateDefault(text);

    private string FileWith(string name, string text)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, Design(text).ToJson());
        return path;
    }

    private DesignDocument Start() => new(new GuardedFile(Autosave, log: _ => { }), _remembered, () => Design("example"), _ => { }, path => _remembered = path);

    private static string TextOf(DesignDocument d) => d.Current.Messages[0].Text;

    private static string TextIn(string path) => BadgeProject.FromJson(File.ReadAllText(path))!.Messages[0].Text;

    private static void Edit(DesignDocument d, string text)
    {
        d.Current.Messages[0].Text = text;
        d.MarkChanged();
    }

    [Fact]
    public async Task Opening_a_file_asks_before_an_unsaved_design_is_replaced()
    {
        FileWith("current.gbadge", "my work");
        var other = FileWith("other.gbadge", "other");
        var doc = Start();

        int asked = 0;
        var answer = await doc.OpenAsync(other, () => { asked++; return Task.FromResult(false); });

        Assert.Equal(1, asked);
        Assert.Equal(OpenResult.Cancelled, answer);
        Assert.Equal("my work", TextOf(doc));
        Assert.Equal("my work", TextIn(Autosave));

        Assert.Equal(OpenResult.Opened, await doc.OpenAsync(other, () => Task.FromResult(true)));
        Assert.Equal("other", TextOf(doc));
        Assert.Equal(other, _remembered);
    }

    [Fact]
    public async Task Saving_from_the_question_is_not_undone_by_opening_the_same_file()
    {
        var file = FileWith("a.gbadge", "old");
        var doc = Start();
        Assert.Equal(OpenResult.Opened, doc.Open(file));
        Edit(doc, "new");

        await doc.OpenAsync(file, () => Task.FromResult(doc.SaveTo(file) == SaveResult.Saved));

        Assert.Equal("new", TextOf(doc));
        Assert.Equal("new", TextIn(file));
    }

    [Fact]
    public async Task A_damaged_file_is_reported_and_changes_nothing()
    {
        FileWith("current.gbadge", "my work");
        var bad = Path.Combine(_folder, "bad.gbadge");
        File.WriteAllText(bad, "{ not a design");
        var doc = Start();

        var answer = await doc.OpenAsync(bad, () => throw new InvalidOperationException("asked about a damaged file"));

        Assert.Equal(OpenResult.Unreadable, answer);
        Assert.Equal("my work", TextOf(doc));
    }

    [Fact]
    public void Edits_that_never_reached_the_file_are_unsaved_after_a_restart()
    {
        var file = FileWith("a.gbadge", "saved");
        var first = Start();
        first.Open(file);
        Edit(first, "edited");
        first.Flush();

        var second = Start();

        Assert.Equal("edited", TextOf(second));
        Assert.Equal(file, second.FilePath);
        Assert.True(second.IsDirty);
        Assert.True(second.NeedsConfirmation);
    }

    [Fact]
    public void A_saved_design_is_still_saved_after_a_restart()
    {
        var file = Path.Combine(_folder, "a.gbadge");
        var first = Start();
        Edit(first, "work");
        Assert.Equal(SaveResult.Saved, first.SaveTo(file));
        first.Flush();

        var second = Start();
        Assert.False(second.IsDirty);
        Assert.False(second.NeedsConfirmation);

        File.Delete(file);
        Assert.True(Start().IsDirty);
    }

    private string[] Kept() => Directory.GetFiles(_folder, "current.gbadge.*.corrupt");

    [Fact]
    public void A_damaged_autosave_is_kept_aside_before_anything_replaces_it()
    {
        const string content = "{ \"Messages\": [ { \"Kind\": \"Nonsense\" } ] }";
        File.WriteAllText(Autosave, content);

        var doc = Start();
        Assert.Equal("example", TextOf(doc));
        Edit(doc, "first edit");
        doc.Flush();

        Assert.Equal("first edit", TextIn(Autosave));
        Assert.Equal(content, File.ReadAllText(Assert.Single(Kept())));
    }

    [Fact]
    public void A_damaged_autosave_comes_back_from_its_copy_with_its_file()
    {
        var file = FileWith("a.gbadge", "saved");
        var first = Start();
        first.Open(file);
        Edit(first, "edited");
        first.Flush();
        File.WriteAllText(Autosave, "{ cut of");

        var second = Start();

        Assert.Equal("edited", TextOf(second));
        Assert.Equal(file, second.FilePath);
        Assert.True(second.IsDirty);
    }

    [Fact]
    public void A_locked_autosave_is_not_replaced()
    {
        FileWith("current.gbadge", "my work");
        var file = _remembered = FileWith("a.gbadge", "saved");

        DesignDocument doc;
        using (File.Open(Autosave, FileMode.Open, FileAccess.Read, FileShare.None)) doc = Start();
        Edit(doc, "example, edited");
        doc.Flush();
        doc.Replace(Design("other"), null);

        // The next start finds the design and the file it belongs to.
        Assert.Equal("my work", TextIn(Autosave));
        Assert.Equal(file, _remembered);
        // What was made meanwhile can still be saved to a file.
        Assert.Equal(SaveResult.Saved, doc.SaveTo(Path.Combine(_folder, "b.gbadge")));
        Assert.Equal(file, _remembered);
    }

    private const string FromTheFuture = "{ \"Version\": 2, \"Messages\": [ { \"Kind\": \"Video\" } ] }";

    [Fact]
    public void The_autosave_of_a_newer_version_is_left_for_it()
    {
        File.WriteAllText(Autosave, FromTheFuture);
        _remembered = Path.Combine(_folder, "a.gbadge");

        var doc = Start();
        Assert.True(doc.AutosaveIsNewer);
        Assert.Equal("example", TextOf(doc));
        Edit(doc, "first edit");
        doc.Flush();

        Assert.Equal(FromTheFuture, File.ReadAllText(Autosave));
        Assert.Empty(Kept());
        Assert.NotNull(_remembered);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Work_that_cannot_be_autosaved_asks_at_the_close_and_waits_for_the_next_start(bool newer)
    {
        FileWith("current.gbadge", "my work");
        if (newer) File.WriteAllText(Autosave, FromTheFuture);
        DesignDocument Blocked()
        {
            using var held = newer ? null : File.Open(Autosave, FileMode.Open, FileAccess.Read, FileShare.None);
            return Start();
        }

        var untouched = Blocked();
        untouched.Flush();
        Assert.False(untouched.AskBeforeClosing);

        var doc = Blocked();
        Edit(doc, "made meanwhile");
        doc.Flush();
        Assert.True(doc.AskBeforeClosing);

        // The session ended without an answer. The next start is blocked too, and its edits are other work.
        var second = Blocked();
        var waiting = Assert.Single(second.Rescued);
        Edit(second, "made later");
        second.Flush();
        Assert.Equal("made meanwhile", TextIn(waiting));

        Assert.Equal(OpenResult.Opened, second.OpenRescued(waiting));
        Assert.Equal("made meanwhile", TextOf(second));
        Assert.Null(second.FilePath);
        Assert.False(File.Exists(waiting));
        Assert.Equal("made meanwhile", TextIn(Assert.Single(Start().Rescued)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Nothing_is_offered_after_the_user_saved_or_discarded(bool save)
    {
        File.WriteAllText(Autosave, FromTheFuture);
        var doc = Start();
        Edit(doc, "made meanwhile");
        var late = doc.PrepareAutosave();
        doc.Flush();
        Assert.Single(Start().Rescued);

        if (save) doc.SaveTo(Path.Combine(_folder, "b.gbadge"));
        else doc.Discard();
        late();
        doc.Flush();

        Assert.False(doc.AskBeforeClosing);
        Assert.Empty(Start().Rescued);
    }

    [Fact]
    public void An_autosaved_design_closes_without_a_question()
    {
        var doc = Start();
        Edit(doc, "work");
        doc.Flush();
        Assert.False(doc.AskBeforeClosing);
        Assert.Empty(Start().Rescued);
    }

    [Fact]
    public void A_file_of_a_newer_version_is_neither_opened_nor_replaced()
    {
        var file = Path.Combine(_folder, "a.gbadge");
        var doc = Start();
        doc.SaveTo(file);
        File.WriteAllText(file, FromTheFuture);      // a newer GBadge on another PC, through a synced folder

        Assert.Equal(OpenResult.Newer, doc.Open(file));
        Assert.Equal("example", TextOf(doc));
        Assert.Equal(SaveResult.Newer, doc.SaveTo(file));
        Assert.Equal(FromTheFuture, File.ReadAllText(file));
    }

    [Fact]
    public void Saving_leaves_only_the_users_file()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_folder, "mine")).FullName;
        var file = Path.Combine(folder, "a.gbadge");
        var doc = Start();
        doc.SaveTo(file);
        doc.SaveTo(file);
        Assert.Equal([file], Directory.GetFiles(folder));

        // A file that cannot be replaced stays whole.
        Edit(doc, "edited");
        using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Equal(SaveResult.Failed, doc.SaveTo(file));
        Assert.Equal("example", TextIn(file));
        Assert.Equal([file], Directory.GetFiles(folder));
        Assert.True(doc.IsDirty);
    }

    [Fact]
    public void The_example_never_takes_the_name_of_the_users_file()
    {
        File.WriteAllText(Autosave, "{ damaged");
        _remembered = FileWith("a.gbadge", "saved");

        var doc = Start();
        Assert.Null(doc.FilePath);

        // Once the example is edited it is the autosaved design, and it must not come back as a.gbadge.
        Edit(doc, "example, edited");
        doc.Flush();
        Assert.Null(Start().FilePath);
    }

    [Fact]
    public void A_late_autosave_does_not_replace_a_newer_one()
    {
        var doc = Start();
        Edit(doc, "first");
        var late = doc.PrepareAutosave();
        Edit(doc, "second");
        doc.Flush();

        late();

        Assert.Equal("second", TextIn(Autosave));
    }

    [Fact]
    public void A_design_whose_autosave_failed_does_not_come_back_under_another_name()
    {
        _remembered = FileWith("a.gbadge", "a");
        FileWith("current.gbadge", "a");
        var doc = Start();
        var other = FileWith("b.gbadge", "b");

        using (File.Open(Autosave, FileMode.Open, FileAccess.Read, FileShare.None))
            doc.Open(other);
        Edit(doc, "b, edited");
        doc.Flush();

        Assert.NotEqual("a.gbadge", Path.GetFileName(Start().FilePath));
    }
}
