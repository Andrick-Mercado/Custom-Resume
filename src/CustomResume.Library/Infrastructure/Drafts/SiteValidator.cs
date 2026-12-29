using System.Text.RegularExpressions;
using CustomResume.Library.Domain;

namespace CustomResume.Library.Infrastructure.Drafts;

/// <summary>Finds what would make the published site incomplete or broken, in words for the user.</summary>
public static partial class SiteValidator
{
    public static IReadOnlyList<string> GetProblems(WebsiteDatabaseData data)
    {
        var problems = new List<string>();

        if (string.IsNullOrWhiteSpace(data.PersonalInformation.Person.FullName))
            problems.Add("Enter your full name.");
        if (string.IsNullOrWhiteSpace(data.WebsiteData.MainPage.Title))
            problems.Add("Enter a title for the main page.");

        var pages = data.WebsiteData.OtherPages;
        foreach (var page in pages)
        {
            var name = string.IsNullOrWhiteSpace(page.Title) ? "A page without a title" : $"The page \"{page.Title}\"";
            if (string.IsNullOrWhiteSpace(page.Title))
                problems.Add("Every page needs a title.");

            if (page.PageFormat is CardType.ExternalLink)
            {
                if (IsWebAddress(page.Endpoint) is false)
                    problems.Add($"{name} needs a link that starts with https:// or http://.");
            }
            else if (page.Endpoint is null || PageAddress().IsMatch(page.Endpoint) is false)
            {
                problems.Add($"{name} needs an address made of letters, numbers and dashes.");
            }

            foreach (var card in page.Cards)
            {
                if (string.IsNullOrWhiteSpace(card.LearnMoreUrl) is false && IsWebAddress(card.LearnMoreUrl) is false)
                    problems.Add($"{name} has a card \"{card.Title}\" whose link does not start with https:// or http://.");
            }
        }

        // GitHub Pages treats "Skills" and "skills" as different, but Windows cannot hold both files.
        problems.AddRange(pages
            .Where(page => string.IsNullOrWhiteSpace(page.Endpoint) is false)
            .GroupBy(page => page.Endpoint, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .Select(group => $"More than one page uses the address \"{group.Key}\"."));

        return problems;
    }

    private static bool IsWebAddress(string address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme is ("https" or "http");

    [GeneratedRegex(@"^[A-Za-z0-9_-]+\z")]
    private static partial Regex PageAddress();
}
