using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using CustomResume.Library.Application;

namespace CustomResume.Library.Infrastructure.GitHub;

/// <summary>https://docs.github.com/en/rest</summary>
public partial class GitHubService(HttpClient http, IGitHubAuthService auth, GitHubOptions options, TimeProvider time) : IGitHubService
{
    private const string _apiVersion = "2026-03-10";
    private static readonly TimeSpan _copyPoll = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan _copyLimit = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan _deployPoll = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan _deployStartLimit = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan _deployLimit = TimeSpan.FromMinutes(45);

    public Task<Result<GitHubUser>> GetUserAsync(CancellationToken cancellationToken = default) =>
        SendAsync<GitHubUser>(HttpMethod.Get, "user", null, cancellationToken);

    public async Task<Result<List<GitHubRepository>>> GetRepositoriesAsync(CancellationToken cancellationToken = default)
    {
        const int pageSize = 100;
        var repositories = new List<GitHubRepository>();
        for (var page = 1; ; page++)
        {
            var result = await SendAsync<List<GitHubRepository>>(HttpMethod.Get,
                $"user/repos?affiliation=owner&sort=pushed&per_page={pageSize}&page={page}", null, cancellationToken);
            if (result.IsNotSuccessful)
                return result;

            repositories.AddRange(result.Data.Where(repository => repository.Archived is false));
            if (result.Data.Count < pageSize)
                return Result<List<GitHubRepository>>.Successful(repositories);
        }
    }

    public async Task<Result<GitHubRepository>> CreateSiteAsync(string name, string description = null, bool isPrivate = false,
        CancellationToken cancellationToken = default)
    {
        // GitHub would quietly replace other characters, and the site's address would not be the one the user typed.
        if (name is null or "." or ".." || RepositoryName().IsMatch(name) is false)
            return Result<GitHubRepository>.NotSuccessful(
                ["Use up to 100 letters, digits, hyphens, underscores and periods for the name."], HttpStatusResult.BadRequest);

        var result = await SendAsync<GitHubRepository>(HttpMethod.Post,
            $"repos/{options.TemplateOwner}/{options.TemplateRepository}/generate",
            new { name, description = description ?? "", @private = isPrivate }, cancellationToken);
        if (result.HttpResult is HttpStatusResult.NotFound)
            return Result<GitHubRepository>.NotSuccessful(
                [$"{options.TemplateOwner}/{options.TemplateRepository} is not available as a template on GitHub."], HttpStatusResult.NotFound);
        if (result.IsNotSuccessful)
            return result;

        // GitHub answers before it has copied the files.
        var limit = time.GetUtcNow() + _copyLimit;
        while (true)
        {
            var head = await GetHeadAsync(result.Data, cancellationToken);
            if (head.IsSuccessful)
                return result;

            var isNotReady = head.HttpResult is HttpStatusResult.NotFound or HttpStatusResult.PreconditionFailed or HttpStatusResult.ServerError;
            if (isNotReady is false)
                return head.As<GitHubRepository>();
            if (time.GetUtcNow() >= limit)
                return Result<GitHubRepository>.NotSuccessful(
                    [$"{result.Data.FullName} was created, but GitHub is still copying the files. Publish to it in a few minutes."], HttpStatusResult.ServerError);

            await Task.Delay(_copyPoll, time, cancellationToken);
        }
    }

    public async Task<Result<PublishedCommit>> PublishAsync(GitHubRepository repository, IReadOnlyCollection<SiteFile> files,
        IReadOnlyCollection<string> deletedPaths = null, string message = "Update site content",
        CancellationToken cancellationToken = default)
    {
        var uploads = new Dictionary<string, byte[]>();
        foreach (var file in files)
        {
            if (TryGetRepositoryPath(file.Path, out var path) is false)
                return InvalidPath(file.Path);
            uploads[path] = file.Content;
        }

        var deletions = new HashSet<string>();
        foreach (var deleted in deletedPaths ?? [])
        {
            if (TryGetRepositoryPath(deleted, out var path) is false)
                return InvalidPath(deleted);
            if (uploads.ContainsKey(path) is false)
                deletions.Add(path);
        }

        // Someone can push between reading the branch and moving it. The commit is then made again on top of theirs.
        for (var attempt = 1; ; attempt++)
        {
            var (result, isOutdated) = await TryPublishAsync(repository, uploads, deletions, message, cancellationToken);
            if (isOutdated is false || attempt == 3)
                return result;
        }

        static Result<PublishedCommit> InvalidPath(string path) =>
            Result<PublishedCommit>.NotSuccessful([$"\"{path}\" is not a path inside the site."], HttpStatusResult.BadRequest);
    }

    private async Task<(Result<PublishedCommit> Result, bool IsOutdated)> TryPublishAsync(GitHubRepository repository,
        Dictionary<string, byte[]> uploads, HashSet<string> deletions, string message, CancellationToken cancellationToken)
    {
        var git = $"repos/{repository.FullName}/git";

        var head = await GetHeadAsync(repository, cancellationToken);
        if (head.IsNotSuccessful)
            return (head.As<PublishedCommit>(), false);

        var parent = await SendAsync<CommitResponse>(HttpMethod.Get, $"{git}/commits/{head.Data}", null, cancellationToken);
        if (parent.IsNotSuccessful)
            return (parent.As<PublishedCommit>(), false);

        var tree = await SendAsync<TreeResponse>(HttpMethod.Get, $"{git}/trees/{parent.Data.Tree.Sha}?recursive=1", null, cancellationToken);
        if (tree.IsNotSuccessful)
            return (tree.As<PublishedCommit>(), false);

        var existing = tree.Data.Tree.Where(entry => entry.Type == "blob").ToDictionary(entry => entry.Path, entry => entry.Sha);
        if (existing.ContainsKey(options.SiteFolder + options.SiteDataPath) is false)
            return (Result<PublishedCommit>.NotSuccessful(
                [$"{repository.FullName} is not a site made with this app, so nothing was changed in it."], HttpStatusResult.BadRequest), false);

        var changes = new List<object>();
        foreach (var (path, content) in uploads)
        {
            if (existing.GetValueOrDefault(path) == BlobSha(content))
                continue;

            var blob = await SendAsync<ShaResponse>(HttpMethod.Post, $"{git}/blobs",
                new { content = Convert.ToBase64String(content), encoding = "base64" }, cancellationToken);
            if (blob.IsNotSuccessful)
                return (blob.As<PublishedCommit>(), false);
            changes.Add(new { path, mode = "100644", type = "blob", sha = blob.Data.Sha });
        }

        // GitHub deletes a file whose sha is null, and refuses to delete one that does not exist.
        changes.AddRange(deletions.Where(existing.ContainsKey)
            .Select(path => new { path, mode = "100644", type = "blob", sha = (string)null }));

        // Only a repository that was just made from the template has a single commit.
        if (parent.Data.Parents is [])
            changes.AddRange(options.TemplateOnlyFiles.Where(existing.ContainsKey)
                .Select(path => new { path, mode = "100644", type = "blob", sha = (string)null }));

        if (changes.Count == 0)
            return (Result<PublishedCommit>.Successful(new PublishedCommit(head.Data, false)), false);

        var newTree = await SendAsync<ShaResponse>(HttpMethod.Post, $"{git}/trees",
            new { base_tree = parent.Data.Tree.Sha, tree = changes }, cancellationToken);
        if (newTree.IsNotSuccessful)
            return (newTree.As<PublishedCommit>(), false);

        var commit = await SendAsync<ShaResponse>(HttpMethod.Post, $"{git}/commits",
            new { message, tree = newTree.Data.Sha, parents = new[] { head.Data } }, cancellationToken);
        if (commit.IsNotSuccessful)
            return (commit.As<PublishedCommit>(), false);

        var update = await SendAsync<object>(HttpMethod.Patch, $"{git}/refs/heads/{Escape(repository.DefaultBranch)}",
            new { sha = commit.Data.Sha, force = false }, cancellationToken);
        if (update.IsSuccessful)
            return (Result<PublishedCommit>.Successful(new PublishedCommit(commit.Data.Sha, true)), false);

        // Also refused for other reasons, such as a rule that protects the branch. Those have not moved the branch.
        var newHead = await GetHeadAsync(repository, cancellationToken);
        return (update.As<PublishedCommit>(), newHead.IsSuccessful && newHead.Data != head.Data);
    }

    public async Task<Result<Deployment>> WaitForDeploymentAsync(GitHubRepository repository, PublishedCommit commit,
        IProgress<Deployment> progress = null, CancellationToken cancellationToken = default)
    {
        // Without changes there may be no deployment of this very commit, for example after an edit of the README on GitHub.
        var filter = commit.HasChanges ? $"head_sha={commit.Sha}" : $"branch={Uri.EscapeDataString(repository.DefaultBranch)}";
        var start = time.GetUtcNow();
        Deployment last = null;
        while (true)
        {
            var result = await SendAsync<RunsResponse>(HttpMethod.Get,
                $"repos/{repository.FullName}/actions/runs?{filter}&per_page=100", null, cancellationToken);
            if (result.IsNotSuccessful && result.HttpResult is not HttpStatusResult.ServerError)
                return result.As<Deployment>();

            // The newest comes first, so this is the latest try.
            var run = result.Data?.WorkflowRuns.FirstOrDefault(run => run.Path == options.DeployWorkflow);
            if (run is { Status: "completed" })
                return run.Conclusion == "success"
                    ? Result<Deployment>.Successful(new Deployment(DeploymentState.Succeeded, run.HtmlUrl))
                    : Result<Deployment>.NotSuccessful([run.Conclusion == "cancelled"
                        ? $"The deployment was cancelled, maybe because a newer one started: {run.HtmlUrl}"
                        : $"GitHub could not deploy the site. The details are at {run.HtmlUrl}"]);

            if (result.IsSuccessful)
            {
                var current = new Deployment(run is { Status: "in_progress" } ? DeploymentState.Running : DeploymentState.Waiting, run?.HtmlUrl);
                if (current != last)
                    progress?.Report(last = current);
            }

            var elapsed = time.GetUtcNow() - start;
            if (last?.Url is null && elapsed >= _deployStartLimit)
                return Result<Deployment>.NotSuccessful(
                    [$"GitHub has not started to deploy the site. Check that Actions are turned on at {repository.HtmlUrl}/actions"]);
            if (elapsed >= _deployLimit)
                return Result<Deployment>.NotSuccessful([$"The deployment takes unusually long. Follow it at {last?.Url}"]);

            await Task.Delay(_deployPoll, time, cancellationToken);
        }
    }

    public async Task<Result<string>> EnablePagesAsync(GitHubRepository repository, CancellationToken cancellationToken = default)
    {
        var path = $"repos/{repository.FullName}/pages";
        var body = new { build_type = "legacy", source = new { branch = options.PagesBranch, path = "/" } };

        var pages = await SendAsync<PagesResponse>(HttpMethod.Get, path, null, cancellationToken);
        if (pages.HttpResult is HttpStatusResult.NotFound)
            pages = await SendAsync<PagesResponse>(HttpMethod.Post, path, body, cancellationToken);
        else if (pages.IsSuccessful && (pages.Data.BuildType == "workflow" || pages.Data.Source?.Branch != options.PagesBranch || pages.Data.Source?.Path != "/"))
        {
            var update = await SendAsync<object>(HttpMethod.Put, path, body, cancellationToken);
            if (update.IsNotSuccessful)
                return update.As<string>();
        }

        return pages.IsSuccessful ? Result<string>.Successful(pages.Data.HtmlUrl) : pages.As<string>();
    }

    /// <summary>The newest commit of the default branch.</summary>
    private async Task<Result<string>> GetHeadAsync(GitHubRepository repository, CancellationToken cancellationToken)
    {
        var result = await SendAsync<RefResponse>(HttpMethod.Get,
            $"repos/{repository.FullName}/git/ref/heads/{Escape(repository.DefaultBranch)}", null, cancellationToken);
        return result.IsSuccessful ? Result<string>.Successful(result.Data.Object.Sha) : result.As<string>();
    }

    private async Task<Result<T>> SendAsync<T>(HttpMethod method, string path, object body, CancellationToken cancellationToken) where T : class
    {
        string rejectedToken = null;
        while (true)
        {
            var token = await auth.GetAccessTokenAsync(rejectedToken, cancellationToken);
            if (token.IsNotSuccessful)
                return token.As<T>();

            using var request = new HttpRequestMessage(method, new Uri(options.ApiAddress, path));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Data);
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            request.Headers.Add("X-GitHub-Api-Version", _apiVersion);
            if (body is not null)
                request.Content = JsonContent.Create(body, body.GetType(), options: GitHubHttp.Json);

            var result = await http.SendForResultAsync<T>(request, time, cancellationToken);
            if (result.HttpResult is not HttpStatusResult.Unauthorized || rejectedToken is not null)
                return result;

            // Renews the token once, or signs the user out if that is not possible.
            rejectedToken = token.Data;
        }
    }

    /// <summary>Keeps every change inside the site's folder, whatever the path says.</summary>
    private bool TryGetRepositoryPath(string sitePath, out string repositoryPath)
    {
        var parts = (sitePath ?? "").Replace('\\', '/').Split('/');
        repositoryPath = options.SiteFolder + string.Join('/', parts);
        return parts.All(part => string.IsNullOrWhiteSpace(part) is false && part is not ("." or ".."));
    }

    /// <summary>The name that git gives to a file with this content.</summary>
    private static string BlobSha(byte[] content) =>
        Convert.ToHexStringLower(SHA1.HashData([.. Encoding.ASCII.GetBytes($"blob {content.Length}\0"), .. content]));

    private static string Escape(string branch) => string.Join('/', branch.Split('/').Select(Uri.EscapeDataString));

    [GeneratedRegex(@"\A[A-Za-z0-9._-]{1,100}\z")]
    private static partial Regex RepositoryName();

    private record ShaResponse(string Sha);
    private record RefResponse(ShaResponse Object);
    private record CommitResponse(string Sha, ShaResponse Tree, List<ShaResponse> Parents);
    private record TreeResponse(List<TreeEntry> Tree);
    private record TreeEntry(string Path, string Type, string Sha);
    private record RunsResponse(List<Run> WorkflowRuns);
    private record Run(string Path, string Status, string Conclusion, string HtmlUrl);
    private record PagesResponse(string HtmlUrl, string BuildType, PagesSource Source);
    private record PagesSource(string Branch, string Path);
}
