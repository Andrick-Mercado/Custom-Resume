using CustomResume.Library.Infrastructure;

namespace CustomResume.Maui
{
    /// <summary>
    /// Gives the window the same theme as the page inside it, and remembers it for the next start: the window is on
    /// screen before the web view is, and would otherwise flash the other theme.
    /// </summary>
    public class DesktopTheme : IThemeHost
    {
        private const string Key = "Theme";

        public static AppTheme Saved => (AppTheme)Preferences.Default.Get(Key, (int)AppTheme.Unspecified);

        public void SetTheme(bool? isDark)
        {
            var theme = isDark switch
            {
                true => AppTheme.Dark,
                false => AppTheme.Light,
                null => AppTheme.Unspecified
            };

            Preferences.Default.Set(Key, (int)theme);
            Application.Current!.UserAppTheme = theme;
        }
    }

    public static class DesktopThemeExtensions
    {
        public static IServiceCollection AddDesktopTheme(this IServiceCollection services) =>
            services.AddSingleton<IThemeHost, DesktopTheme>();
    }
}
