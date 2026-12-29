using System.Text;
using System.Text.Json;
using CustomResume.Library.Application;
using CustomResume.Library.Domain;
using CustomResume.Library.Infrastructure.Drafts;
using CustomResume.Library.Infrastructure.Extensions;
using Microsoft.Extensions.Logging;

namespace CustomResume.Library.Infrastructure.GitHub;

public enum PublishStep
{
    None,
    Creating,
    Uploading,
    Deploying,
    TurningOnPages,
    Done
}

/// <summary>
/// Puts the draft on GitHub, one step after the other, brings a published site back into the editor, updates its code,
/// and holds what the publish screen shows. Publishing takes some minutes, so it goes on while the screen is closed.
/// </summary>
/// <param name="folder">Where the app remembers which repository the site is in.</param>
public class SitePublisher(string folder, ISiteDraft draft, IGitHubAuthService auth, IGitHubService gitHub, GitHubOptions options, ILogger<SitePublisher> logger)
{
    private readonly string _recordFile = Path.Combine(folder, "published.json");
    private CancellationTokenSource _cancellation;
    private int _isBusy;

    /// <summary>Raised after anything below has changed. May arrive on any thread.</summary>
    public event Action Changed;

    public bool IsBusy => _isBusy == 1;

    /// <summary>False until it is known whether the user is signed in.</summary>
    public bool IsLoaded { get; private set; }

    /// <summary>Null when nobody is signed in, or when GitHub could not be asked.</summary>
    public GitHubUser User { get; private set; }

    /// <summary>Set while the app waits for the user to type this code on GitHub.</summary>
    public GitHubSignInCode SignInCode { get; private set; }

    public IReadOnlyList<GitHubRepository> Repositories { get; private set; } = [];

    /// <summary>The repository to publish to, or null to make a new one.</summary>
    public GitHubRepository Target { get; private set; }

    /// <summary>How far the last publish came. It stays at the step that failed.</summary>
    public PublishStep Step { get; private set; }

    /// <summary>True when the last publish had to make a repository first.</summary>
    public bool IsNewSite { get; private set; }

    /// <summary>The page on GitHub that shows the progress of the deployment, once there is one.</summary>
    public string DeploymentUrl { get; private set; }

    /// <summary>The address of the site, once it is published.</summary>
    public string SiteUrl { get; private set; }

    public IReadOnlyList<string> Errors { get; private set; } = [];

    /// <summary>True when the last publish stopped, because the target has content that this app did not put there.</summary>
    public bool WouldReplaceSite { get; private set; }

    /// <summary>True when opening the target stopped, because the draft has edits that are not published.</summary>
    public bool WouldReplaceDraft { get; private set; }

    /// <summary>The name of the site that was just opened in the editor.</summary>
    public string OpenedSite { get; private set; }

    /// <summary>What a newer template would change in the target, once <see cref="FindUpdateAsync"/> has looked.</summary>
    public CodeUpdate Update { get; private set; }

    /// <summary>True when <see cref="Step"/> is about an update of the site's code.</summary>
    public bool IsCodeUpdate { get; private set; }

    /// <summary>Finds out who is signed in. Does nothing when that is already known.</summary>
    public Task LoadAsync() => User is not null ? Task.CompletedTask : RunAsync(async cancellationToken =>
    {
        if (await auth.IsSignedInAsync(cancellationToken)) await LoadAccountAsync(cancellationToken);
    });

    public Task SignInAsync() => RunAsync(async cancellationToken =>
    {
        try
        {
            var code = await auth.StartSignInAsync(cancellationToken);
            if (Failed(code)) return;

            SignInCode = code.Data;
            Changed?.Invoke();
            if (Failed(await auth.WaitForSignInAsync(code.Data, cancellationToken))) return;
        }
        finally
        {
            SignInCode = null;
        }

        await LoadAccountAsync(cancellationToken);
    });

    public Task SignOutAsync() => RunAsync(async cancellationToken =>
    {
        await auth.SignOutAsync(cancellationToken);
        Forget();
    });

    /// <summary>Stops waiting for the sign-in or the deployment. GitHub finishes a deployment on its own.</summary>
    public void Cancel()
    {
        if (SignInCode is not null || Step is PublishStep.Deploying) _cancellation?.Cancel();
    }

    /// <summary>Chooses the repository to publish to. Null is for a new one.</summary>
    public void Select(GitHubRepository repository)
    {
        if (IsBusy) return;
        Target = repository;
        Step = PublishStep.None;
        Errors = [];
        ClearAnswers();
        Changed?.Invoke();
    }

    /// <summary>Publishes the draft to <see cref="Target"/>.</summary>
    /// <param name="newName">The name of the repository to make when there is no target.</param>
    /// <param name="replaceSite">Whether to replace content that this app did not put there.</param>
    public Task PublishAsync(string newName = null, bool replaceSite = false) => RunAsync(async cancellationToken =>
    {
        Step = PublishStep.None;
        IsCodeUpdate = false;
        DeploymentUrl = SiteUrl = null;

        var problems = await draft.GetProblemsAsync();
        if (problems.Count > 0)
        {
            Errors = problems;
            return;
        }

        IsNewSite = Target is null;
        if (Target is null)
        {
            ShowStep(PublishStep.Creating);
            var created = await gitHub.CreateSiteAsync(newName, cancellationToken: cancellationToken);
            if (Failed(created))
            {
                // GitHub may have made it and only be slow to fill it. Trying again must not ask for the same name.
                if (created.HttpResult is HttpStatusResult.ServerError) await FindCreatedAsync(newName, cancellationToken);
                return;
            }

            Target = created.Data;
            Repositories = [Target, .. Repositories];
            // Remembered before the upload, so that a retry after a restart does not make a second one.
            await SaveRecordAsync(new(Target.FullName, []));
        }

        ShowStep(PublishStep.Uploading);
        var files = await draft.GetFilesAsync();
        var record = await ReadRecordAsync();
        var isKnown = record?.Repository == Target.FullName;
        var oldPictures = isKnown ? record.Pictures : [];
        // A repository that the app has made and not yet filled still has the template's content, which nobody misses.
        var expected = replaceSite ? null : isKnown ? record.Content : "unknown";
        var websiteData = Encoding.UTF8.GetBytes(files.WebsiteData);
        var commit = await gitHub.PublishAsync(Target,
            [new(options.SiteDataPath, websiteData), .. files.Images.Select(image => new SiteFile(image.Key, image.Value))],
            oldPictures.Except(files.Images.Keys).ToList(), expected, cancellationToken: cancellationToken);
        if (commit.HttpResult is HttpStatusResult.Conflict)
        {
            Step = PublishStep.None;
            WouldReplaceSite = true;
            return;
        }

        if (Failed(commit)) return;
        var content = GitHubService.BlobSha(websiteData);
        await SaveRecordAsync(new(Target.FullName, [.. files.Images.Keys], content, content));

        await DeployAsync(commit.Data, cancellationToken);
    });

    /// <summary>Puts the content of <see cref="Target"/> in the place of the draft.</summary>
    /// <param name="replaceDraft">Whether to lose edits that are not published.</param>
    public Task OpenAsync(bool replaceDraft = false) => RunAsync(async cancellationToken =>
    {
        Step = PublishStep.None;
        var record = await ReadRecordAsync();
        if (replaceDraft is false && await HasUnpublishedEditsAsync(record))
        {
            WouldReplaceDraft = true;
            return;
        }

        var site = await gitHub.GetSiteAsync(Target, cancellationToken);
        if (Failed(site)) return;

        // If the app stops halfway, it must not take the draft for the site that it published before.
        if (File.Exists(_recordFile)) File.Delete(_recordFile);
        var pictures = new List<string>();
        var opened = await draft.OpenAsync(site.Data.WebsiteData, async path =>
        {
            if (site.Data.Files.TryGetValue(path, out var sha) is false) return Result<byte[]>.Successful(null);
            var picture = await gitHub.GetFileAsync(Target, sha, cancellationToken);
            // The app removes its own pictures when they are no longer used, and never the user's.
            if (picture.IsSuccessful && SiteDraft.IsAddedByApp(path, picture.Data)) pictures.Add(path);
            return picture;
        });
        if (Failed(opened))
        {
            if (record is not null) await SaveRecordAsync(record);
            return;
        }

        await SaveRecordAsync(new(Target.FullName, pictures, site.Data.DataSha, await GetDraftShaAsync()));
        OpenedSite = Target.FullName;
    });

    /// <summary>Compares the code of <see cref="Target"/> with the newest template.</summary>
    public Task FindUpdateAsync() => RunAsync(async cancellationToken =>
    {
        Step = PublishStep.None;
        var update = await gitHub.FindCodeUpdateAsync(Target, cancellationToken);
        if (Failed(update)) return;
        Update = update.Data;
    });

    /// <summary>Applies an update that <see cref="FindUpdateAsync"/> has found. The site's content stays as it is.</summary>
    public Task UpdateCodeAsync(CodeUpdate update) => RunAsync(async cancellationToken =>
    {
        IsNewSite = false;
        IsCodeUpdate = true;
        DeploymentUrl = SiteUrl = null;
        ShowStep(PublishStep.Uploading);
        var commit = await gitHub.UpdateCodeAsync(Target, update, cancellationToken);
        if (Failed(commit)) return;

        await DeployAsync(commit.Data, cancellationToken);
    });

    private async Task DeployAsync(PublishedCommit commit, CancellationToken cancellationToken)
    {
        ShowStep(PublishStep.Deploying);
        var deployment = await gitHub.WaitForDeploymentAsync(Target, commit, new DeploymentProgress(this), cancellationToken);
        if (Failed(deployment)) return;
        DeploymentUrl = deployment.Data.Url;

        ShowStep(PublishStep.TurningOnPages);
        var pages = await gitHub.EnablePagesAsync(Target, cancellationToken);
        if (Failed(pages)) return;

        SiteUrl = pages.Data;
        ShowStep(PublishStep.Done);
    }

    private async Task<bool> HasUnpublishedEditsAsync(PublishRecord record)
    {
        var current = await GetDraftShaAsync();
        return current != record?.Draft && current != ShaOf(DefaultSite.Create());
    }

    private async Task<string> GetDraftShaAsync() => ShaOf(await draft.GetAsync());

    private static string ShaOf(WebsiteDatabaseData data) => GitHubService.BlobSha(Encoding.UTF8.GetBytes(data.Serialize()));

    private async Task LoadAccountAsync(CancellationToken cancellationToken)
    {
        var user = await gitHub.GetUserAsync(cancellationToken);
        if (Failed(user)) return;
        var repositories = await gitHub.GetRepositoriesAsync(cancellationToken);
        if (Failed(repositories)) return;

        // A repository that was deleted, or that belongs to another account, is not in the list.
        var record = await ReadRecordAsync();
        Repositories = repositories.Data;
        Target = Repositories.FirstOrDefault(repository => repository.FullName == record?.Repository);
        User = user.Data;
    }

    private async Task FindCreatedAsync(string name, CancellationToken cancellationToken)
    {
        // One that was there before is the user's own, and must not be chosen for them.
        var before = Repositories.Select(repository => repository.FullName).ToHashSet();
        var repositories = await gitHub.GetRepositoriesAsync(cancellationToken);
        if (repositories.IsNotSuccessful) return;

        Repositories = repositories.Data;
        Target = Repositories.FirstOrDefault(repository =>
            before.Contains(repository.FullName) is false && string.Equals(repository.Name, name, StringComparison.OrdinalIgnoreCase));
        if (Target is not null) await SaveRecordAsync(new(Target.FullName, []));
    }

    /// <summary>Runs one action at a time, away from the screen's thread, and keeps what went wrong for the user.</summary>
    private async Task RunAsync(Func<CancellationToken, Task> action)
    {
        if (Interlocked.Exchange(ref _isBusy, 1) == 1) return;

        var cancellation = _cancellation = new CancellationTokenSource();
        Errors = [];
        ClearAnswers();
        Changed?.Invoke();
        try
        {
            await Task.Run(() => action(cancellation.Token));
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            Step = PublishStep.None;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Publishing stopped");
            Errors = [$"Something went wrong. {ex.Message}"];
        }
        finally
        {
            _cancellation = null;
            IsLoaded = true;
            _isBusy = 0;
            Changed?.Invoke();
        }
    }

    private bool Failed<T>(Result<T> result)
    {
        if (result.IsSuccessful) return false;
        // The sign-in has ended, so the screen has to offer it again.
        if (result.HttpResult is HttpStatusResult.Unauthorized) Forget();
        Errors = result.Errors;
        return true;
    }

    /// <summary>What an earlier action found out may no longer be true after the next one.</summary>
    private void ClearAnswers()
    {
        WouldReplaceSite = WouldReplaceDraft = false;
        OpenedSite = null;
        Update = null;
    }

    private void Forget()
    {
        ClearAnswers();
        User = null;
        Repositories = [];
        Target = null;
        Step = PublishStep.None;
        DeploymentUrl = SiteUrl = null;
    }

    private void ShowStep(PublishStep step)
    {
        Step = step;
        Changed?.Invoke();
    }

    private async Task<PublishRecord> ReadRecordAsync()
    {
        try
        {
            return File.Exists(_recordFile) ? JsonSerializer.Deserialize<PublishRecord>(await File.ReadAllTextAsync(_recordFile)) : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "The last publish is not known");
            return null;
        }
    }

    private async Task SaveRecordAsync(PublishRecord record)
    {
        try
        {
            Directory.CreateDirectory(folder);
            await File.WriteAllTextAsync(_recordFile, JsonSerializer.Serialize(record));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Publishing still works. The user has to choose the repository again next time.
            logger.LogWarning(ex, "The publish could not be remembered");
        }
    }

    /// <param name="Repository">The full name, such as "me/my-site".</param>
    /// <param name="Pictures">The pictures that the app added, so that it can remove the ones that are no longer used.</param>
    /// <param name="Content">The version of the site data that the app published or opened last. Null before the first publish.</param>
    /// <param name="Draft">The version of the draft at that time. Not always the same, because the app writes the file in its own way.</param>
    private record PublishRecord(string Repository, List<string> Pictures, string Content = null, string Draft = null);

    private class DeploymentProgress(SitePublisher publisher) : IProgress<Deployment>
    {
        public void Report(Deployment value)
        {
            publisher.DeploymentUrl = value.Url;
            publisher.Changed?.Invoke();
        }
    }
}
