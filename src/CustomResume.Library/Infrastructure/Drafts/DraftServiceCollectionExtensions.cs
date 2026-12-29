using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CustomResume.Library.Infrastructure.Drafts;

public static class DraftServiceCollectionExtensions
{
    /// <summary>Lets the app edit the site kept in <paramref name="folder"/>, and shows it on the site's pages.</summary>
    public static IServiceCollection AddSiteDraft(this IServiceCollection services, string folder)
    {
        services.AddSingleton<ISiteDraft>(provider =>
            new SiteDraft(folder, provider.GetRequiredService<ILogger<SiteDraft>>()));
        services.AddSingleton<IWebsiteRepo, DraftWebsiteRepo>();
        return services;
    }
}
