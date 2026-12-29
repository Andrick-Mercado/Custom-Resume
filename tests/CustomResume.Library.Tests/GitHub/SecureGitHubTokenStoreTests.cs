using CustomResume.Library.Infrastructure.GitHub;
using Microsoft.Maui.Storage;

namespace CustomResume.Library.Tests.GitHub;

public class SecureGitHubTokenStoreTests
{
    private readonly FakeStorage _storage = new();

    [Fact]
    public async Task A_saved_token_comes_back_the_same()
    {
        var token = new GitHubToken("access", DateTimeOffset.UnixEpoch, "refresh");

        await new SecureGitHubTokenStore(_storage).SaveAsync(token);

        Assert.Equal(token, await new SecureGitHubTokenStore(_storage).LoadAsync());
    }

    [Fact]
    public async Task An_unreadable_token_is_removed()
    {
        _storage.Values["github_token"] = "not a token";

        Assert.Null(await new SecureGitHubTokenStore(_storage).LoadAsync());
        Assert.Empty(_storage.Values);
    }

    private class FakeStorage : ISecureStorage
    {
        public Dictionary<string, string> Values { get; } = [];
        public Task<string> GetAsync(string key) => Task.FromResult(Values.GetValueOrDefault(key));
        public Task SetAsync(string key, string value)
        {
            Values[key] = value;
            return Task.CompletedTask;
        }
        public bool Remove(string key) => Values.Remove(key);
        public void RemoveAll() => Values.Clear();
    }
}
