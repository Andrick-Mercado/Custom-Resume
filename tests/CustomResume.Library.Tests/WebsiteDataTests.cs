using CustomResume.Library.Domain;
using CustomResume.Library.Infrastructure.Extensions;
using CustomResumeBlazor.Domain.Mappers;
using MudBlazor;

namespace CustomResume.Library.Tests;

public class WebsiteDataTests
{
    [Fact]
    public void The_published_site_data_is_complete()
    {
        var data = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "websiteData.json"))
            .DeserializeWithCamelCase<WebsiteDatabaseData>();

        Assert.NotNull(data.Configurations);
        Assert.False(string.IsNullOrWhiteSpace(data.PersonalInformation.Person.FullName));
        Assert.NotNull(data.PersonalInformation.SocialMediaLinks);
        Assert.False(string.IsNullOrWhiteSpace(data.WebsiteData.MainPage.Title));
        Assert.All(data.WebsiteData.OtherPages, page =>
        {
            Assert.False(string.IsNullOrWhiteSpace(page.Title));
            Assert.False(string.IsNullOrWhiteSpace(page.Endpoint));
            Assert.NotNull(page.Cards);
        });
        Assert.Distinct(data.WebsiteData.OtherPages.Select(page => page.Endpoint));
    }

    [Fact]
    public void Every_icon_has_a_picture()
    {
        Assert.All(Enum.GetValues<Icon>(), icon =>
            Assert.NotEqual(Icons.Material.Filled.DeviceUnknown, IconMapper.GetIcon(icon)));
    }

    [Fact]
    public void Every_theme_has_its_own_colours()
    {
        var themes = Enum.GetValues<WebsiteTheme>().Select(ThemeManager.GetMudTheme).ToList();

        Assert.Distinct(themes.Select(theme => theme.PaletteLight.AppbarBackground.Value));
        Assert.Distinct(themes.Select(theme => theme.PaletteDark.Background.Value));
    }
}
