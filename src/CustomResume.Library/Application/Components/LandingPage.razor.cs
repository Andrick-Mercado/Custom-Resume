using CustomResume.Library.Domain;
using CustomResume.Library.Infrastructure;
using Microsoft.AspNetCore.Components;

namespace CustomResume.Library.Application.Components;

public partial class LandingPage : IDisposable
{
    [Inject] private IWebsiteRepo WebsiteRepo { get; set; } = default!;

    private bool _hasLoaded = false;
    private WebsiteData _websiteDatabaseData;
    private MainPage _mainPage;

    protected override async Task OnInitializedAsync()
    {
        WebsiteRepo.Changed += OnSiteChanged;
        await LoadAsync();
    }

    private void OnSiteChanged() => _ = InvokeAsync(LoadAsync);

    public void Dispose() => WebsiteRepo.Changed -= OnSiteChanged;

    private async Task LoadAsync()
    {
        _websiteDatabaseData = await WebsiteRepo.GetWebsiteData();
        _hasLoaded = _websiteDatabaseData is not null;
        _mainPage = _websiteDatabaseData?.MainPage;
        StateHasChanged();
    }
}