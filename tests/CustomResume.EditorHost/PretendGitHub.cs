using System.Net;
using CustomResume.Library.Infrastructure.GitHub;
using CustomResume.Library.Tests.GitHub;

namespace CustomResume.EditorHost;

/// <summary>Stands in for GitHub, with one account for each visit. Nothing leaves this computer.</summary>
internal class PretendGitHub : FakeGitHub
{
    /// <summary>The page behind "Open GitHub". Opening it approves the sign-in.</summary>
    public const string ApprovalPath = "/pretend-github/";

    private const string OwnSite = "me/me.github.io";

    private readonly string _code = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant().Insert(4, "-");
    private readonly HashSet<string> _approved;
    private readonly string _address;
    private int _looks;

    public PretendGitHub(HashSet<string> approved, string address) : base(Site(""))
    {
        (_approved, _address) = (approved, address);
        // A site that was published from another computer, and a template that has got a new feature since.
        Others[OwnSite] = new FakeGitHub(Site("Made on my laptop"));
        var template = Others["Andrick-Mercado/Custom-Resume"] = new FakeGitHub(Site(""));
        template.Push("src/CustomResume.Blazor/App.razor", "new");
        Others[OwnSite].Push("src/CustomResume.Blazor/App.razor", "changed by hand");
    }

    private static Dictionary<string, string> Site(string title) => new()
    {
        ["src/CustomResume.Blazor/App.razor"] = "old",
        [DataPath] = $$$$"""{"websiteData":{"mainPage":{"title":"{{{{title}}}}"}},"personalInformation":{"person":{"fullName":"Me"}}}"""
    };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        switch ($"{request.Method} {request.RequestUri!.AbsolutePath}")
        {
            case "POST /login/device/code":
                return Json(new { device_code = "device", user_code = _code, verification_uri = $"{_address}{ApprovalPath}{_code}", expires_in = 900, interval = 5 });
            case "POST /login/oauth/access_token":
                lock (_approved) return _approved.Contains(_code) ? Json(new { access_token = ValidToken }) : Json(new { error = "authorization_pending" });
            case "GET /user":
                return Json(new { login = "me" });
            case "GET /user/repos":
                return Json(new[] { Repository("me.github.io"), Repository("taken") });
            case "POST /repos/Andrick-Mercado/Custom-Resume/generate":
                var body = await request.Content!.ReadAsStringAsync(cancellationToken);
                return body.Contains("\"my-site\"")
                    ? Json(Repository("my-site"), HttpStatusCode.Created)
                    : Json(new { message = "Name already exists on this account" }, HttpStatusCode.UnprocessableEntity);
            case $"GET {Repo}/actions/runs":
            case $"GET /repos/{OwnSite}/actions/runs":
                // Queued, then running, then done.
                var look = _looks++ % 6;
                return Json(new
                {
                    workflow_runs = new[]
                    {
                        new { path = ".github/workflows/deploy.yml", status = look < 1 ? "queued" : look < 5 ? "in_progress" : "completed", conclusion = look < 5 ? null : "success", html_url = "https://github.com/me/my-site/actions/runs/1" }
                    }
                });
            default:
                return await base.SendAsync(request, cancellationToken);
        }
    }

    private static object Repository(string name) =>
        new { name, full_name = $"me/{name}", html_url = $"https://github.com/me/{name}", default_branch = "main" };
}

internal class MemoryTokenStore : IGitHubTokenStore
{
    private GitHubToken _token;
    public Task<GitHubToken> LoadAsync() => Task.FromResult(_token);
    public Task SaveAsync(GitHubToken token) => Task.FromResult(_token = token);
    public void Delete() => _token = null;
}

/// <summary>Waits a twentieth of the time, so that nobody has to wait minutes for a pretended deployment.</summary>
internal class FastTime : TimeProvider
{
    public override ITimer CreateTimer(TimerCallback callback, object state, TimeSpan dueTime, TimeSpan period) =>
        base.CreateTimer(callback, state, dueTime > TimeSpan.Zero ? dueTime / 20 : dueTime, period);
}
