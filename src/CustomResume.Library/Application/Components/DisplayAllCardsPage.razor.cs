using CustomResume.Library.Domain;
using CustomResume.Library.Infrastructure;
using Microsoft.AspNetCore.Components;

namespace CustomResume.Library.Application.Components;

public partial class DisplayAllCardsPage : IDisposable
{
    [Parameter] public string ClientRouteName { get; set; } = default!;
    [Inject] private IWebsiteRepo WebsiteRepo { get; set; } = default!;
    [Inject] private AppInfoRouter AppInfoRouter { get; set; } = default!;
    private bool _hasLoaded = false;
    private OtherPages _currentPage;

    protected override void OnInitialized() => WebsiteRepo.Changed += OnSiteChanged;

    protected override Task OnParametersSetAsync() => LoadAsync();

    private void OnSiteChanged() => _ = InvokeAsync(LoadAsync);

    public void Dispose() => WebsiteRepo.Changed -= OnSiteChanged;

    private async Task LoadAsync()
    {
        var data = await WebsiteRepo.GetWebsiteData();
        _currentPage = data.OtherPages.FirstOrDefault(x => x.Endpoint == ClientRouteName);
        _hasLoaded = true;
        StateHasChanged();
    }

    private IEnumerable<IGrouping<string, Card>> GetCardsGroupedByCardName()
    {
        return _currentPage?.Cards.GroupBy(x => x.Name) ?? Array.Empty<IGrouping<string, Card>>();
    }

    private Card GetFirstCard()
    {
        return _currentPage?.Cards.FirstOrDefault() ?? new Card();
    }
}
