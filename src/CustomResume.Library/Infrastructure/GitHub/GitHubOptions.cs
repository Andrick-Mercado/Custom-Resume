namespace CustomResume.Library.Infrastructure.GitHub;

public class GitHubOptions
{
    /// <summary>The OAuth app's public identifier. Device sign-in needs no secret, so nothing here is confidential.</summary>
    public string ClientId { get; init; } = "Ov23li1V4gzeA4ci7Xvk";

    /// <summary>
    /// Turning on GitHub Pages needs the whole "repo" scope. "offline_access" asks for a token that expires after
    /// a few hours and is renewed, instead of one that works forever.
    /// </summary>
    public string Scopes { get; init; } = "repo offline_access";

    /// <summary>The repository that new sites are copied from. It has to be marked as a template on GitHub.</summary>
    public string TemplateOwner { get; init; } = "Andrick-Mercado";
    public string TemplateRepository { get; init; } = "Custom-Resume";

    /// <summary>Where the site's files are in a repository. Apart from <see cref="TemplateOnlyFiles"/>, the app changes nothing outside this folder.</summary>
    public string SiteFolder { get; init; } = "src/CustomResume.Blazor/wwwroot/";

    /// <summary>Every site has this file, so a repository without it is not a site.</summary>
    public string SiteDataPath { get; init; } = "database/websiteData.json";

    /// <summary>
    /// Files of the template that only its own repository needs. The first publish to a new site removes them.
    /// Dependabot would otherwise open pull requests in every site.
    /// </summary>
    public IReadOnlyList<string> TemplateOnlyFiles { get; init; } = [".github/dependabot.yml"];

    /// <summary>The workflow that publishes the site, and the branch it writes the finished pages to.</summary>
    public string DeployWorkflow { get; init; } = ".github/workflows/deploy.yml";
    public string PagesBranch { get; init; } = "deployment-branch";

    public Uri WebAddress { get; init; } = new("https://github.com/");
    public Uri ApiAddress { get; init; } = new("https://api.github.com/");
}
