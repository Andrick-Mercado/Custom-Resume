using System.IO.Enumeration;
using System.Text;
using System.Text.RegularExpressions;
using CustomResume.Library.Application;

namespace CustomResume.Library.Infrastructure.GitHub;

/// <summary>
/// Updates of a site's code. GitHub keeps no link between a repository and its template, so the template's version at the
/// last update is written in the commit message. Before the first update it is the repository's first commit, which is a
/// copy of the template.
/// </summary>
public partial class GitHubService
{
    private const string TemplateCommitNote = "Template-Commit: ";
    private const string WorkflowFolder = ".github/workflows/";

    public async Task<Result<CodeUpdate>> FindCodeUpdateAsync(GitHubRepository repository, CancellationToken cancellationToken = default)
    {
        var site = await ReadSiteBranchAsync(repository, cancellationToken);
        if (site.IsNotSuccessful)
            return site.As<CodeUpdate>();

        var template = await ReadBranchAsync(TemplateName, options.TemplateBranch, cancellationToken);
        if (template.IsNotSuccessful)
            return template.As<CodeUpdate>();

        if (string.Equals(repository.FullName, TemplateName, StringComparison.OrdinalIgnoreCase))
            return UpToDate();

        var old = await ReadUsedTemplateAsync(repository, site.Data.Commit, cancellationToken);
        if (old.IsNotSuccessful)
            return old.As<CodeUpdate>();

        // A file that GitHub left out would look deleted.
        if (site.Data.IsTruncated || template.Data.IsTruncated || old.Data.IsTruncated)
            return Result<CodeUpdate>.NotSuccessful([$"{repository.FullName} has too many files to update."], HttpStatusResult.BadRequest);

        var changes = new List<CodeChange>();
        var replaced = new List<string>();
        foreach (var path in template.Data.Files.Keys.Union(old.Data.Files.Keys).Order(StringComparer.Ordinal))
        {
            var before = old.Data.Files.GetValueOrDefault(path);
            var after = template.Data.Files.GetValueOrDefault(path);
            var current = site.Data.Files.GetValueOrDefault(path);
            if (IsSame(before, after) || IsSame(current, after) || IsUserContent(path, before, current))
                continue;

            if (IsSame(before, current) is false)
            {
                // The site works with any documentation, so the user's own stays.
                if (path.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
                    continue;
                replaced.Add(path);
            }

            changes.Add(new(path, after?.Mode ?? NormalFile, after?.Sha));
        }

        return changes.All(change => IsNotDeployed(change.Path))
            ? UpToDate()
            : Result<CodeUpdate>.Successful(new(template.Data.Commit, site.Data.Commit, changes, replaced));

        Result<CodeUpdate> UpToDate() => Result<CodeUpdate>.Successful(new(template.Data.Commit, site.Data.Commit, [], []));
    }

    public async Task<Result<PublishedCommit>> UpdateCodeAsync(GitHubRepository repository, CodeUpdate update, CancellationToken cancellationToken = default)
    {
        if (update.Changes.Count == 0)
            return Result<PublishedCommit>.Successful(new(update.SiteCommit, false));

        var branch = await ReadSiteBranchAsync(repository, cancellationToken);
        if (branch.IsNotSuccessful)
            return branch.As<PublishedCommit>();
        if (branch.Data.Commit != update.SiteCommit)
            return Outdated();

        var changes = new List<object>();
        foreach (var change in update.Changes)
        {
            if (change.Sha is null)
            {
                changes.Add(Deletion(change.Path));
                continue;
            }

            var content = await ReadBlobAsync(TemplateName, change.Sha, cancellationToken);
            if (content.IsNotSuccessful)
                return content.As<PublishedCommit>();

            // Text goes along in one request, because GitHub limits how many files an app may create in a minute.
            if (TryGetText(content.Data, out var text))
            {
                changes.Add(new { path = change.Path, mode = change.Mode, type = "blob", content = text });
                continue;
            }

            var blob = await CreateBlobAsync(repository, content.Data, cancellationToken);
            if (blob.IsNotSuccessful)
                return blob.As<PublishedCommit>();
            changes.Add(new { path = change.Path, mode = change.Mode, type = "blob", sha = blob.Data });
        }

        var (result, isOutdated) = await CommitAsync(repository, branch.Data, changes,
            $"Update site code\n\n{TemplateCommitNote}{update.TemplateCommit}", cancellationToken);
        if (isOutdated)
            return Outdated();

        // GitHub does not say it in the same way for every request.
        if (result.HttpResult is HttpStatusResult.NotFound or HttpStatusResult.BadRequest
            && update.Changes.Any(change => change.Path.StartsWith(WorkflowFolder, StringComparison.Ordinal)))
            return Result<PublishedCommit>.NotSuccessful(
                [.. result.Errors, "This update needs GitHub's permission to change workflows. If you signed in with an older version of the app, sign out, sign in again and try once more."],
                result.HttpResult);
        return result;

        Result<PublishedCommit> Outdated() => Result<PublishedCommit>.NotSuccessful(
            [$"{repository.FullName} has changed in the meantime, so nothing was updated. Look for the update again."], HttpStatusResult.Conflict);
    }

    private string TemplateName => $"{options.TemplateOwner}/{options.TemplateRepository}";

    /// <summary>The files as the template had them when the site was made or last updated.</summary>
    private async Task<Result<Branch>> ReadUsedTemplateAsync(GitHubRepository repository, string head, CancellationToken cancellationToken)
    {
        const int pageSize = 100;
        var oldest = head;
        for (var page = 1; ; page++)
        {
            var history = await SendAsync<List<HistoryEntry>>(HttpMethod.Get,
                $"repos/{repository.FullName}/commits?sha={head}&per_page={pageSize}&page={page}", null, cancellationToken);
            if (history.IsNotSuccessful)
                return history.As<Branch>();

            var note = history.Data.Select(entry => TemplateCommit().Match(entry.Commit.Message)).FirstOrDefault(match => match.Success);
            if (note is not null)
                return await ReadCommitAsync(TemplateName, note.Groups[1].Value, cancellationToken);

            oldest = history.Data.LastOrDefault()?.Sha ?? oldest;
            if (history.Data.Count < pageSize)
                return await ReadCommitAsync(repository.FullName, oldest, cancellationToken);
        }
    }

    private bool IsUserContent(string path, TreeEntry before, TreeEntry current)
    {
        // Whether a site has the files that only the template needs is up to the user.
        if (path == options.SiteFolder + options.SiteDataPath || options.TemplateOnlyFiles.Contains(path))
            return true;

        // A picture that is new in the template cannot be the user's.
        return path.StartsWith(options.SiteFolder + options.PicturesFolder, StringComparison.Ordinal) && (before is not null || current is not null);
    }

    private bool IsNotDeployed(string path) =>
        options.NotDeployed.Any(pattern => FileSystemName.MatchesSimpleExpression(pattern.Replace("**", "*"), path, ignoreCase: false));

    private static bool IsSame(TreeEntry one, TreeEntry other) => one?.Sha == other?.Sha && one?.Mode == other?.Mode;

    /// <summary>False when the bytes would not come back exactly the same.</summary>
    private static bool TryGetText(byte[] content, out string text)
    {
        text = null;
        if (content.AsSpan().StartsWith(Encoding.UTF8.Preamble) || content.Contains((byte)0))
            return false;

        try
        {
            text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(content);
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }

    [GeneratedRegex($"^{TemplateCommitNote}([0-9a-f]{{40}})\\r?$", RegexOptions.Multiline)]
    private static partial Regex TemplateCommit();
}
