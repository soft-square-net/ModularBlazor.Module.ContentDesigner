using System.Globalization;
using soft.square.net.WebApi.Contracts.Publishing;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;

/// <summary>
/// ContentDesigner's publish check (the platform's <see cref="IPublishCheck"/>, declared in the manifest as
/// <see cref="ProviderKey"/>): the post's page must be able to show its files, so a post with a file in a private Storage
/// folder is refused until the file is moved to a public folder or another is picked (<see cref="PublicAssetCheck"/>, the
/// same rule as the studio's Check). It reads the post from Content as the caller, and throws when it cannot or Storage
/// does not answer: publishing then waits, never goes through unchecked.
/// </summary>
public sealed class DesignPublishCheck(IContentApi content, DesignWorkbench workbench, PublicAssetCheck assets) : IPublishCheck
{
    public const string ProviderKey = "design";

    public string Key => ProviderKey;

    public async Task<PublishCheckResult> CheckAsync(PublishCheckRequest request, CancellationToken ct)
    {
        if (!int.TryParse(request.PostId, NumberStyles.None, CultureInfo.InvariantCulture, out var postId)) return PublishCheckResult.Pass;
        var post = await content.GetPostAsync(postId, ct)
                   ?? throw new InvalidOperationException($"The design check could not read post {request.PostId}.");
        var postFields = await workbench.FieldsAsync(post.DocumentField, post.KindVersion, DesignWorkbench.BlockFields(post.Document), ct);
        return new PublishCheckResult(await assets.FindingsAsync(post.Document, postFields, ct));
    }
}
