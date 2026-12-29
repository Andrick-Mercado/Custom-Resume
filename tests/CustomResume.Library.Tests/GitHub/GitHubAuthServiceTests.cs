using System.Net;
using CustomResume.Library.Application;
using CustomResume.Library.Infrastructure.GitHub;

namespace CustomResume.Library.Tests.GitHub;

public class GitHubAuthServiceTests
{
    private const string TokenRequest = "POST /login/oauth/access_token";

    private readonly FakeGitHub _gitHub = new();
    private readonly SkippingTime _time = new();
    private readonly MemoryTokenStore _store = new();
    private readonly GitHubAuthService _auth;

    public GitHubAuthServiceTests() => _auth = new(new HttpClient(_gitHub), _store, new GitHubOptions { ClientId = "client" }, _time);

    [Fact]
    public async Task Signing_in_waits_for_the_user_and_keeps_the_token()
    {
        ScriptCode();
        _gitHub.Script(TokenRequest, Error("authorization_pending"), () => throw new HttpRequestException("offline"), Token("new", 28800, "refresh"));

        var code = await _auth.StartSignInAsync(TestContext.Current.CancellationToken);
        Assert.Equal("WDJB-MJHT", code.Data.UserCode);
        Assert.Equal("https://github.com/login/device", code.Data.VerificationUri);
        Assert.Equal("repo workflow offline_access", _gitHub.LastForm["scope"]);
        Assert.False(await _auth.IsSignedInAsync(TestContext.Current.CancellationToken));

        var result = await _auth.WaitForSignInAsync(code.Data, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccessful);
        Assert.Equal("device", _gitHub.LastForm["device_code"]);
        Assert.Equal("urn:ietf:params:oauth:grant-type:device_code", _gitHub.LastForm["grant_type"]);
        Assert.True(await _auth.IsSignedInAsync(TestContext.Current.CancellationToken));
        Assert.Equal(new GitHubToken("new", _time.Now.AddSeconds(28800), "refresh"), _store.Token);
    }

    [Fact]
    public async Task Signing_in_slows_down_when_told()
    {
        ScriptCode();
        _gitHub.Script(TokenRequest, Error("slow_down"), () => FakeGitHub.Json(new { error = "slow_down", interval = 20 }), Token("new"));

        await _auth.WaitForSignInAsync((await _auth.StartSignInAsync(TestContext.Current.CancellationToken)).Data, TestContext.Current.CancellationToken);

        Assert.Equal([5, 10, 20], _time.Waits.Select(wait => (int)wait.TotalSeconds));
    }

    [Theory]
    [InlineData("access_denied", "cancelled")]
    [InlineData("expired_token", "expired")]
    [InlineData("something_new", "something_new")]
    public async Task Signing_in_explains_a_refusal(string error, string expected)
    {
        ScriptCode();
        _gitHub.Script(TokenRequest, Error(error));

        var result = await _auth.WaitForSignInAsync((await _auth.StartSignInAsync(TestContext.Current.CancellationToken)).Data, TestContext.Current.CancellationToken);

        Assert.True(result.IsNotSuccessful);
        Assert.Contains(expected, Assert.Single(result.Errors));
        Assert.Null(_store.Token);
    }

    [Fact]
    public async Task Signing_in_gives_up_when_the_code_expires()
    {
        ScriptCode();
        _gitHub.Script(TokenRequest, Enumerable.Repeat(Error("authorization_pending"), 1000).ToArray());

        var result = await _auth.WaitForSignInAsync((await _auth.StartSignInAsync(TestContext.Current.CancellationToken)).Data, TestContext.Current.CancellationToken);

        Assert.Contains("expired", Assert.Single(result.Errors));
    }

    [Fact]
    public async Task Turned_off_device_sign_in_is_explained()
    {
        _gitHub.Script("POST /login/device/code", Error("device_flow_disabled"));

        var result = await _auth.StartSignInAsync(TestContext.Current.CancellationToken);

        Assert.Contains("turned off", Assert.Single(result.Errors));
    }

    [Fact]
    public async Task A_token_without_an_end_date_is_used_as_it_is()
    {
        _store.Token = new("saved");
        _time.Now = _time.Now.AddYears(5);

        Assert.Equal("saved", (await _auth.GetAccessTokenAsync(cancellationToken: TestContext.Current.CancellationToken)).Data);
        Assert.Empty(_gitHub.Requests);
    }

    [Fact]
    public async Task An_expired_token_is_renewed_once_for_all_requests()
    {
        _store.Token = new("old", _time.Now, "refresh-1");
        _gitHub.Script(TokenRequest, Token("new", 28800, "refresh-2"));

        var tokens = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => _auth.GetAccessTokenAsync()));

        Assert.All(tokens, token => Assert.Equal("new", token.Data));
        Assert.Single(_gitHub.Requests);
        Assert.Equal("refresh-1", _gitHub.LastForm["refresh_token"]);
        Assert.Equal("refresh-2", _store.Token.RefreshToken);
    }

    [Fact]
    public async Task A_refused_renewal_signs_the_user_out()
    {
        _store.Token = new("old", _time.Now, "refresh");
        _gitHub.Script(TokenRequest, Error("bad_refresh_token"));

        var result = await _auth.GetAccessTokenAsync(cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusResult.Unauthorized, result.HttpResult);
        Assert.Null(_store.Token);
    }

    [Fact]
    public async Task Losing_the_connection_does_not_sign_the_user_out()
    {
        _store.Token = new("old", _time.Now, "refresh");
        _gitHub.Script(TokenRequest, () => new HttpResponseMessage(HttpStatusCode.BadGateway));

        var result = await _auth.GetAccessTokenAsync(cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusResult.ServerError, result.HttpResult);
        Assert.NotNull(_store.Token);
    }

    [Fact]
    public async Task Signing_out_removes_the_saved_token()
    {
        _store.Token = new("saved");

        await _auth.SignOutAsync(TestContext.Current.CancellationToken);

        Assert.Null(_store.Token);
        Assert.False(await _auth.IsSignedInAsync(TestContext.Current.CancellationToken));
    }

    private void ScriptCode() => _gitHub.Script("POST /login/device/code", () => FakeGitHub.Json(new
    {
        device_code = "device", user_code = "WDJB-MJHT", verification_uri = "https://github.com/login/device", expires_in = 900, interval = 5
    }));

    private static Func<HttpResponseMessage> Error(string error) => () => FakeGitHub.Json(new { error });

    private static Func<HttpResponseMessage> Token(string token, int? expiresIn = null, string refresh = null) => () =>
        FakeGitHub.Json(new { access_token = token, token_type = "bearer", scope = "repo", expires_in = expiresIn, refresh_token = refresh });
}

internal class MemoryTokenStore : IGitHubTokenStore
{
    public GitHubToken Token { get; set; }
    public Task<GitHubToken> LoadAsync() => Task.FromResult(Token);
    public Task SaveAsync(GitHubToken token)
    {
        Token = token;
        return Task.CompletedTask;
    }
    public void Delete() => Token = null;
}
