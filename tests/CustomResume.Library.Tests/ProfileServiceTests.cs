using CustomResume.Library.Domain;
using CustomResume.Library.Infrastructure;
using Microsoft.JSInterop;

namespace CustomResume.Library.Tests;

public class ProfileServiceTests
{
    // Enabled by the site, choice of the visitor, system is dark => page is dark, theme of the window.
    [Theory]
    [InlineData(true, null, true, true, null)]
    [InlineData(true, null, false, false, null)]
    [InlineData(true, true, false, true, true)]
    [InlineData(true, false, true, false, false)]
    [InlineData(false, true, true, false, false)]
    public async Task The_visitors_choice_wins_over_the_system(bool enabled, bool? choice, bool system, bool isDark, bool? window)
    {
        var host = new FakeHost();
        var service = new ProfileService(new FakePage { Choice = choice, SystemIsDark = system }, host);

        Assert.Equal(isDark, await service.IsDarkModeAsync(enabled));
        Assert.Equal([window], host.Themes);
    }

    [Fact]
    public async Task A_choice_is_remembered()
    {
        var page = new FakePage { SystemIsDark = true };
        await new ProfileService(page).SetDarkModeAsync(false);

        Assert.False(await new ProfileService(page).IsDarkModeAsync(true));
    }

    [Fact]
    public void In_the_browser_the_theme_is_known_at_once()
    {
        Assert.True(new ProfileService(new FakePage { Choice = true }).IsDarkModeAsync(true).IsCompletedSuccessfully);
    }

    [Fact]
    public void The_preloaded_colours_only_apply_to_a_page_that_has_to_look_dark()
    {
        Assert.Equal($":root.{ThemeManager.PreloadDarkClass}", ThemeManager.GetPreloadDarkTheme(WebsiteTheme.Green).PseudoCss.Scope);
        Assert.Equal(":root", ThemeManager.GetMudTheme(WebsiteTheme.Green).PseudoCss.Scope);
    }

    private class FakeHost : IThemeHost
    {
        public List<bool?> Themes { get; } = [];

        public void SetTheme(bool? isDark) => Themes.Add(isDark);
    }

    /// <summary>Answers like wwwroot/theme.js in a browser.</summary>
    private class FakePage : IJSInProcessRuntime
    {
        public bool? Choice { get; set; }
        public bool SystemIsDark { get; init; }

        public T Invoke<T>(string identifier, params object[] args)
        {
            object result = null;
            switch (identifier)
            {
                case "siteTheme.choice": result = Choice; break;
                case "siteTheme.systemIsDark": result = SystemIsDark; break;
                case "siteTheme.choose": Choice = (bool)args[0]; break;
            }

            return (T)result;
        }

        public ValueTask<T> InvokeAsync<T>(string identifier, object[] args) => throw new NotSupportedException();

        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object[] args) =>
            throw new NotSupportedException();
    }
}
