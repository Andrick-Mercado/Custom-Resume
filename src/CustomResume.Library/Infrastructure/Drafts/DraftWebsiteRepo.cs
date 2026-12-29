using CustomResume.Library.Domain;

namespace CustomResume.Library.Infrastructure.Drafts;

/// <summary>Shows the draft on the site's own pages, which is the live preview in the desktop app.</summary>
public class DraftWebsiteRepo(ISiteDraft draft) : IWebsiteRepo
{
    public event Action Changed
    {
        add => draft.Changed += value;
        remove => draft.Changed -= value;
    }

    public async Task<Configurations> GetConfigurations() => (await draft.GetAsync()).Configurations;

    public async Task<PersonalInformation> GetPersonalInformation() => (await draft.GetAsync()).PersonalInformation;

    public async Task<WebsiteData> GetWebsiteData() => (await draft.GetAsync()).WebsiteData;
}
