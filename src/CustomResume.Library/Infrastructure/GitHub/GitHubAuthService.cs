using CustomResume.Library.Application;

namespace CustomResume.Library.Infrastructure.GitHub;

/// <summary>https://docs.github.com/en/apps/oauth-apps/building-oauth-apps/authorizing-oauth-apps#device-flow</summary>
public class GitHubAuthService(HttpClient http, IGitHubTokenStore store, GitHubOptions options, TimeProvider time) : IGitHubAuthService
{
    private static readonly TimeSpan _renewBefore = TimeSpan.FromMinutes(5);

    // A refresh token works only once, so two requests must never renew at the same time.
    private readonly SemaphoreSlim _lock = new(1, 1);
    private GitHubToken _token;
    private bool _loaded;

    public string ManageAccessUrl => new Uri(options.WebAddress, $"settings/connections/applications/{options.ClientId}").AbsoluteUri;

    public Task<bool> IsSignedInAsync(CancellationToken cancellationToken = default) =>
        LockedAsync(async () => await LoadAsync() is not null, cancellationToken);

    public async Task<Result<GitHubSignInCode>> StartSignInAsync(CancellationToken cancellationToken = default)
    {
        var result = await PostAsync<DeviceCodeResponse>("login/device/code",
            new() { ["client_id"] = options.ClientId, ["scope"] = options.Scopes }, cancellationToken);
        if (result.IsNotSuccessful)
            return result.As<GitHubSignInCode>();

        var code = result.Data;
        return code.Error is not null || code.DeviceCode is null
            ? Failed<GitHubSignInCode>(code.Error)
            : Result<GitHubSignInCode>.Successful(new GitHubSignInCode(code.UserCode, code.VerificationUri, code.DeviceCode,
                TimeSpan.FromSeconds(code.Interval), time.GetUtcNow().AddSeconds(code.ExpiresIn)));
    }

    public async Task<Result<bool>> WaitForSignInAsync(GitHubSignInCode code, CancellationToken cancellationToken = default)
    {
        var interval = code.Interval;
        while (true)
        {
            await Task.Delay(interval, time, cancellationToken);
            if (time.GetUtcNow() >= code.ExpiresAt)
                return Failed<bool>("expired_token");

            var result = await PostAsync<TokenResponse>("login/oauth/access_token", new()
            {
                ["client_id"] = options.ClientId,
                ["device_code"] = code.DeviceCode,
                ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code"
            }, cancellationToken);

            if (result.IsNotSuccessful)
            {
                // The user is busy in the browser, so a short loss of connection should not make them start again.
                if (result.HttpResult is HttpStatusResult.ServerError)
                    continue;
                return result.As<bool>();
            }

            switch (result.Data.Error)
            {
                case "authorization_pending":
                    continue;
                case "slow_down":
                    interval = result.Data.Interval is { } seconds ? TimeSpan.FromSeconds(seconds) : interval + TimeSpan.FromSeconds(5);
                    continue;
                case null when result.Data.AccessToken is not null:
                    await LockedAsync(() => KeepAsync(result.Data), cancellationToken);
                    return Result<bool>.Successful(true);
                default:
                    return Failed<bool>(result.Data.Error);
            }
        }
    }

    public Task<Result<string>> GetAccessTokenAsync(string rejectedToken = null, CancellationToken cancellationToken = default) =>
        LockedAsync(async () =>
        {
            var token = await LoadAsync();
            if (token is null)
                return SignedOut();

            var isRejected = token.AccessToken == rejectedToken;
            if (isRejected is false && (token.ExpiresAt is null || token.ExpiresAt - time.GetUtcNow() > _renewBefore))
                return Result<string>.Successful(token.AccessToken);

            if (token.RefreshToken is null)
            {
                Forget();
                return SignedOut();
            }

            // Not cancellable: GitHub may already have used up the refresh token, and its answer holds the next one.
            var result = await PostAsync<TokenResponse>("login/oauth/access_token", new()
            {
                ["client_id"] = options.ClientId,
                ["grant_type"] = "refresh_token",
                ["refresh_token"] = token.RefreshToken
            }, CancellationToken.None);

            // GitHub could not be asked, so the refresh token may still be good.
            if (result.IsNotSuccessful)
                return result.As<string>();

            if (result.Data.AccessToken is null)
            {
                Forget();
                return SignedOut();
            }

            return Result<string>.Successful((await KeepAsync(result.Data)).AccessToken);
        }, cancellationToken);

    public Task SignOutAsync(CancellationToken cancellationToken = default) => LockedAsync(() =>
    {
        Forget();
        return Task.FromResult(true);
    }, cancellationToken);

    private async Task<GitHubToken> LoadAsync()
    {
        if (_loaded is false)
        {
            _token = await store.LoadAsync();
            _loaded = true;
        }

        return _token;
    }

    private async Task<GitHubToken> KeepAsync(TokenResponse response)
    {
        _token = new GitHubToken(response.AccessToken,
            response.ExpiresIn is { } seconds ? time.GetUtcNow().AddSeconds(seconds) : null, response.RefreshToken);
        _loaded = true;
        await store.SaveAsync(_token);
        return _token;
    }

    private void Forget()
    {
        _token = null;
        _loaded = true;
        store.Delete();
    }

    private async Task<T> LockedAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            return await action();
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task<Result<T>> PostAsync<T>(string path, Dictionary<string, string> form, CancellationToken cancellationToken) where T : class
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(options.WebAddress, path));
        request.Content = new FormUrlEncodedContent(form);
        request.Headers.Accept.ParseAdd("application/json");
        return await http.SendForResultAsync<T>(request, time, cancellationToken);
    }

    private static Result<string> SignedOut() =>
        Result<string>.NotSuccessful(["Sign in to GitHub first."], HttpStatusResult.Unauthorized);

    private static Result<T> Failed<T>(string error) => Result<T>.NotSuccessful([error switch
    {
        "expired_token" => "The code has expired. Start again to get a new one.",
        "access_denied" => "The sign-in was cancelled on GitHub.",
        "device_flow_disabled" => "Device sign-in is turned off in the settings of the app on GitHub.",
        _ => $"GitHub refused the sign-in ({error ?? "no reason given"})."
    }], HttpStatusResult.Unauthorized);

    private record DeviceCodeResponse(string DeviceCode, string UserCode, string VerificationUri, int ExpiresIn, int Interval, string Error);

    private record TokenResponse(string AccessToken, int? ExpiresIn, string RefreshToken, int? Interval, string Error);
}
