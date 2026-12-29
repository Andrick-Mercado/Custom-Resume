namespace CustomResume.Library.Infrastructure;

/// <summary>Something around the page that has colours of its own, such as the window of the desktop app.</summary>
public interface IThemeHost
{
    /// <param name="isDark">The theme to use, or null to follow the operating system.</param>
    void SetTheme(bool? isDark);
}
