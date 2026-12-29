using CustomResume.Library.Domain;
using CustomResume.Library.Infrastructure.Drafts;
using CustomResumeBlazor.Domain.Mappers;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;
using MudBlazor;

namespace CustomResume.Library.Application.Components.Editor;

public partial class SiteEditor : IDisposable
{
    private const int MainPageTab = 0;
    private const int PagesTab = 1;

    private WebsiteDatabaseData _data;
    private IReadOnlyList<string> _problems = [];
    private int _tab;
    private int? _page;
    private string _pageAddress;
    private string _ownNavigation;

    [Parameter] public bool Open { get; set; }
    [Parameter] public EventCallback<bool> OpenChanged { get; set; }

    [Inject] private ISiteDraft Draft { get; set; } = default!;
    [Inject] private NavigationManager Navigation { get; set; } = default!;
    [Inject] private ISnackbar Snackbar { get; set; } = default!;

    protected override async Task OnInitializedAsync()
    {
        Draft.Changed += OnDraftChanged;
        Navigation.LocationChanged += OnLocationChanged;
        await LoadAsync();
        FollowPreview();
    }

    public void Dispose()
    {
        Draft.Changed -= OnDraftChanged;
        Navigation.LocationChanged -= OnLocationChanged;
    }

    private void OnDraftChanged() => _ = InvokeAsync(LoadAsync);

    private async Task LoadAsync()
    {
        _data = await Draft.GetAsync();
        _problems = SiteValidator.GetProblems(_data);

        // Undo can bring back or take away pages, so the page in the form may have another number now.
        var pages = _data.PagesInMenuOrder();
        if (_page is { } index && (SiteEdits.IsIn(pages, index) && pages[index].Endpoint == _pageAddress) is false)
        {
            var moved = pages.FindIndex(page => page.Endpoint == _pageAddress);
            _page = moved >= 0 ? moved : index < pages.Count ? index : null;
        }

        _pageAddress = SelectedPage?.Endpoint;

        // The page in the preview may have a new address, or be gone.
        if (CardPageInPreview is { } address && pages.All(page => page.Endpoint != address))
            Navigate(RouteOf(SelectedPage) ?? "");

        StateHasChanged();
    }

    private Task<bool> EditAsync(Action<WebsiteDatabaseData> edit) => SaveAsync(() => Draft.UpdateAsync(edit));

    private async Task<bool> SaveAsync(Func<Task<Result<bool>>> save)
    {
        var result = await save();
        if (result.IsNotSuccessful) Snackbar.Add(string.Join(" ", result.Errors), Severity.Error);
        await LoadAsync();
        return result.IsSuccessful;
    }

    private void ShowTab(int tab)
    {
        _tab = tab;
        var route = tab switch
        {
            MainPageTab => "",
            PagesTab => RouteOf(SelectedPage),
            _ => null
        };
        if (route is not null) Navigate(route);
    }

    private void ShowPage(int? page)
    {
        _page = page;
        _pageAddress = SelectedPage?.Endpoint;
        ShowTab(PagesTab);
    }

    private OtherPages SelectedPage => _page is { } index ? _data.PagesInMenuOrder().ElementAtOrDefault(index) : null;

    /// <summary>Null for a page that the preview cannot show, such as a link to another site.</summary>
    private static string RouteOf(OtherPages page) =>
        page is null || page.PageFormat is CardType.ExternalLink || string.IsNullOrWhiteSpace(page.Endpoint)
            ? null
            : RouteMapper.GetAllCardsRoute(Uri.EscapeDataString(page.Endpoint));

    private string PreviewRoute => Navigation.ToBaseRelativePath(Navigation.Uri).Split('?', '#')[0];

    private string CardPageInPreview =>
        PreviewRoute.StartsWith(RouteMapper.GetAllCardsRoute(""), StringComparison.Ordinal)
            ? Uri.UnescapeDataString(PreviewRoute[RouteMapper.GetAllCardsRoute("").Length..])
            : null;

    private void Navigate(string route)
    {
        // One that is still on its way must not start again: the second arrival would look like the user's own click.
        if (route == PreviewRoute || route == _ownNavigation) return;
        _ownNavigation = route;
        Navigation.NavigateTo(route);
    }

    private void OnLocationChanged(object sender, LocationChangedEventArgs e) => _ = InvokeAsync(() =>
    {
        var isOwn = PreviewRoute == _ownNavigation;
        _ownNavigation = null;
        if (isOwn) return;

        FollowPreview();
        StateHasChanged();
    });

    /// <summary>Shows the form of the page that the user opened in the preview.</summary>
    private void FollowPreview()
    {
        if (CardPageInPreview is not { } address)
        {
            _tab = MainPageTab;
            return;
        }

        var index = _data.PagesInMenuOrder().FindIndex(page => page.Endpoint == address);
        if (index < 0) return;
        _tab = PagesTab;
        _page = index;
        _pageAddress = address;
    }
}
