using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CustomResume.Library.Application;
using CustomResume.Library.Domain;
using CustomResume.Library.Infrastructure.Extensions;
using Microsoft.Extensions.Logging;

namespace CustomResume.Library.Infrastructure.Drafts;

/// <summary>Keeps the draft in a folder: <c>websiteData.json</c>, and the added pictures in <c>images</c>.</summary>
public partial class SiteDraft : ISiteDraft
{
    public const string ImagesFolder = "images";
    public const int MaxImageBytes = 5 * 1024 * 1024;
    private const int MaxUndoSteps = 100;

    private static readonly byte[] PngStart = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] JpegStart = [0xFF, 0xD8, 0xFF];

    private readonly string _folder;
    private readonly string _dataFile;
    private readonly ILogger<SiteDraft> _logger;
    private readonly SemaphoreSlim _lock = new(1, 1);

    // States are kept as JSON, so nobody holding an older copy can change them. The newest is last.
    private readonly List<string> _undo = [];
    private readonly List<string> _redo = [];
    private string _current;

    public SiteDraft(string folder, ILogger<SiteDraft> logger)
    {
        _folder = folder;
        _dataFile = Path.Combine(folder, "websiteData.json");
        _logger = logger;
    }

    public event Action Changed;

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    public async Task<WebsiteDatabaseData> GetAsync() => Parse(await GetJsonAsync());

    public async Task<IReadOnlyList<string>> GetProblemsAsync() => SiteValidator.GetProblems(await GetAsync());

    public Task<Result<bool>> UpdateAsync(Action<WebsiteDatabaseData> edit) => ChangeAsync(() =>
    {
        var data = Parse(_current);
        edit(data);
        FillGaps(data);
        return data.Serialize();
    }, previous =>
    {
        _undo.Add(previous);
        if (_undo.Count > MaxUndoSteps) _undo.RemoveAt(0);
        _redo.Clear();
    });

    public async Task<Result<bool>> OpenAsync(string websiteData, Func<string, Task<Result<byte[]>>> loadPicture)
    {
        WebsiteDatabaseData data;
        try
        {
            data = Parse(websiteData);
        }
        catch (JsonException ex)
        {
            _logger.LogError(ex, "The published site could not be read");
            return Result<bool>.NotSuccessful(["The app cannot read the content of this site. It may come from a newer version of the app, so try the latest one."]);
        }

        var names = new Dictionary<string, string>();
        foreach (var path in UsedPictures(data))
        {
            var picture = await loadPicture(path);
            if (picture.IsNotSuccessful) return picture.As<bool>();
            if (picture.Data is null) continue;

            var saved = await SavePictureAsync(path, picture.Data);
            // Not a picture, or too large for the app. The site keeps it, and only the preview goes without.
            if (saved.IsNotSuccessful) _logger.LogWarning("{Path} is not shown: {Errors}", path, string.Join(" ", saved.Errors));
            else names[path] = saved.Data;
        }

        data.WebsiteData.MainPage.ImageRoute = NameOf(data.WebsiteData.MainPage.ImageRoute);
        foreach (var card in data.WebsiteData.OtherPages.SelectMany(page => page.Cards)) card.ImageUrl = NameOf(card.ImageUrl);

        return await ChangeAsync(data.Serialize, _ =>
        {
            _undo.Clear();
            _redo.Clear();
        });

        string NameOf(string path) => path is null ? null : names.GetValueOrDefault(path, path);
    }

    private async Task<Result<string>> SavePictureAsync(string path, byte[] content)
    {
        if (IsAddedByApp(path, content) is false) return await AddImageAsync(path, new MemoryStream(content));

        try
        {
            var file = Path.Combine(_folder, path);
            if (File.Exists(file) is false) await WriteAsync(file, content);
            return Result<string>.Successful(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Result<string>.NotSuccessful([ex.Message]);
        }
    }

    /// <summary>True for a name that <see cref="AddImageAsync"/> gives to this content.</summary>
    public static bool IsAddedByApp(string path, byte[] content) =>
        AddedImage().IsMatch(path) && Path.GetFileNameWithoutExtension(path).EndsWith("-" + HashOf(content), StringComparison.Ordinal);

    private static string HashOf(ReadOnlySpan<byte> image) => Convert.ToHexStringLower(SHA256.HashData(image))[..8];

    private static IEnumerable<string> UsedPictures(WebsiteDatabaseData data) =>
        data.WebsiteData.OtherPages.SelectMany(page => page.Cards).Select(card => card.ImageUrl)
            .Append(data.WebsiteData.MainPage.ImageRoute)
            .Where(path => path is not null && AddedImage().IsMatch(path))
            .Distinct();

    public Task<Result<bool>> UndoAsync() => StepAsync(_undo, _redo);

    public Task<Result<bool>> RedoAsync() => StepAsync(_redo, _undo);

    private Task<Result<bool>> StepAsync(List<string> from, List<string> to) => ChangeAsync(
        () => from.Count > 0 ? from[^1] : _current,
        previous =>
        {
            from.RemoveAt(from.Count - 1);
            to.Add(previous);
        });

    /// <summary>Saves the next state, and only then makes it current, so the draft always matches the file.</summary>
    private async Task<Result<bool>> ChangeAsync(Func<string> next, Action<string> remember)
    {
        await _lock.WaitAsync();
        try
        {
            await LoadAsync();
            var json = next();
            if (json == _current) return Result<bool>.Successful(true);

            await WriteAsync(_dataFile, Encoding.UTF8.GetBytes(json));
            remember(_current);
            _current = json;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "Could not save the draft");
            return Result<bool>.NotSuccessful([$"The change could not be saved. {ex.Message}"]);
        }
        finally
        {
            _lock.Release();
        }

        Changed?.Invoke();
        return Result<bool>.Successful(true);
    }

    public async Task<Result<string>> AddImageAsync(string fileName, Stream content)
    {
        // One byte over the limit is enough to know that the file is too large.
        var bytes = new byte[MaxImageBytes + 1];
        var length = await content.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false);
        if (length > MaxImageBytes)
            return Result<string>.NotSuccessful([$"The image is too large. The limit is {MaxImageBytes / 1024 / 1024} MB."]);

        var image = bytes.AsMemory(0, length);
        var extension = image.Span.StartsWith(PngStart) ? ".png" : image.Span.StartsWith(JpegStart) ? ".jpg" : null;
        if (extension is null)
            return Result<string>.NotSuccessful(["The file is not a PNG or JPG image."]);

        // The name depends on the content, so a picture is never overwritten and undo always finds the old one.
        var name = NotAllowedInName().Replace(Path.GetFileNameWithoutExtension(fileName).ToLowerInvariant(), "-").Trim('-');
        if (name.Length > 40) name = name[..40].TrimEnd('-');
        if (name.Length == 0) name = "image";
        var path = $"{ImagesFolder}/{name}-{HashOf(image.Span)}{extension}";

        try
        {
            // The app keeps a picture open while it shows it, so one that is already there cannot be written again.
            var file = Path.Combine(_folder, path);
            if (File.Exists(file) is false) await WriteAsync(file, image);
            return Result<string>.Successful(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "Could not save an image");
            return Result<string>.NotSuccessful([$"The image could not be saved. {ex.Message}"]);
        }
    }

    public async Task<DraftFiles> GetFilesAsync()
    {
        var json = await GetJsonAsync();
        var images = new Dictionary<string, byte[]>();
        foreach (var path in UsedPictures(Parse(json)))
        {
            var file = Path.Combine(_folder, path);
            if (File.Exists(file)) images[path] = await File.ReadAllBytesAsync(file);
        }

        return new DraftFiles(json, images);
    }

    private async Task<string> GetJsonAsync()
    {
        await _lock.WaitAsync();
        try
        {
            await LoadAsync();
            return _current;
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task LoadAsync()
    {
        if (_current is not null) return;

        if (File.Exists(_dataFile))
        {
            try
            {
                var data = Parse(await File.ReadAllTextAsync(_dataFile));
                _current = data.Serialize();
                return;
            }
            catch (JsonException ex)
            {
                // Keep the file for the user to repair, and let the app start.
                var copy = Path.Combine(_folder, $"websiteData.unreadable-{DateTime.UtcNow:yyyyMMddHHmmssfff}.json");
                File.Move(_dataFile, copy);
                _logger.LogError(ex, "The draft could not be read. It was moved to {Copy}", copy);
            }
        }

        var json = DefaultSite.Create().Serialize();
        await WriteAsync(_dataFile, Encoding.UTF8.GetBytes(json));
        _current = json;
    }

    /// <summary>Replaces the file in one step, so a crash while saving cannot leave half of it.</summary>
    private static async Task WriteAsync(string file, ReadOnlyMemory<byte> content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var temporary = file + ".tmp";
        await File.WriteAllBytesAsync(temporary, content);
        File.Move(temporary, file, overwrite: true);
    }

    private static WebsiteDatabaseData Parse(string json)
    {
        var data = json.DeserializeWithCamelCase<WebsiteDatabaseData>() ?? new WebsiteDatabaseData();
        FillGaps(data);
        return data;
    }

    /// <summary>Pages read these parts without checking, so they must exist even if the file leaves them out.</summary>
    private static void FillGaps(WebsiteDatabaseData data)
    {
        data.Configurations ??= new Configurations();
        data.PersonalInformation ??= new PersonalInformation();
        data.PersonalInformation.Person ??= new Person();
        data.PersonalInformation.SocialMediaLinks ??= new SocialMediaLinks();
        data.WebsiteData ??= new WebsiteData();
        data.WebsiteData.MainPage ??= new MainPage();
        data.WebsiteData.MainPage.Paragraphs ??= [];
        data.WebsiteData.OtherPages ??= [];
        data.WebsiteData.OtherPages.RemoveAll(page => page is null);
        foreach (var page in data.WebsiteData.OtherPages)
        {
            page.Cards ??= [];
            page.Cards.RemoveAll(card => card is null);
        }
    }

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NotAllowedInName();

    // Also keeps a path in the site data from reaching files outside the images folder.
    [GeneratedRegex(@"^images/[A-Za-z0-9_-]+\.(png|jpg)\z")]
    private static partial Regex AddedImage();
}
