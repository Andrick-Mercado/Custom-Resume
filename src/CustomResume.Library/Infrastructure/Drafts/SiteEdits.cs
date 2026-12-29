using System.Text.RegularExpressions;
using CustomResume.Library.Domain;

namespace CustomResume.Library.Infrastructure.Drafts;

/// <summary>
/// Edits that involve more than setting one value, for use with <see cref="ISiteDraft.UpdateAsync"/>. Pages are
/// numbered in the order of the menu. An edit of something that is no longer there does nothing.
/// </summary>
public static partial class SiteEdits
{
    private const string NewPageAddress = "new-page";

    public static List<OtherPages> PagesInMenuOrder(this WebsiteDatabaseData data) =>
        data.WebsiteData.OtherPages.OrderBy(page => page.SortOrder).ToList();

    public static void EditPage(this WebsiteDatabaseData data, int index, Action<OtherPages> edit)
    {
        var pages = data.PagesInMenuOrder();
        if (IsIn(pages, index)) edit(pages[index]);
    }

    public static void AddPage(this WebsiteDatabaseData data) => data.ChangePages(pages => pages.Add(new OtherPages
    {
        Title = "New page",
        Endpoint = FreeAddress(pages, NewPageAddress),
        PageFormat = CardType.Project,
        Icon = Icon.Lightbulb,
        Cards = []
    }));

    public static void RemovePage(this WebsiteDatabaseData data, int index) => data.ChangePages(pages => pages.RemoveItem(index));

    public static void MovePage(this WebsiteDatabaseData data, int index, int by) => data.ChangePages(pages => pages.MoveItem(index, by));

    /// <summary>
    /// A new page takes its address from the first title it gets. After that the address stays, because links to the
    /// page may be in use.
    /// </summary>
    public static void SetPageTitle(this WebsiteDatabaseData data, int index, string title) => data.EditPage(index, page =>
    {
        page.Title = title;
        if (page.PageFormat is not CardType.ExternalLink && NewAddress().IsMatch(page.Endpoint ?? ""))
            page.Endpoint = FreeAddress(data.WebsiteData.OtherPages.Where(other => other != page), title);
    });

    /// <summary>A link needs a web address and a page needs a short one, so neither is any use to the other.</summary>
    public static void SetPageFormat(this WebsiteDatabaseData data, int index, CardType format) => data.EditPage(index, page =>
    {
        var wasLink = page.PageFormat is CardType.ExternalLink;
        var isLink = format is CardType.ExternalLink;
        page.PageFormat = format;
        if (wasLink == isLink) return;
        page.Endpoint = isLink ? "" : FreeAddress(data.WebsiteData.OtherPages.Where(other => other != page), page.Title);
    });

    /// <summary>The site shows the full name only. The two parts follow it, so that no other name is published.</summary>
    public static void SetFullName(this WebsiteDatabaseData data, string fullName)
    {
        var person = data.PersonalInformation.Person;
        var space = fullName.LastIndexOf(' ');
        person.FullName = fullName;
        person.FirstName = space < 0 ? fullName : fullName[..space].TrimEnd();
        person.LastName = space < 0 ? "" : fullName[(space + 1)..];
    }

    /// <summary>The user name in what may be the pasted address of a profile, or a name with an @ in front.</summary>
    public static string ToUserName(string value) =>
        value.Split('?', '#')[0].TrimEnd('/').Split('/')[^1].TrimStart('@');

    public static void RemoveItem<T>(this List<T> items, int index)
    {
        if (IsIn(items, index)) items.RemoveAt(index);
    }

    public static void MoveItem<T>(this List<T> items, int index, int by)
    {
        if (IsIn(items, index) && IsIn(items, index + by)) (items[index], items[index + by]) = (items[index + by], items[index]);
    }

    public static bool IsIn<T>(List<T> items, int index) => index >= 0 && index < items.Count;

    private static void ChangePages(this WebsiteDatabaseData data, Action<List<OtherPages>> change)
    {
        var pages = data.PagesInMenuOrder();
        change(pages);
        for (var i = 0; i < pages.Count; i++) pages[i].SortOrder = i;
        data.WebsiteData.OtherPages = pages;
    }

    private static string FreeAddress(IEnumerable<OtherPages> others, string title)
    {
        var address = NotAllowedInAddress().Replace((title ?? "").ToLowerInvariant(), "-").Trim('-');
        if (address.Length == 0) address = NewPageAddress;

        var taken = others.Select(page => page.Endpoint).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var free = address;
        for (var i = 2; taken.Contains(free); i++) free = $"{address}-{i}";
        return free;
    }

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NotAllowedInAddress();

    [GeneratedRegex($@"^{NewPageAddress}(-\d+)?\z")]
    private static partial Regex NewAddress();
}
