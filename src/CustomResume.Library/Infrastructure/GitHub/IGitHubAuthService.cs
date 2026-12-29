using CustomResume.Library.Application;

namespace CustomResume.Library.Infrastructure.GitHub;

/// <summary>
/// Signs the user in with GitHub's device flow: the app shows a code, the user types it on GitHub's own page, and the
/// app never sees a password.
/// </summary>
public interface IGitHubAuthService
{
    /// <summary>The page where the user can take the app's access away. Signing out only forgets it on this device.</summary>
    string ManageAccessUrl { get; }

    Task<bool> IsSignedInAsync(CancellationToken cancellationToken = default);

    /// <summary>Gets the code to show to the user, together with the page to type it on.</summary>
    Task<Result<GitHubSignInCode>> StartSignInAsync(CancellationToken cancellationToken = default);

    /// <summary>Finishes when the user has approved or refused the code, or when it expires.</summary>
    Task<Result<bool>> WaitForSignInAsync(GitHubSignInCode code, CancellationToken cancellationToken = default);

    /// <summary>Gives a token that works now, renewing it if needed.</summary>
    /// <param name="rejectedToken">A token that GitHub has just refused, so that it is not given again.</param>
    /// <param name="cancellationToken">Stops waiting for another renewal.</param>
    Task<Result<string>> GetAccessTokenAsync(string rejectedToken = null, CancellationToken cancellationToken = default);

    Task SignOutAsync(CancellationToken cancellationToken = default);
}
