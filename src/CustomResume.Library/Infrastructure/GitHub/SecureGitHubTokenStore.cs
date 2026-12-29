using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Maui.Storage;

namespace CustomResume.Library.Infrastructure.GitHub;

/// <summary>Keeps the token encrypted by the operating system, for the current user only.</summary>
public class SecureGitHubTokenStore(ISecureStorage storage, ILogger<SecureGitHubTokenStore> logger = null) : IGitHubTokenStore
{
    private const string _key = "github_token";

    public async Task<GitHubToken> LoadAsync()
    {
        try
        {
            var json = await storage.GetAsync(_key);
            return string.IsNullOrEmpty(json) ? null : JsonSerializer.Deserialize<GitHubToken>(json);
        }
        catch (Exception ex)
        {
            // The encryption key can change, for example after Windows is reset. Signing in again fixes it.
            logger?.LogWarning(ex, "The saved GitHub sign-in cannot be read");
            Delete();
            return null;
        }
    }

    public async Task SaveAsync(GitHubToken token)
    {
        try
        {
            await storage.SetAsync(_key, JsonSerializer.Serialize(token));
        }
        catch (Exception ex)
        {
            // The sign-in still works until the app closes.
            logger?.LogWarning(ex, "The GitHub sign-in cannot be saved");
        }
    }

    public void Delete()
    {
        try
        {
            storage.Remove(_key);
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "The saved GitHub sign-in cannot be removed");
        }
    }
}
