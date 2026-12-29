namespace CustomResume.Library.Infrastructure.GitHub;

/// <summary>What the user needs to sign in: they open <see cref="VerificationUri"/> and type <see cref="UserCode"/>.</summary>
public record GitHubSignInCode(string UserCode, string VerificationUri, string DeviceCode, TimeSpan Interval, DateTimeOffset ExpiresAt);

/// <summary>The dates and the refresh token are null when GitHub issues a token that does not expire.</summary>
public record GitHubToken(string AccessToken, DateTimeOffset? ExpiresAt = null, string RefreshToken = null);

public record GitHubUser(string Login, string Name, string AvatarUrl);

public record GitHubRepository(string Name, string FullName, string HtmlUrl, string DefaultBranch, bool Private, bool Archived);

/// <summary>A file of the site. The path is relative to the site's wwwroot folder, such as "images/me.png".</summary>
public record SiteFile(string Path, byte[] Content);

/// <summary><paramref name="HasChanges"/> is false when the repository already had these exact files.</summary>
public record PublishedCommit(string Sha, bool HasChanges);

public enum DeploymentState
{
    Waiting,
    Running,
    Succeeded
}

/// <summary><paramref name="Url"/> is the page on GitHub that shows the progress, or null before it has started.</summary>
public record Deployment(DeploymentState State, string Url);
