using System.Net;
using CustomResume.Library.Application;
using CustomResume.Library.Infrastructure.Drafts;
using CustomResume.Library.Infrastructure.GitHub;
using Microsoft.Extensions.Logging.Abstractions;

namespace CustomResume.Library.Tests.GitHub;

public sealed class SitePublisherTests : IDisposable
{
    private const string GenerateRequest = "POST /repos/Andrick-Mercado/Custom-Resume/generate";
    private const string Images = "src/CustomResume.Blazor/wwwroot/images/";
    private static readonly object _mySite = new { name = "my-site", full_name = "me/my-site", html_url = "https://github.com/me/my-site", default_branch = "main" };
    private static readonly byte[] _png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1];

    private readonly string _folder = Directory.CreateTempSubdirectory("publisher-tests-").FullName;
    private readonly FakeGitHub _gitHub = new();
    private readonly MemoryTokenStore _store = new() { Token = new("token-1") };
    private readonly SiteDraft _draft;
    private object[] _repositories = [];
    private string _conclusion = "success";

    public SitePublisherTests()
    {
        _draft = new(_folder, NullLogger<SiteDraft>.Instance);
        Always("GET /user", () => FakeGitHub.Json(new { login = "me" }));
        Always("GET /user/repos", () => FakeGitHub.Json(_repositories));
        Always(GenerateRequest, () => FakeGitHub.Json(_mySite, HttpStatusCode.Created));
        Always($"GET {FakeGitHub.Repo}/actions/runs", () => FakeGitHub.Json(new
        {
            workflow_runs = new[] { new { path = ".github/workflows/deploy.yml", status = "completed", conclusion = _conclusion, html_url = "https://run" } }
        }));
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private void Always(string request, Func<HttpResponseMessage> answer) =>
        _gitHub.Script(request, Enumerable.Repeat(answer, 50).ToArray());

    private SitePublisher Open()
    {
        var http = new HttpClient(_gitHub);
        var time = new SkippingTime();
        var options = new GitHubOptions();
        var auth = new GitHubAuthService(http, _store, options, time);
        return new(_folder, _draft, auth, new GitHubService(http, auth, options, time), options, NullLogger<SitePublisher>.Instance);
    }

    private async Task<SitePublisher> OpenLoadedAsync()
    {
        var publisher = Open();
        await publisher.LoadAsync();
        return publisher;
    }

    [Fact]
    public async Task A_new_site_is_created_uploaded_and_made_public()
    {
        var publisher = await OpenLoadedAsync();
        var steps = new List<PublishStep>();
        publisher.Changed += () => { if (steps.LastOrDefault() != publisher.Step) steps.Add(publisher.Step); };

        await publisher.PublishAsync("my-site");

        Assert.Empty(publisher.Errors);
        Assert.Equal([PublishStep.Creating, PublishStep.Uploading, PublishStep.Deploying, PublishStep.TurningOnPages, PublishStep.Done], steps);
        Assert.Equal("https://me.github.io/my-site/", publisher.SiteUrl);
        Assert.Equal("https://run", publisher.DeploymentUrl);
        Assert.Equal((await _draft.GetFilesAsync()).WebsiteData, _gitHub.Files[FakeGitHub.DataPath]);
        Assert.True(publisher.IsNewSite);
        Assert.False(publisher.IsBusy);
    }

    [Fact]
    public async Task The_site_is_remembered_after_a_restart_and_unused_pictures_are_removed()
    {
        var picture = (await _draft.AddImageAsync("me.png", new MemoryStream(_png))).Data;
        await _draft.UpdateAsync(data => data.WebsiteData.MainPage.ImageRoute = picture);
        await (await OpenLoadedAsync()).PublishAsync("my-site");
        _gitHub.Push(Images + "own.png", "added on GitHub");
        Assert.Contains("src/CustomResume.Blazor/wwwroot/" + picture, _gitHub.Files.Keys);

        _repositories = [_mySite];
        await _draft.UpdateAsync(data => data.WebsiteData.MainPage.ImageRoute = "");
        var publisher = await OpenLoadedAsync();
        Assert.Equal("me/my-site", publisher.Target.FullName);
        await publisher.PublishAsync();

        Assert.Equal(PublishStep.Done, publisher.Step);
        Assert.False(publisher.IsNewSite);
        Assert.Equal([Images + "own.png"], _gitHub.Files.Keys.Where(path => path.StartsWith(Images)));
        Assert.Single(_gitHub.Requests, GenerateRequest);
    }

    [Fact]
    public async Task A_repository_that_is_gone_is_not_chosen()
    {
        await (await OpenLoadedAsync()).PublishAsync("my-site");

        Assert.Null((await OpenLoadedAsync()).Target);
    }

    [Fact]
    public async Task A_failed_step_is_shown_and_can_be_tried_again()
    {
        _conclusion = "failure";
        var publisher = await OpenLoadedAsync();
        await publisher.PublishAsync("my-site");

        Assert.Equal(PublishStep.Deploying, publisher.Step);
        Assert.Contains("could not deploy", Assert.Single(publisher.Errors));

        _conclusion = "success";
        await publisher.PublishAsync("my-site");

        Assert.Equal(PublishStep.Done, publisher.Step);
        Assert.Empty(publisher.Errors);
        Assert.Single(_gitHub.Requests, GenerateRequest);
    }

    [Fact]
    public async Task A_site_that_GitHub_is_slow_to_fill_is_not_created_twice()
    {
        var publisher = await OpenLoadedAsync();
        _repositories = [_mySite];
        _gitHub.Script($"GET {FakeGitHub.Repo}/git/ref/heads/main",
            Enumerable.Repeat(() => FakeGitHub.Json(new { message = "Git Repository is empty." }, HttpStatusCode.Conflict), 61).ToArray());

        await publisher.PublishAsync("my-site");
        Assert.Contains("still copying", Assert.Single(publisher.Errors));

        await publisher.PublishAsync("my-site");
        Assert.Equal(PublishStep.Done, publisher.Step);
        Assert.Single(_gitHub.Requests, GenerateRequest);
    }

    [Fact]
    public async Task Unfinished_content_is_not_published()
    {
        await _draft.UpdateAsync(data => data.WebsiteData.MainPage.Title = "");
        var publisher = await OpenLoadedAsync();

        await publisher.PublishAsync("my-site");

        Assert.Equal(["Enter a title for the main page."], publisher.Errors);
        Assert.DoesNotContain(GenerateRequest, _gitHub.Requests);
    }

    [Fact]
    public async Task Signing_in_shows_the_code_and_then_the_account()
    {
        _store.Token = null;
        _gitHub.Script("POST /login/device/code", () => FakeGitHub.Json(new
        {
            device_code = "device", user_code = "ABCD-1234", verification_uri = "https://github.com/login/device", expires_in = 900, interval = 5
        }));
        _gitHub.Script("POST /login/oauth/access_token", () => FakeGitHub.Json(new { access_token = "token-1" }));
        var publisher = await OpenLoadedAsync();
        Assert.Null(publisher.User);
        Assert.Empty(publisher.Errors);
        var codes = new HashSet<string>();
        publisher.Changed += () => codes.Add(publisher.SignInCode?.UserCode);

        await publisher.SignInAsync();

        Assert.Contains("ABCD-1234", codes);
        Assert.Null(publisher.SignInCode);
        Assert.Equal("me", publisher.User.Login);

        await publisher.SignOutAsync();
        Assert.Null(publisher.User);
        Assert.Null(_store.Token);
    }

    [Fact]
    public async Task A_sign_in_that_has_ended_is_offered_again()
    {
        var publisher = await OpenLoadedAsync();
        _gitHub.ValidToken = "another";

        publisher.Select(new("my-site", "me/my-site", "https://github.com/me/my-site", "main", false, false));
        await publisher.PublishAsync();

        Assert.Null(publisher.User);
        Assert.Single(publisher.Errors);
    }

    [Fact]
    public async Task Waiting_for_the_deployment_can_be_stopped()
    {
        var publisher = await OpenLoadedAsync();
        publisher.Changed += () => { if (publisher.Step is PublishStep.Deploying) publisher.Cancel(); };

        await publisher.PublishAsync("my-site");

        Assert.Equal(PublishStep.None, publisher.Step);
        Assert.Empty(publisher.Errors);
        Assert.False(publisher.IsBusy);
        Assert.Equal("me/my-site", publisher.Target.FullName);
    }

    private static readonly GitHubRepository _other = new("my-site", "me/my-site", "https://github.com/me/my-site", "main", false, false);

    private static string SiteWith(string title, string picture = null) =>
        $$$$"""{"websiteData":{"mainPage":{"title":"{{{{title}}}}","imageRoute":"{{{{picture}}}}"}},"personalInformation":{"person":{"fullName":"Me"}}}""";

    private async Task<string> TitleAsync() => (await _draft.GetAsync()).WebsiteData.MainPage.Title;

    private Task EditAsync(string title) => _draft.UpdateAsync(data => data.WebsiteData.MainPage.Title = title);

    [Fact]
    public async Task A_site_from_elsewhere_is_replaced_only_when_the_user_says_so()
    {
        _gitHub.Push(FakeGitHub.DataPath, SiteWith("From my laptop"));
        var before = _gitHub.Head;
        var publisher = await OpenLoadedAsync();
        publisher.Select(_other);

        await publisher.PublishAsync();
        Assert.True(publisher.WouldReplaceSite);
        Assert.Empty(publisher.Errors);
        Assert.Equal(PublishStep.None, publisher.Step);
        Assert.Equal(before, _gitHub.Head);

        await publisher.PublishAsync(replaceSite: true);
        Assert.False(publisher.WouldReplaceSite);
        Assert.Equal(PublishStep.Done, publisher.Step);

        // From now on it is known, until someone else changes it.
        await EditAsync("Again");
        await publisher.PublishAsync();
        Assert.Equal(PublishStep.Done, publisher.Step);
        _gitHub.Push(FakeGitHub.DataPath, SiteWith("From my laptop"));
        await publisher.PublishAsync();
        Assert.True(publisher.WouldReplaceSite);
    }

    [Fact]
    public async Task A_published_site_can_be_opened_edited_and_published_again()
    {
        _gitHub.Push(Images + "me.png", _png);
        _gitHub.Push(FakeGitHub.DataPath, "\uFEFF" + SiteWith("From my laptop", "images/me.png"));
        var publisher = await OpenLoadedAsync();
        publisher.Select(_other);

        await publisher.OpenAsync();

        Assert.Empty(publisher.Errors);
        Assert.Equal("me/my-site", publisher.OpenedSite);
        Assert.Equal("From my laptop", await TitleAsync());
        Assert.False(_draft.CanUndo);
        var picture = Assert.Single((await _draft.GetFilesAsync()).Images);
        Assert.Matches("^images/me-[0-9a-f]{8}\\.png$", picture.Key);
        Assert.Equal(_png, picture.Value);

        await EditAsync("Edited here");
        _repositories = [_mySite];
        publisher = await OpenLoadedAsync();
        Assert.Equal("me/my-site", publisher.Target.FullName);
        await publisher.PublishAsync();
        Assert.Equal(PublishStep.Done, publisher.Step);
        Assert.Contains("Edited here", _gitHub.Files[FakeGitHub.DataPath]);
        // The user put this one there, so it stays.
        Assert.Contains(Images + "me.png", _gitHub.Files.Keys);

        // The app put the other one there. Another computer knows that too, once it has opened the site.
        File.Delete(Path.Combine(_folder, "published.json"));
        File.Delete(Path.Combine(_folder, picture.Key));
        publisher.Select(_other);
        await publisher.OpenAsync(replaceDraft: true);
        Assert.Equal(picture.Key, Assert.Single((await _draft.GetFilesAsync()).Images).Key);
        await _draft.UpdateAsync(data => data.WebsiteData.MainPage.ImageRoute = "");
        await publisher.PublishAsync();
        Assert.Equal([Images + "me.png"], _gitHub.Files.Keys.Where(path => path.StartsWith(Images)));
    }

    [Fact]
    public async Task Edits_that_are_not_published_are_deleted_only_when_the_user_says_so()
    {
        var publisher = await OpenLoadedAsync();
        await publisher.PublishAsync("my-site");
        await publisher.OpenAsync();
        Assert.False(publisher.WouldReplaceDraft);
        Assert.Equal("me/my-site", publisher.OpenedSite);

        await EditAsync("Not published");
        await publisher.OpenAsync();
        Assert.True(publisher.WouldReplaceDraft);
        Assert.Equal("Not published", await TitleAsync());

        await publisher.OpenAsync(replaceDraft: true);
        Assert.Equal("About Me", await TitleAsync());
    }

    [Fact]
    public async Task A_site_that_cannot_be_read_leaves_the_draft_and_the_record_alone()
    {
        var publisher = await OpenLoadedAsync();
        await publisher.PublishAsync("my-site");
        _gitHub.Push(FakeGitHub.DataPath, """{"configurations":{"websiteTheme":"Purple"}}""");

        await publisher.OpenAsync();

        Assert.Contains("newer version", Assert.Single(publisher.Errors));
        Assert.Equal("About Me", await TitleAsync());
        _repositories = [_mySite];
        Assert.Equal("me/my-site", (await OpenLoadedAsync()).Target.FullName);
    }

    [Fact]
    public async Task The_code_of_a_site_is_updated_and_deployed()
    {
        _gitHub.Push("App.razor", "1");
        var template = _gitHub.Others["Andrick-Mercado/Custom-Resume"] = new FakeGitHub(_gitHub.Files);
        var publisher = await OpenLoadedAsync();
        await publisher.PublishAsync("my-site");
        template.Push("App.razor", "2");

        await publisher.FindUpdateAsync();
        Assert.NotEmpty(publisher.Update.Changes);
        await publisher.UpdateCodeAsync(publisher.Update);

        Assert.Empty(publisher.Errors);
        Assert.Equal(PublishStep.Done, publisher.Step);
        Assert.True(publisher.IsCodeUpdate);
        Assert.Equal("2", _gitHub.Files["App.razor"]);
        // The content is still the one that this app published.
        await EditAsync("After the update");
        await publisher.PublishAsync();
        Assert.Equal(PublishStep.Done, publisher.Step);
    }
}
