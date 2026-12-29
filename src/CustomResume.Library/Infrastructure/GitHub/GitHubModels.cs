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

/// <summary>What is on GitHub now.</summary>
/// <param name="DataSha">Git's name for this version of the site data.</param>
/// <param name="WebsiteData">The content of <c>websiteData.json</c>.</param>
/// <param name="Files">Git's names for the site's files, by their path relative to the wwwroot folder.</param>
public record PublishedSite(string DataSha, string WebsiteData, IReadOnlyDictionary<string, string> Files);

/// <summary>What it takes to bring the code of a site to the newest template.</summary>
/// <param name="TemplateCommit">The version of the template that the site will have.</param>
/// <param name="SiteCommit">The version of the site that was looked at. The update applies only to this one.</param>
/// <param name="Changes">Empty when the site is up to date.</param>
/// <param name="Replaced">The files that the user changed too. The update replaces them with the template's.</param>
public record CodeUpdate(string TemplateCommit, string SiteCommit, IReadOnlyList<CodeChange> Changes, IReadOnlyList<string> Replaced);

/// <summary>A file of the repository to take from the template, or to delete when <paramref name="Sha"/> is null.</summary>
public record CodeChange(string Path, string Mode, string Sha);

public enum DeploymentState
{
    Waiting,
    Running,
    Succeeded
}

/// <summary><paramref name="Url"/> is the page on GitHub that shows the progress, or null before it has started.</summary>
public record Deployment(DeploymentState State, string Url);
