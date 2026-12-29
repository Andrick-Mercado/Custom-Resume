using System.Net;
using CustomResume.Library.Application;
using CustomResume.Library.Infrastructure.GitHub;

namespace CustomResume.Library.Tests.GitHub;

public class CodeUpdateTests
{
    private const string Page = "src/CustomResume.Blazor/App.razor";
    private const string Workflow = ".github/workflows/deploy.yml";
    private const string Dependabot = ".github/dependabot.yml";
    private const string Picture = "src/CustomResume.Blazor/wwwroot/images/default.png";
    private static readonly byte[] _binary = [0x89, 0x50, 0, 0xFF];
    private static readonly byte[] _withMark = [0xEF, 0xBB, 0xBF, 65];

    private static readonly GitHubRepository _repository = new("my-site", "me/my-site", "https://github.com/me/my-site", "main", false, false);

    private readonly FakeGitHub _template = new(Files());
    private readonly FakeGitHub _site = new(Files());
    private readonly GitHubService _service;

    public CodeUpdateTests()
    {
        _site.Others["Andrick-Mercado/Custom-Resume"] = _template;
        var http = new HttpClient(_site);
        var time = new SkippingTime();
        _service = new(http, new GitHubAuthService(http, new MemoryTokenStore { Token = new("token-1") }, new GitHubOptions(), time), new GitHubOptions(), time);
    }

    private static Dictionary<string, string> Files() => new()
    {
        ["README.md"] = "read me", [FakeGitHub.DataPath] = "{}", [Workflow] = "on: push", [Dependabot] = "version: 2", [Page] = "1", [Picture] = "potato"
    };

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private async Task<CodeUpdate> FindAsync()
    {
        var result = await _service.FindCodeUpdateAsync(_repository, Cancellation);
        Assert.Empty(result.Errors);
        return result.Data;
    }

    private async Task<CodeUpdate> UpdateAsync()
    {
        var update = await FindAsync();
        Assert.Empty((await _service.UpdateCodeAsync(_repository, update, Cancellation)).Errors);
        return update;
    }

    [Fact]
    public async Task An_update_brings_the_new_code_and_keeps_the_content()
    {
        await _service.PublishAsync(_repository, [new("database/websiteData.json", "mine"u8.ToArray()), new("images/me.png", "me"u8.ToArray())], cancellationToken: Cancellation);
        _site.Push("CNAME", "example.com");
        _site.Push(Picture, "my own potato");
        _template.Push(Page, "2");
        _template.Push(Workflow, "on: [push]");
        _template.Push("new.razor", "new");
        _template.Push("icon.png", _binary);
        _template.Push("marked.cs", _withMark);
        _template.Push(FakeGitHub.DataPath, "the template's");
        _template.Push(Dependabot, "version: 3");
        _template.Push(Picture, "another potato");
        var before = _site.Head;

        var update = await UpdateAsync();

        Assert.Empty(update.Replaced);
        Assert.Equal(before, _site.HeadParent);
        Assert.Equal(new Dictionary<string, string>
        {
            ["README.md"] = "read me", [FakeGitHub.DataPath] = "mine", [Workflow] = "on: [push]", [Page] = "2", [Picture] = "my own potato",
            ["src/CustomResume.Blazor/wwwroot/images/me.png"] = "me", ["CNAME"] = "example.com", ["new.razor"] = "new",
            ["icon.png"] = _template.Files["icon.png"], ["marked.cs"] = _template.Files["marked.cs"]
        }, _site.Files);
        // Two for the publish above. Of the update, only the two that cannot travel as text are uploaded by themselves.
        Assert.Equal(4, _site.Requests.Count(request => request == $"POST {FakeGitHub.Repo}/git/blobs"));
        Assert.Empty((await FindAsync()).Changes);
    }

    [Fact]
    public async Task The_next_update_starts_from_the_last_one()
    {
        _template.Push(Page, "2");
        await UpdateAsync();
        _template.Remove(Page);
        // More than one page of history.
        for (var i = 0; i < 120; i++) _site.Push(FakeGitHub.DataPath, $"{i}");

        var update = await UpdateAsync();

        Assert.Equal([new(Page, "100644", null)], update.Changes);
        Assert.Empty(update.Replaced);
        Assert.DoesNotContain(Page, _site.Files.Keys);
    }

    [Fact]
    public async Task A_site_with_exactly_one_page_of_history_is_compared_with_its_first_commit()
    {
        for (var i = 0; i < 99; i++) _site.Push(FakeGitHub.DataPath, $"{i}");
        _template.Push(Page, "2");

        Assert.Empty((await FindAsync()).Replaced);
    }

    [Fact]
    public async Task Files_that_the_user_changed_are_named_before_they_are_replaced()
    {
        _site.Push(Page, "my own");
        _site.Push(Workflow, "my own");
        _site.Push("README.md", "my own");
        _template.Push(Page, "2");
        _template.Push("README.md", "read more");

        var update = await UpdateAsync();

        Assert.Equal([Page], update.Replaced);
        Assert.Equal("2", _site.Files[Page]);
        Assert.Equal("my own", _site.Files[Workflow]);
        Assert.Equal("my own", _site.Files["README.md"]);
    }

    [Fact]
    public async Task A_template_that_changed_only_the_desktop_app_is_no_update()
    {
        _template.Push("src/CustomResume.Maui/App.xaml", "new");
        _template.Push("docs/how.md", "new");
        Assert.Empty((await FindAsync()).Changes);

        // Together with another change they come along, so that the code fits together.
        _template.Push(Page, "2");
        Assert.Equal(3, (await FindAsync()).Changes.Count);
    }

    [Fact]
    public void The_deployment_ignores_what_is_no_update()
    {
        var folder = AppContext.BaseDirectory;
        while (File.Exists(Path.Combine(folder, "Custom-Resume.sln")) is false) folder = Path.GetDirectoryName(folder);
        var workflow = File.ReadAllText(Path.Combine(folder, Workflow));

        Assert.All(new GitHubOptions().NotDeployed, pattern => Assert.Contains($"'{pattern}'", workflow));
    }

    [Fact]
    public async Task A_site_that_changed_after_the_look_is_left_alone()
    {
        _template.Push(Page, "2");
        var update = await FindAsync();
        _site.Push(FakeGitHub.DataPath, "newer");
        var before = _site.Head;

        Assert.Equal(HttpStatusResult.Conflict, (await _service.UpdateCodeAsync(_repository, update, Cancellation)).HttpResult);
        Assert.Equal(before, _site.Head);

        update = await FindAsync();
        _site.BeforeMove = () => { _site.BeforeMove = null; _site.Push(FakeGitHub.DataPath, "newest"); };
        Assert.Equal(HttpStatusResult.Conflict, (await _service.UpdateCodeAsync(_repository, update, Cancellation)).HttpResult);
        Assert.Equal("1", _site.Files[Page]);
    }

    [Theory]
    [InlineData(Workflow, true)]
    [InlineData(Page, false)]
    public async Task A_refused_workflow_change_says_to_sign_in_again(string path, bool expected)
    {
        _template.Push(path, "2");
        _site.Script($"POST {FakeGitHub.Repo}/git/trees", () => FakeGitHub.Json(new { message = "Not Found" }, HttpStatusCode.NotFound));

        var result = await _service.UpdateCodeAsync(_repository, await FindAsync(), Cancellation);

        Assert.True(result.IsNotSuccessful);
        Assert.Equal(expected, result.Errors.Any(error => error.Contains("sign in again")));
    }

    [Fact]
    public async Task A_repository_that_is_not_a_site_is_refused()
    {
        _site.Remove(FakeGitHub.DataPath);

        Assert.Contains("not a site", Assert.Single((await _service.FindCodeUpdateAsync(_repository, Cancellation)).Errors));
        Assert.Contains("not a site", Assert.Single((await _service.GetSiteAsync(_repository, Cancellation)).Errors));
    }
}
