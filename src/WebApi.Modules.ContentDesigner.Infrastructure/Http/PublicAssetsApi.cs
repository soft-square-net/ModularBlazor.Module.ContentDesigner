using System.Net;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.Infrastructure.Http;

/// <summary>
/// <see cref="IPublicAssetsApi"/>: a <c>GET</c> of the file's address on the gateway (<c>ContentDesigner:ApiBaseUrl</c>)
/// with no access token and without following the redirect, so only Storage's answer is read (its public route answers
/// a redirect to the file, or 404 for a file that is missing, private or deleted). The tenant goes with it as the gateway
/// expects it.
/// </summary>
public sealed class PublicAssetsApi(IHttpClientFactory clients, ITenantContext tenant, IOptions<ContentDesignerOptions> options,
    ILogger<PublicAssetsApi> logger) : IPublicAssetsApi
{
    /// <summary>The named client: no redirects followed, a short timeout.</summary>
    public const string ClientName = "contentdesigner-public-assets";

    public async Task<AssetReach> ReachAsync(string path, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, options.Value.ApiBaseUrl.TrimEnd('/') + "/" + path.TrimStart('/'));
        if (tenant.TenantId is { } tenantId) request.Headers.TryAddWithoutValidation(TenancyNames.Header, tenantId);
        try
        {
            using var response = await clients.CreateClient(ClientName).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            return Of(response.StatusCode);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogWarning("The public address {Path} did not answer ({Detail}).", path, e.Message);
            return AssetReach.Unknown;
        }
    }

    /// <summary>What a status says: a success or a redirect is public; 404, 410 and 403 are not; 401 asks for sign-in.</summary>
    public static AssetReach Of(HttpStatusCode status) => (int)status switch
    {
        >= 200 and < 400 => AssetReach.Public,
        404 or 410 or 403 => AssetReach.NotPublic,
        401 => AssetReach.SignInNeeded,
        _ => AssetReach.Unknown
    };
}
