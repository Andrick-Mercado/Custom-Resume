namespace CustomResume.Library.Infrastructure.GitHub;

public interface IGitHubTokenStore
{
    /// <summary>Gives null when nobody is signed in.</summary>
    Task<GitHubToken> LoadAsync();
    Task SaveAsync(GitHubToken token);
    void Delete();
}
