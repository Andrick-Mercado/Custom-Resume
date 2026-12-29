using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using CustomResume.Library.Application;
using CustomResume.Library.Infrastructure.GitHub;

namespace CustomResume.Library.Tests.GitHub;

public class GitHubServiceTests
{
    private const string GenerateRequest = "POST /repos/Andrick-Mercado/Custom-Resume/generate";
    private const string HeadRequest = $"GET {FakeGitHub.Repo}/git/ref/heads/main";
    private const string RunsRequest = $"GET {FakeGitHub.Repo}/actions/runs";
    private const string Images = "src/CustomResume.Blazor/wwwroot/images/";

    private static readonly GitHubRepository _repository = new("my-site", "me/my-site", "https://github.com/me/my-site", "main", false, false);

    private readonly FakeGitHub _gitHub = new();
    private readonly SkippingTime _time = new();
    private readonly MemoryTokenStore _store = new() { Token = new("token-1") };
    private readonly GitHubService _service;

    public GitHubServiceTests()
    {
        var http = new HttpClient(_gitHub);
        _service = new(http, new GitHubAuthService(http, _store, new GitHubOptions(), _time), new GitHubOptions(), _time);
    }

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Publishing_makes_one_commit_and_leaves_other_files_alone()
    {
        var before = _gitHub.Head;

        var result = await _service.PublishAsync(_repository,
            [File("database/websiteData.json", """{"a":1}"""), File("images/me.png", "é")], cancellationToken: Cancellation);

        Assert.Equal(new PublishedCommit(_gitHub.Head, true), result.Data);
        Assert.Equal(before, _gitHub.HeadParent);
        Assert.Equal("Update site content", _gitHub.HeadMessage);
        Assert.Equal(new Dictionary<string, string>
        {
            ["README.md"] = "read me",
            [".github/workflows/deploy.yml"] = "on: push",
            [FakeGitHub.DataPath] = """{"a":1}""",
            [Images + "me.png"] = "é"
        }, _gitHub.Files);
        Assert.All(_gitHub.Headers, header => Assert.Equal(new("Bearer token-1", "2026-03-10"), header));
    }

    [Fact]
    public async Task Only_the_first_publish_removes_what_a_new_site_does_not_need()
    {
        const string dependabot = ".github/dependabot.yml";
        var gitHub = new FakeGitHub(new() { [dependabot] = "version: 2", [FakeGitHub.DataPath] = "{}" });
        var http = new HttpClient(gitHub);
        var service = new GitHubService(http, new GitHubAuthService(http, _store, new GitHubOptions(), _time), new GitHubOptions(), _time);

        await service.PublishAsync(_repository, [File("images/me.png", "me")], cancellationToken: Cancellation);
        Assert.Equal([FakeGitHub.DataPath, Images + "me.png"], gitHub.Files.Keys.Order());

        gitHub.Push(dependabot, "the user's own");
        await service.PublishAsync(_repository, [File("images/me.png", "changed")], cancellationToken: Cancellation);
        Assert.Equal("the user's own", gitHub.Files[dependabot]);
    }

    [Fact]
    public async Task Publishing_the_same_files_changes_nothing()
    {
        var before = _gitHub.Head;

        var result = await _service.PublishAsync(_repository, [File("database/websiteData.json", "{}")], ["images/unknown.png"], cancellationToken: Cancellation);

        Assert.Equal(new PublishedCommit(before, false), result.Data);
        Assert.DoesNotContain(_gitHub.Requests, request => request.StartsWith("GET") is false);
    }

    [Fact]
    public async Task Publishing_removes_deleted_files()
    {
        _gitHub.Push(Images + "old.png", "old");

        var result = await _service.PublishAsync(_repository, [], ["images/old.png", "images/unknown.png"], cancellationToken: Cancellation);

        Assert.True(result.Data.HasChanges);
        Assert.DoesNotContain(Images + "old.png", _gitHub.Files.Keys);
        Assert.Contains(FakeGitHub.DataPath, _gitHub.Files.Keys);
    }

    [Fact]
    public async Task Publishing_keeps_what_someone_else_pushed_meanwhile()
    {
        _gitHub.BeforeMove = () =>
        {
            _gitHub.BeforeMove = null;
            _gitHub.Push("README.md", "changed");
        };

        var result = await _service.PublishAsync(_repository, [File("images/me.png", "me")], cancellationToken: Cancellation);

        Assert.True(result.IsSuccessful);
        Assert.Equal("changed", _gitHub.Files["README.md"]);
        Assert.Equal("me", _gitHub.Files[Images + "me.png"]);
    }

    [Fact]
    public async Task Publishing_to_a_protected_branch_is_explained_and_not_repeated()
    {
        _gitHub.Script($"PATCH {FakeGitHub.Repo}/git/refs/heads/main",
            () => FakeGitHub.Json(new { message = "Repository rule violations found" }, HttpStatusCode.UnprocessableEntity));

        var result = await _service.PublishAsync(_repository, [File("images/me.png", "me")], cancellationToken: Cancellation);

        Assert.Equal(["Repository rule violations found"], result.Errors);
        Assert.Single(_gitHub.Requests, request => request.StartsWith("PATCH"));
    }

    [Fact]
    public async Task Publishing_to_a_repository_that_is_not_a_site_is_refused()
    {
        await _service.PublishAsync(_repository, [], ["database/websiteData.json"], cancellationToken: Cancellation);
        var before = _gitHub.Head;

        var result = await _service.PublishAsync(_repository, [File("database/websiteData.json", "{}")], cancellationToken: Cancellation);

        Assert.Contains("not a site", Assert.Single(result.Errors));
        Assert.Equal(before, _gitHub.Head);
    }

    [Theory]
    [InlineData("../../../.github/workflows/deploy.yml")]
    [InlineData("images\\..\\..\\index.html")]
    [InlineData("/etc/passwd")]
    [InlineData("images//me.png")]
    [InlineData("")]
    public async Task Publishing_outside_the_site_is_refused(string path)
    {
        Assert.True((await _service.PublishAsync(_repository, [File(path, "x")], cancellationToken: Cancellation)).IsNotSuccessful);
        Assert.True((await _service.PublishAsync(_repository, [], [path], cancellationToken: Cancellation)).IsNotSuccessful);
        Assert.Empty(_gitHub.Requests);
    }

    [Fact]
    public async Task Creating_a_site_waits_until_the_files_are_copied()
    {
        _gitHub.Script(GenerateRequest, Created);
        _gitHub.Script(HeadRequest,
            () => FakeGitHub.Json(new { message = "Git Repository is empty." }, HttpStatusCode.Conflict),
            () => FakeGitHub.Json(new { message = "Not Found" }, HttpStatusCode.NotFound));

        var result = await _service.CreateSiteAsync("my-site", "About me", cancellationToken: Cancellation);

        Assert.Equal(_repository, result.Data);
        Assert.Equal(2, _time.Waits.Count);
        Assert.True(JsonNode.DeepEquals(new JsonObject { ["name"] = "my-site", ["description"] = "About me", ["private"] = false }, _gitHub.LastBody));
    }

    [Fact]
    public async Task Creating_a_site_with_a_taken_name_gives_the_reason()
    {
        _gitHub.Script(GenerateRequest, () => FakeGitHub.Json(new
        {
            message = "Could not clone",
            errors = new object[] { "Name already exists on this account", new { code = "custom", message = "name is taken" } }
        }, HttpStatusCode.UnprocessableEntity));

        var result = await _service.CreateSiteAsync("my-site", cancellationToken: Cancellation);

        Assert.Equal(["Could not clone", "Name already exists on this account", "name is taken"], result.Errors);
    }

    [Fact]
    public async Task Creating_a_site_without_a_template_is_explained() =>
        Assert.Contains("template", Assert.Single((await _service.CreateSiteAsync("my-site", cancellationToken: Cancellation)).Errors));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("..")]
    [InlineData("my site")]
    [InlineData("site\n")]
    public async Task Creating_a_site_with_an_impossible_name_is_refused(string name)
    {
        Assert.True((await _service.CreateSiteAsync(name, cancellationToken: Cancellation)).IsNotSuccessful);
        Assert.Empty(_gitHub.Requests);
    }

    [Fact]
    public async Task All_pages_of_repositories_are_listed_without_the_archived()
    {
        _gitHub.Script("GET /user/repos",
            () => FakeGitHub.Json(Enumerable.Range(0, 100).Select(i => new { name = $"r{i}", archived = i == 0 })),
            () => FakeGitHub.Json(new[] { new { name = "last", archived = false } }));

        var result = await _service.GetRepositoriesAsync(Cancellation);

        Assert.Equal(100, result.Data.Count);
        Assert.Equal("last", result.Data[^1].Name);
    }

    [Fact]
    public async Task Waiting_for_the_deployment_reports_each_step_once()
    {
        _gitHub.Script(RunsRequest, Runs(), Runs("queued"), Runs("in_progress"), () => throw new HttpRequestException("offline"),
            Runs("in_progress"), Runs("completed", "success"));
        var steps = new Steps();

        var result = await _service.WaitForDeploymentAsync(_repository, new("abc", true), steps, Cancellation);

        Assert.Equal(new Deployment(DeploymentState.Succeeded, "https://run"), result.Data);
        Assert.Equal([new(DeploymentState.Waiting, null), new(DeploymentState.Waiting, "https://run"), new(DeploymentState.Running, "https://run")], steps);
    }

    [Theory]
    [InlineData(true, "?head_sha=abc&")]
    [InlineData(false, "?branch=main&")]
    public async Task Without_changes_the_newest_deployment_counts(bool hasChanges, string expected)
    {
        _gitHub.Script(RunsRequest, Runs("completed", "success"));

        await _service.WaitForDeploymentAsync(_repository, new("abc", hasChanges), cancellationToken: Cancellation);

        Assert.StartsWith(expected, _gitHub.LastQuery);
    }

    [Theory]
    [InlineData("failure", "could not deploy")]
    [InlineData("cancelled", "cancelled")]
    public async Task A_failed_deployment_links_to_the_details(string conclusion, string expected)
    {
        _gitHub.Script(RunsRequest, Runs("completed", conclusion));

        var error = Assert.Single((await _service.WaitForDeploymentAsync(_repository, new("abc", true), cancellationToken: Cancellation)).Errors);

        Assert.Contains(expected, error);
        Assert.Contains("https://run", error);
    }

    [Fact]
    public async Task A_deployment_that_never_starts_is_reported()
    {
        _gitHub.Script(RunsRequest, Enumerable.Repeat(Runs(), 1000).ToArray());

        var result = await _service.WaitForDeploymentAsync(_repository, new("abc", true), cancellationToken: Cancellation);

        Assert.Contains("https://github.com/me/my-site/actions", Assert.Single(result.Errors));
    }

    [Fact]
    public async Task Pages_are_turned_on_once()
    {
        var first = await _service.EnablePagesAsync(_repository, Cancellation);
        var second = await _service.EnablePagesAsync(_repository, Cancellation);

        Assert.Equal("https://me.github.io/my-site/", first.Data);
        Assert.Equal(first.Data, second.Data);
        Assert.Equal("deployment-branch", (string)_gitHub.Pages["source"]!["branch"]);
        Assert.Single(_gitHub.Requests, request => request.StartsWith("GET") is false);
    }

    [Fact]
    public async Task Pages_of_another_branch_are_switched()
    {
        _gitHub.Pages = new JsonObject
        {
            ["html_url"] = "https://me.github.io/my-site/", ["build_type"] = "legacy", ["source"] = new JsonObject { ["branch"] = "main", ["path"] = "/" }
        };

        var result = await _service.EnablePagesAsync(_repository, Cancellation);

        Assert.Equal("https://me.github.io/my-site/", result.Data);
        Assert.Equal("deployment-branch", (string)_gitHub.Pages["source"]!["branch"]);
    }

    [Fact]
    public async Task A_refused_token_is_renewed_and_the_request_repeated()
    {
        _store.Token = new("revoked", _time.Now.AddHours(8), "refresh");
        _gitHub.Script("POST /login/oauth/access_token", () => FakeGitHub.Json(new { access_token = "token-1", expires_in = 28800, refresh_token = "next" }));

        Assert.True((await _service.EnablePagesAsync(_repository, Cancellation)).IsSuccessful);
        Assert.Equal("next", _store.Token.RefreshToken);
    }

    [Fact]
    public async Task A_refused_token_that_cannot_be_renewed_signs_the_user_out()
    {
        _store.Token = new("revoked");

        var result = await _service.GetUserAsync(Cancellation);

        Assert.Equal(HttpStatusResult.Unauthorized, result.HttpResult);
        Assert.Null(_store.Token);
    }

    [Fact]
    public async Task A_rate_limit_says_how_long_to_wait()
    {
        _gitHub.Script("GET /user", () =>
        {
            var response = FakeGitHub.Json(new { message = "API rate limit exceeded" }, HttpStatusCode.Forbidden);
            response.Headers.Add("x-ratelimit-remaining", "0");
            response.Headers.Add("x-ratelimit-reset", _time.Now.AddMinutes(12).ToUnixTimeSeconds().ToString());
            return response;
        });

        var result = await _service.GetUserAsync(Cancellation);

        Assert.Equal(HttpStatusResult.TooManyRequest, result.HttpResult);
        Assert.Contains("12 minute", Assert.Single(result.Errors));
    }

    private static SiteFile File(string path, string content) => new(path, Encoding.UTF8.GetBytes(content));

    private static HttpResponseMessage Created() => FakeGitHub.Json(new
    {
        name = "my-site", full_name = "me/my-site", html_url = "https://github.com/me/my-site", default_branch = "main", @private = false, archived = false
    }, HttpStatusCode.Created);

    private static Func<HttpResponseMessage> Runs(string status = null, string conclusion = null) => () => FakeGitHub.Json(new
    {
        workflow_runs = status is null
            ? []
            : new[]
            {
                new { path = ".github/workflows/other.yml", status = "completed", conclusion = "failure", html_url = "https://other" },
                new { path = ".github/workflows/deploy.yml", status, conclusion, html_url = "https://run" }
            }
    });

    private class Steps : List<Deployment>, IProgress<Deployment>
    {
        public void Report(Deployment value) => Add(value);
    }
}
