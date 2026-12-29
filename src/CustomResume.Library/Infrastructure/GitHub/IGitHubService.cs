using CustomResume.Library.Application;

namespace CustomResume.Library.Infrastructure.GitHub;

/// <summary>
/// Puts the user's site on GitHub. The steps for a new site are <see cref="CreateSiteAsync"/>, <see cref="PublishAsync"/>,
/// <see cref="WaitForDeploymentAsync"/> and <see cref="EnablePagesAsync"/>, in this order.
/// A result of <see cref="HttpStatusResult.Unauthorized"/> means that the user has to sign in again.
/// </summary>
public interface IGitHubService
{
    Task<Result<GitHubUser>> GetUserAsync(CancellationToken cancellationToken = default);

    /// <summary>The repositories that the user owns, the most recently changed first. Not all of them are sites.</summary>
    Task<Result<List<GitHubRepository>>> GetRepositoriesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates a repository from the template and waits until its files are there. GitHub's free plan shows only the
    /// sites of public repositories.
    /// </summary>
    Task<Result<GitHubRepository>> CreateSiteAsync(string name, string description = null, bool isPrivate = false,
        CancellationToken cancellationToken = default);

    /// <summary>Saves all files in one commit. Files that are not listed stay as they are.</summary>
    /// <param name="repository">A repository made by <see cref="CreateSiteAsync"/>. Any other is refused.</param>
    /// <param name="files">The files to add or replace.</param>
    /// <param name="deletedPaths">The files to remove, as paths relative to the site's wwwroot folder.</param>
    /// <param name="expectedDataSha">
    /// The version of the site data that may be replaced. If the repository has another one, the result is
    /// <see cref="HttpStatusResult.Conflict"/> and nothing changes. Null replaces any version.
    /// </param>
    /// <param name="message">The commit message.</param>
    /// <param name="cancellationToken">Stops the upload. The repository changes only in the last step.</param>
    Task<Result<PublishedCommit>> PublishAsync(GitHubRepository repository, IReadOnlyCollection<SiteFile> files,
        IReadOnlyCollection<string> deletedPaths = null, string expectedDataSha = null, string message = "Update site content",
        CancellationToken cancellationToken = default);

    /// <summary>Reads the site data and the list of files. Refuses a repository that is not a site.</summary>
    Task<Result<PublishedSite>> GetSiteAsync(GitHubRepository repository, CancellationToken cancellationToken = default);

    /// <summary>Reads a file by the name that <see cref="PublishedSite.Files"/> gives.</summary>
    Task<Result<byte[]>> GetFileAsync(GitHubRepository repository, string sha, CancellationToken cancellationToken = default);

    /// <summary>
    /// Compares the site's code with the newest template. The user's content is left out, and so are files that only the
    /// user changed.
    /// </summary>
    Task<Result<CodeUpdate>> FindCodeUpdateAsync(GitHubRepository repository, CancellationToken cancellationToken = default);

    /// <summary>
    /// Applies the update in one commit. The result is <see cref="HttpStatusResult.Conflict"/> when the repository has
    /// changed since <see cref="FindCodeUpdateAsync"/>.
    /// </summary>
    Task<Result<PublishedCommit>> UpdateCodeAsync(GitHubRepository repository, CodeUpdate update, CancellationToken cancellationToken = default);

    /// <summary>
    /// Waits until GitHub has built and tested the site of this commit, which takes some minutes. For a commit without
    /// changes, that is the newest deployment.
    /// </summary>
    Task<Result<Deployment>> WaitForDeploymentAsync(GitHubRepository repository, PublishedCommit commit,
        IProgress<Deployment> progress = null, CancellationToken cancellationToken = default);

    /// <summary>Makes the deployed site public and gives its address. Does nothing if it already is.</summary>
    Task<Result<string>> EnablePagesAsync(GitHubRepository repository, CancellationToken cancellationToken = default);
}
