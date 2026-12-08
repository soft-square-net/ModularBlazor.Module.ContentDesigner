namespace soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

/// <summary>What a reader who is not signed in gets at a file's public address.</summary>
public enum AssetReach
{
    /// <summary>The file answers (Storage redirects to it): readers see it.</summary>
    Public,

    /// <summary>Not found, gone or refused: the file is in a private folder, deleted or withdrawn. Readers see a broken picture.</summary>
    NotPublic,

    /// <summary>The address asks for sign-in: it is not a public address at all (the tenant's asset address setting), so nothing is told.</summary>
    SignInNeeded,

    /// <summary>No answer, or one that tells nothing (Storage down, a server error).</summary>
    Unknown
}

/// <summary>
/// Asks the gateway, as a reader who is not signed in (no access token), whether a page's file address answers. The
/// answer does not depend on who asks, so a writer who cannot open a private folder learns the same as the editor who can.
/// </summary>
public interface IPublicAssetsApi
{
    /// <param name="path">The address relative to the gateway, as the page writes it (<c>/api/storage/public/acme/{id}</c>).</param>
    Task<AssetReach> ReachAsync(string path, CancellationToken ct);
}
