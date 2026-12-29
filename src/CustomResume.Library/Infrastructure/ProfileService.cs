using Microsoft.JSInterop;

namespace CustomResume.Library.Infrastructure;

public interface IProfileService
{
    /// <summary>The theme to show: the visitor's own choice, or else that of the operating system.</summary>
    /// <param name="isDarkModeEnabled">Whether the site offers dark mode. Without it the site is always light.</param>
    ValueTask<bool> IsDarkModeAsync(bool isDarkModeEnabled);

    /// <summary>Stores the visitor's choice.</summary>
    ValueTask SetDarkModeAsync(bool isDark);
}

/// <summary>Reads and stores the theme through wwwroot/theme.js, which also applies it before the app has started.</summary>
/// <param name="themeHost">Only registered by the desktop app.</param>
public class ProfileService(IJSRuntime jsRuntime, IThemeHost themeHost = null) : IProfileService
{
    public async ValueTask<bool> IsDarkModeAsync(bool isDarkModeEnabled)
    {
        await InvokeAsync<object>("siteTheme.setEnabled", isDarkModeEnabled);
        bool? choice = isDarkModeEnabled ? await InvokeAsync<bool?>("siteTheme.choice") : false;
        themeHost?.SetTheme(choice);

        return choice ?? await InvokeAsync<bool>("siteTheme.systemIsDark");
    }

    public async ValueTask SetDarkModeAsync(bool isDark)
    {
        await InvokeAsync<object>("siteTheme.choose", isDark);
        themeHost?.SetTheme(isDark);
    }

    // In the browser the answer is there at once. MainLayoutPage depends on that: waiting would replace the
    // prerendered page with an empty one for a moment. The desktop app can only ask asynchronously.
    private ValueTask<T> InvokeAsync<T>(string function, params object[] arguments) =>
        jsRuntime is IJSInProcessRuntime browser
            ? ValueTask.FromResult(browser.Invoke<T>(function, arguments))
            : jsRuntime.InvokeAsync<T>(function, arguments);
}
