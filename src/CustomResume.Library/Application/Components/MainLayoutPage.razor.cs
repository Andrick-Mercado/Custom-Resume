using CustomResume.Library.Domain;
using CustomResume.Library.Infrastructure;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using MudBlazor;

namespace CustomResume.Library.Application.Components;

public partial class MainLayoutPage : IDisposable
{
    protected override async Task OnInitializedAsync()
    {
        WebsiteRepo.Changed += OnSiteChanged;
        await LoadSiteAsync();
    }

    private void OnSiteChanged() => _ = InvokeAsync(LoadSiteAsync);

    public void Dispose() => WebsiteRepo.Changed -= OnSiteChanged;

    private async Task LoadSiteAsync()
    {
        _websiteDatabaseData = await WebsiteRepo.GetWebsiteData();
        _configurations = await WebsiteRepo.GetConfigurations();
        _personalInformation = await WebsiteRepo.GetPersonalInformation();
        _mainPage = _websiteDatabaseData.MainPage;
        _isDarkCurrentTheme = await ProfileService.IsDarkModeAsync(_configurations.EnableDarkMode);

        _hasLoaded = true;
        StateHasChanged();
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        // From here on the theme provider sets the colours. Left in place, the class would keep the page dark.
        if (_hasLoaded && _hasReleasedPreloadTheme is false)
        {
            _hasReleasedPreloadTheme = true;
            await JsRuntime.InvokeVoidAsync("siteTheme.release");
        }
    }

    private void DrawerToggle()
    {
        _drawerOpen = !_drawerOpen;
    }

    private async Task ChangeThemeAsync(bool isDark)
    {
        _isDarkCurrentTheme = isDark;
        await ProfileService.SetDarkModeAsync(isDark);
    }

    #region Private fields

    private MudTheme _currentTheme => ThemeManager.GetMudTheme(_configurations?.WebsiteTheme ?? WebsiteTheme.Blue);
    private MudTheme _preloadDarkTheme => ThemeManager.GetPreloadDarkTheme(_configurations.WebsiteTheme);
    // Only the pages that react-snap captures need the second set of colours.
    private bool _isPrerendering => JsRuntime is IJSInProcessRuntime browser
                                    && browser.GetValue<string>("navigator.userAgent").Contains("ReactSnap");
    private bool _hasLoaded;
    private bool _hasReleasedPreloadTheme;
    private WebsiteData _websiteDatabaseData;
    private PersonalInformation _personalInformation;
    private Configurations _configurations;
    private MainPage _mainPage;
    private bool _isDarkCurrentTheme = false;
    private bool _drawerOpen = true;
    private bool _editorOpen = true;

    #endregion

    #region Public fields

    public MudTheme CurrentTheme => _currentTheme;

    public bool IsDarkCurrentTheme => _isDarkCurrentTheme;

    #endregion

    #region Injected services

    [Inject] public IProfileService ProfileService { get; set; } = default!;
    [Inject] private IWebsiteRepo WebsiteRepo { get; set; } = default!;
    [Inject] private AppInfoRouter AppInfoRouter { get; set; } = default!;
    [Inject] private IJSRuntime JsRuntime { get; set; } = default!;

    #endregion
}