using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Storage;

namespace CustomResume.Library.Infrastructure.GitHub;

public static class GitHubServiceCollectionExtensions
{
    /// <summary>Adds <see cref="IGitHubAuthService"/> and <see cref="IGitHubService"/>. And <see cref="SitePublisher"/>, which uses both. For the desktop app only.</summary>
    public static IServiceCollection AddCustomResumeGitHubServices(this IServiceCollection services)
    {
        services.AddSingleton(new GitHubOptions());
        services.AddSingleton<IGitHubTokenStore>(provider =>
            ActivatorUtilities.CreateInstance<SecureGitHubTokenStore>(provider, SecureStorage.Default));

        // One client for both, kept for as long as the app runs. The lifetime makes it notice DNS changes.
        var http = new Lazy<HttpClient>(() =>
        {
            var client = new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) });
            client.DefaultRequestHeaders.UserAgent.ParseAdd("CustomResume");
            return client;
        });
        services.AddSingleton<IGitHubAuthService>(provider => new GitHubAuthService(http.Value,
            provider.GetRequiredService<IGitHubTokenStore>(), provider.GetRequiredService<GitHubOptions>(), TimeProvider.System));
        services.AddSingleton<IGitHubService>(provider => new GitHubService(http.Value,
            provider.GetRequiredService<IGitHubAuthService>(), provider.GetRequiredService<GitHubOptions>(), TimeProvider.System));
        services.AddSingleton(provider => ActivatorUtilities.CreateInstance<SitePublisher>(provider, FileSystem.Current.AppDataDirectory));
        return services;
    }
}
