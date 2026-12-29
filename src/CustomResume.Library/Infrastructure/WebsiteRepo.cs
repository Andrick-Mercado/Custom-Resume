using CustomResume.Library.Domain;
using CustomResume.Library.Infrastructure.Repo;
using CustomResumeBlazor.Domain;

namespace CustomResume.Library.Infrastructure;

public interface IWebsiteRepo
{
    /// <summary>Raised after the site data changed, so that open pages can load it again.</summary>
    event Action Changed;

    Task<Configurations> GetConfigurations();
    Task<PersonalInformation> GetPersonalInformation();
    Task<WebsiteData> GetWebsiteData();
}

/// <summary>The published site's data, which never changes while the site is open.</summary>
public class WebsiteRepo : IWebsiteRepo
{
    public event Action Changed { add { } remove { } }

    private readonly IDatabaseService _databaseService;
    private WebsiteDatabaseData _websiteDatabaseData = default!;
    private bool _initialized = false;

    public WebsiteRepo(IDatabaseService databaseService)
    {
        _databaseService = databaseService;
    }

    public async Task EnsureInitializedAsync()
    {
        if (_initialized is false)
        {
            _websiteDatabaseData = await _databaseService.GetWebsiteDatabaseDataAsync();
            _initialized = true;
        }
    }

    public async Task<Configurations> GetConfigurations()
    {
        await EnsureInitializedAsync();
        return _websiteDatabaseData.Configurations;
    }

    public async Task<PersonalInformation> GetPersonalInformation()
    {
        await EnsureInitializedAsync();
        return _websiteDatabaseData.PersonalInformation;
    }

    public async Task<WebsiteData> GetWebsiteData()
    {
        await EnsureInitializedAsync();
        return _websiteDatabaseData.WebsiteData;
    }
}