using CustomResume.Library.Domain;
using CustomResume.Library.Infrastructure.Drafts;
using Microsoft.Extensions.Logging.Abstractions;

namespace CustomResume.Library.Tests;

public sealed class SiteDraftTests : IDisposable
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 1, 2, 3];

    private readonly string _folder = Directory.CreateTempSubdirectory("draft-tests-").FullName;
    private readonly SiteDraft _draft;

    public SiteDraftTests() => _draft = Open();

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string DataFile => Path.Combine(_folder, "websiteData.json");

    private SiteDraft Open() => new(_folder, NullLogger<SiteDraft>.Instance);

    private static Action<WebsiteDatabaseData> Rename(string title) => data => data.WebsiteData.MainPage.Title = title;

    private static async Task<string> TitleOf(SiteDraft draft) => (await draft.GetAsync()).WebsiteData.MainPage.Title;

    [Fact]
    public async Task An_edit_is_still_there_after_a_restart()
    {
        Assert.True((await _draft.UpdateAsync(Rename("Hello"))).IsSuccessful);

        Assert.Equal("Hello", await TitleOf(Open()));
    }

    [Fact]
    public async Task The_file_is_written_like_the_one_in_the_site()
    {
        const string json = """
            {
              "configurations": {
                "websiteTheme": "Green",
                "enableDarkMode": true
              },
            """;
        await _draft.UpdateAsync(data =>
        {
            data.Configurations.EnableDarkMode = true;
            data.WebsiteData.MainPage.Title = "I'm José & <co>";
        });

        var saved = (await _draft.GetFilesAsync()).WebsiteData;

        Assert.StartsWith(json, saved, StringComparison.Ordinal);
        Assert.Contains("\"title\": \"I'm José & <co>\"", saved);
    }

    [Fact]
    public async Task Changing_a_returned_copy_does_not_change_the_draft()
    {
        var before = await TitleOf(_draft);

        (await _draft.GetAsync()).WebsiteData.MainPage.Title = "Changed";

        Assert.Equal(before, await TitleOf(_draft));
    }

    [Fact]
    public async Task Edits_can_be_undone_and_redone()
    {
        var original = await TitleOf(_draft);
        await _draft.UpdateAsync(Rename("One"));
        await _draft.UpdateAsync(Rename("Two"));

        await _draft.UndoAsync();
        Assert.Equal("One", await TitleOf(_draft));
        Assert.Equal("One", await TitleOf(Open()));

        await _draft.UndoAsync();
        Assert.Equal(original, await TitleOf(_draft));
        Assert.False(_draft.CanUndo);

        await _draft.RedoAsync();
        await _draft.RedoAsync();
        Assert.Equal("Two", await TitleOf(_draft));
        Assert.False(_draft.CanRedo);
    }

    [Fact]
    public async Task A_new_edit_after_undo_drops_the_redo()
    {
        await _draft.UpdateAsync(Rename("One"));
        await _draft.UndoAsync();
        await _draft.UpdateAsync(Rename("Two"));

        Assert.False(_draft.CanRedo);
        Assert.True((await _draft.RedoAsync()).IsSuccessful);
        Assert.Equal("Two", await TitleOf(_draft));
    }

    [Fact]
    public async Task Only_real_changes_are_announced_and_undoable()
    {
        var changes = 0;
        _draft.Changed += () => changes++;

        await _draft.UpdateAsync(_ => { });
        await _draft.UndoAsync();
        Assert.Equal(0, changes);
        Assert.False(_draft.CanUndo);

        await _draft.UpdateAsync(Rename("One"));
        await _draft.UndoAsync();
        await _draft.RedoAsync();
        Assert.Equal(3, changes);
    }

    [Fact]
    public async Task Edits_made_at_the_same_time_are_all_kept()
    {
        var before = (await _draft.GetAsync()).WebsiteData.MainPage.Paragraphs.Count;

        await Task.WhenAll(Enumerable.Range(0, 20).Select(i => Task.Run(() =>
            _draft.UpdateAsync(data => data.WebsiteData.MainPage.Paragraphs.Add($"{i}")))));

        Assert.Equal(before + 20, (await Open().GetAsync()).WebsiteData.MainPage.Paragraphs.Count);
    }

    [Fact]
    public async Task An_edit_that_cannot_be_saved_is_reported_and_not_kept()
    {
        var before = await TitleOf(_draft);
        Directory.CreateDirectory(DataFile + ".tmp"); // Takes the place of the file that saving needs.

        var result = await _draft.UpdateAsync(Rename("Lost"));

        Assert.True(result.IsNotSuccessful);
        Assert.NotEmpty(result.Errors);
        Assert.Equal(before, await TitleOf(_draft));
        Assert.False(_draft.CanUndo);
    }

    [Fact]
    public async Task An_unreadable_draft_is_set_aside_and_not_lost()
    {
        await File.WriteAllTextAsync(DataFile, "{ broken", TestContext.Current.CancellationToken);

        Assert.NotNull(await TitleOf(_draft));

        var copy = Assert.Single(Directory.GetFiles(_folder, "websiteData.unreadable-*.json"));
        Assert.Equal("{ broken", await File.ReadAllTextAsync(copy, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Parts_missing_from_the_file_are_filled_in()
    {
        await File.WriteAllTextAsync(DataFile, """{ "WebsiteData": { "OtherPages": [ null, { "Title": "A" } ] } }""", TestContext.Current.CancellationToken);

        var data = await _draft.GetAsync();

        Assert.NotNull(data.PersonalInformation.SocialMediaLinks);
        Assert.Empty(Assert.Single(data.WebsiteData.OtherPages).Cards);
    }

    [Fact]
    public async Task Only_the_images_in_use_are_published()
    {
        var used = (await _draft.AddImageAsync("My Photo (1).PNG", new MemoryStream(Png))).Data;
        var unused = (await _draft.AddImageAsync("other.jpeg", new MemoryStream(Jpeg))).Data;
        await _draft.UpdateAsync(data => data.WebsiteData.MainPage.ImageRoute = used);

        Assert.Matches("^images/my-photo-1-[0-9a-f]{8}\\.png$", used);
        Assert.Matches("^images/other-[0-9a-f]{8}\\.jpg$", unused);
        var image = Assert.Single((await _draft.GetFilesAsync()).Images);
        Assert.Equal(used, image.Key);
        Assert.Equal(Png, image.Value);
    }

    [Fact]
    public async Task Two_pictures_with_the_same_name_are_both_kept()
    {
        var first = (await _draft.AddImageAsync("me.png", new MemoryStream(Png))).Data;
        var second = (await _draft.AddImageAsync("me.png", new MemoryStream([.. Png, 4]))).Data;

        Assert.NotEqual(first, second);
        Assert.True(File.Exists(Path.Combine(_folder, first)));
        Assert.True(File.Exists(Path.Combine(_folder, second)));
    }

    [Fact]
    public async Task A_picture_that_is_on_screen_can_be_added_again()
    {
        var first = (await _draft.AddImageAsync("me.png", new MemoryStream(Png))).Data;
        await using var shown = new FileStream(Path.Combine(_folder, first), FileMode.Open, FileAccess.Read, FileShare.None);

        var again = await _draft.AddImageAsync("me.png", new MemoryStream(Png));

        Assert.True(again.IsSuccessful);
        Assert.Equal(first, again.Data);
    }

    [Fact]
    public async Task Files_that_are_not_small_pictures_are_refused()
    {
        var tooLarge = new byte[SiteDraft.MaxImageBytes + 1];
        Png.CopyTo(tooLarge, 0);

        Assert.True((await _draft.AddImageAsync("page.png", new MemoryStream("<html>"u8.ToArray()))).IsNotSuccessful);
        Assert.True((await _draft.AddImageAsync("large.png", new MemoryStream(tooLarge))).IsNotSuccessful);
        Assert.True((await _draft.AddImageAsync("largest.png", new MemoryStream(tooLarge[..^1]))).IsSuccessful);
    }

    [Theory]
    [InlineData("../secret.png")]
    [InlineData("images/../secret.png")]
    [InlineData("https://example.com/a.png")]
    public async Task A_picture_path_cannot_reach_other_files(string path)
    {
        await File.WriteAllBytesAsync(Path.Combine(_folder, "secret.png"), Png, TestContext.Current.CancellationToken);
        Directory.CreateDirectory(Path.Combine(_folder, "images"));
        await _draft.UpdateAsync(data => data.WebsiteData.MainPage.ImageRoute = path);

        Assert.Empty((await _draft.GetFilesAsync()).Images);
    }

    [Fact]
    public async Task A_new_draft_is_ready_to_publish() => Assert.Empty(await _draft.GetProblemsAsync());

    [Fact]
    public async Task Unfinished_content_is_saved_and_reported()
    {
        await _draft.UpdateAsync(data =>
        {
            data.PersonalInformation.Person.FullName = " ";
            data.WebsiteData.MainPage.Title = null;
            data.WebsiteData.OtherPages =
            [
                new OtherPages { Endpoint = "a" },
                new OtherPages { Title = "Same", Endpoint = "A" },
                new OtherPages { Title = "Address", Endpoint = "my page" },
                new OtherPages { Title = "Link", Endpoint = "javascript:alert(1)", PageFormat = CardType.ExternalLink },
                new OtherPages { Title = "Card", Endpoint = "card", Cards = [new Card { Title = "C", LearnMoreUrl = "example.com" }] }
            ];
        });

        var problems = await Open().GetProblemsAsync();

        Assert.Equal(7, problems.Count);
    }
}
