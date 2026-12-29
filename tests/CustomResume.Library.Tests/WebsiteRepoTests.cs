using CustomResume.Library.Domain;
using CustomResume.Library.Infrastructure;
using CustomResume.Library.Infrastructure.Repo;

namespace CustomResume.Library.Tests;

public class WebsiteRepoTests
{
    [Fact]
    public async Task The_site_data_is_loaded_once()
    {
        var database = new FakeDatabase();
        var repo = new WebsiteRepo(database);

        Assert.Same(database.Data.Configurations, await repo.GetConfigurations());
        Assert.Same(database.Data.PersonalInformation, await repo.GetPersonalInformation());
        Assert.Same(database.Data.WebsiteData, await repo.GetWebsiteData());
        Assert.Equal(1, database.Loads);
    }

    private class FakeDatabase : IDatabaseService
    {
        public int Loads { get; private set; }

        public WebsiteDatabaseData Data { get; } = new()
        {
            Configurations = new Configurations(),
            PersonalInformation = new PersonalInformation(),
            WebsiteData = new WebsiteData()
        };

        public Task<WebsiteDatabaseData> GetWebsiteDatabaseDataAsync()
        {
            Loads++;
            return Task.FromResult(Data);
        }
    }
}
