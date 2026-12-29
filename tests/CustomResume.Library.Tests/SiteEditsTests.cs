using CustomResume.Library.Domain;
using CustomResume.Library.Infrastructure.Drafts;

namespace CustomResume.Library.Tests;

public class SiteEditsTests
{
    private static WebsiteDatabaseData Site(params OtherPages[] pages) => new()
    {
        PersonalInformation = new PersonalInformation { Person = new Person() },
        WebsiteData = new WebsiteData { OtherPages = [.. pages] }
    };

    private static OtherPages Page(string title, int order = 0) =>
        new() { Title = title, Endpoint = title.ToLowerInvariant(), SortOrder = order, Cards = [] };

    private static string Menu(WebsiteDatabaseData data) => string.Join(" ", data.PagesInMenuOrder().Select(page => page.Title));

    [Fact]
    public void Pages_are_numbered_as_the_menu_shows_them()
    {
        // The site sorts by SortOrder, which may have gaps and need not match the order in the file.
        var data = Site(Page("C", 9), Page("A", 1), Page("B", 5));

        data.MovePage(0, 1);
        Assert.Equal("B A C", Menu(data));
        data.RemovePage(1);
        data.AddPage();
        Assert.Equal("B C New page", Menu(data));
        Assert.Equal([0, 1, 2], data.WebsiteData.OtherPages.Select(page => page.SortOrder));
    }

    [Fact]
    public void Edits_of_something_that_is_gone_do_nothing()
    {
        var data = Site(Page("A"));

        data.EditPage(1, _ => Assert.Fail());
        data.RemovePage(-1);
        data.MovePage(0, 1);
        data.MovePage(0, -1);

        Assert.Equal("A", Menu(data));
    }

    [Theory]
    [InlineData("My Talks!", "my-talks")]
    [InlineData("Skills", "skills-2")]
    [InlineData("???", "new-page")]
    public void A_new_page_gets_a_free_address_from_its_first_title(string title, string address)
    {
        var data = Site(Page("Skills"));
        data.AddPage();

        data.SetPageTitle(1, title);

        Assert.Equal(address, data.WebsiteData.OtherPages[1].Endpoint);
    }

    [Fact]
    public void An_address_in_use_does_not_follow_the_title()
    {
        var data = Site(Page("Skills"));

        data.SetPageTitle(0, "Abilities");

        Assert.Equal("skills", data.WebsiteData.OtherPages[0].Endpoint);
    }

    [Fact]
    public void Every_new_page_is_ready_to_publish()
    {
        var data = Site();
        data.SetFullName("Ada");
        data.WebsiteData.MainPage = new MainPage { Title = "Me" };
        data.AddPage();
        data.AddPage();

        Assert.Empty(SiteValidator.GetProblems(data));
    }

    [Fact]
    public void Only_a_change_to_or_from_a_link_changes_the_address()
    {
        var data = Site(Page("Skills"));
        var page = data.WebsiteData.OtherPages[0];

        data.SetPageFormat(0, CardType.Education);
        Assert.Equal("skills", page.Endpoint);
        data.SetPageFormat(0, CardType.ExternalLink);
        Assert.Equal("", page.Endpoint);
        data.SetPageFormat(0, CardType.Skill);
        Assert.Equal("skills", page.Endpoint);
    }

    [Theory]
    [InlineData("Ada Lovelace", "Ada", "Lovelace")]
    [InlineData("Juan Carlos Mercado", "Juan Carlos", "Mercado")]
    [InlineData("Ada", "Ada", "")]
    [InlineData("", "", "")]
    public void The_parts_of_the_name_follow_the_full_name(string fullName, string first, string last)
    {
        var data = Site();

        data.SetFullName(fullName);

        var person = data.PersonalInformation.Person;
        Assert.Equal((fullName, first, last), (person.FullName, person.FirstName, person.LastName));
    }

    [Theory]
    [InlineData("ada")]
    [InlineData("@ada")]
    [InlineData("https://www.linkedin.com/in/ada/")]
    [InlineData("github.com/ada?tab=repositories")]
    public void A_pasted_profile_address_becomes_a_user_name(string pasted) => Assert.Equal("ada", SiteEdits.ToUserName(pasted));
}
