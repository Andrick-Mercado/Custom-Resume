using CustomResume.Library;
using CustomResume.Library.Infrastructure.GitHub;
using Microsoft.Extensions.Logging;
using MudBlazor.Services;

namespace CustomResume.Maui
{
    public static class MauiProgram
    {
        public static MauiApp CreateMauiApp()
        {
            var builder = MauiApp.CreateBuilder();
            builder
                .UseMauiApp<App>()
                .ConfigureFonts(fonts =>
                {
                    fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
                });

            builder.Services.AddMauiBlazorWebView();
            builder.Services.AddMudServices();
            builder.Services.AddCustomResumeMauiServices();
            builder.Services.AddDesktopTheme();
            builder.Services.AddCustomResumeGitHubServices();

            builder.Logging.SetMinimumLevel(LogLevel.Information);
#if DEBUG
            builder.Services.AddBlazorWebViewDeveloperTools();
            builder.Logging.AddDebug();
#endif

            return builder.Build();
        }
    }
}