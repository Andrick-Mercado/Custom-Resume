using CustomResume.Library.Application;
using CustomResume.Library.Domain;

namespace CustomResume.Library.Infrastructure.Drafts;

/// <summary>
/// The user's working copy of their site, kept on their computer. Every edit is saved at once and can be undone
/// until the app closes.
/// </summary>
public interface ISiteDraft
{
    /// <summary>Raised after an edit, undo or redo was saved. May arrive on any thread.</summary>
    event Action Changed;

    bool CanUndo { get; }
    bool CanRedo { get; }

    /// <summary>Returns a copy, so changing it does not change the draft. Use <see cref="UpdateAsync"/> for that.</summary>
    Task<WebsiteDatabaseData> GetAsync();

    /// <summary>
    /// Applies one edit and saves it, as one undo step. Unfinished content is saved too, because
    /// <see cref="GetProblemsAsync"/> reports it before publishing.
    /// </summary>
    Task<Result<bool>> UpdateAsync(Action<WebsiteDatabaseData> edit);

    /// <summary>Does nothing, successfully, when there is nothing to undo.</summary>
    Task<Result<bool>> UndoAsync();

    /// <summary>Does nothing, successfully, when there is nothing to redo.</summary>
    Task<Result<bool>> RedoAsync();

    /// <summary>What the user has to fix before the site can be published. Empty when it is ready.</summary>
    Task<IReadOnlyList<string>> GetProblemsAsync();

    /// <summary>
    /// Saves a picture and returns its path on the site, such as <c>images/me-1a2b3c4d.png</c>. The picture shows
    /// once an edit puts that path in the site data.
    /// </summary>
    Task<Result<string>> AddImageAsync(string fileName, Stream content);

    /// <summary>
    /// Puts a published site in the place of the draft. The old content is gone, and so are the undo steps, so that undo
    /// cannot mix two sites. A picture that the user put in the site by hand gets a name of the app's own.
    /// </summary>
    /// <param name="websiteData">The content of <c>websiteData.json</c>.</param>
    /// <param name="loadPicture">Gives the picture at a path on the site, or null when the site has none there.</param>
    Task<Result<bool>> OpenAsync(string websiteData, Func<string, Task<Result<byte[]>>> loadPicture);

    /// <summary>The site data and the added pictures it uses, as they should be published.</summary>
    Task<DraftFiles> GetFilesAsync();
}

/// <param name="WebsiteData">The content of <c>websiteData.json</c>.</param>
/// <param name="Images">Pictures by their path on the site. Pictures that ship with the site are not included.</param>
public record DraftFiles(string WebsiteData, IReadOnlyDictionary<string, byte[]> Images);
