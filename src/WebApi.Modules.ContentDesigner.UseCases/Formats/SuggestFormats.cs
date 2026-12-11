using soft.square.net.WebApi.Modules.ContentDesigner.Core;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate.Specifications;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Formats;

/// <summary>
/// One format offered for a post: its key, its title per language when the tenant has the display (null: a starter
/// format the client names itself), its score and reasons, whether it is a starter format, and whether the tenant has
/// published a display of that key (otherwise the starter display is used).
/// </summary>
public sealed record FormatSuggestion(string Key, IReadOnlyDictionary<string, string>? Title, double Score,
    IReadOnlyList<FormatReason> Reasons, bool Starter, bool Published);

/// <summary>
/// The formats suggested for a post, best first, for a device; the features they were scored on (counts only); and the
/// format the design's draft names now (null: its own arrangement).
/// </summary>
public sealed record FormatSuggestions(int PostId, string Kind, string Device, PostFeatures Features,
    IReadOnlyList<FormatSuggestion> Items, string? Current);

/// <summary>GET /posts/{postId}/formats?device=: the post's formats, ranked by <see cref="FormatScorer"/>.</summary>
public sealed record SuggestFormatsQuery(int PostId, string? Device = null) : IQuery<Result<FormatSuggestions>>;

public sealed class SuggestFormatsHandler(IContentApi content, IDisplaysApi displays, IReadRepository<PostDesign> designs, DesignRights rights)
    : IQueryHandler<SuggestFormatsQuery, Result<FormatSuggestions>>
{
    public async ValueTask<Result<FormatSuggestions>> Handle(SuggestFormatsQuery query, CancellationToken ct) =>
        await DesignResults.Calling<FormatSuggestions>(async () =>
        {
            if (await rights.RequireHeldAsync(ContentDesignerPermissions.Source, null, ct) is { IsSuccess: false } refused) return refused.As<FormatSuggestions>();
            var device = FormatDevice.Mobile;
            if (!string.IsNullOrWhiteSpace(query.Device) && !Enum.TryParse(query.Device.Trim(), ignoreCase: true, out device))
                return Result<FormatSuggestions>.Invalid(new ValidationError(nameof(query.Device), Texts.T("The device is mobile, tablet or desktop.")));
            if (await content.GetPostAsync(query.PostId, ct) is not { } post)
                return Result<FormatSuggestions>.NotFound(Texts.T("Post {0} was not found.", query.PostId));

            var features = PostFeatures.From(post.Kind, post.Document, post.Categories);
            var own = (await displays.ListAsync(post.Kind, ct)).Where(d => PostFormats.IsFormat(d.Key))
                .ToDictionary(d => d.Key, StringComparer.Ordinal);
            var keys = PostFormats.Starters.Concat(own.Keys.Order(StringComparer.Ordinal));
            var items = FormatScorer.Rank(features, keys, device)
                .Select(s => new FormatSuggestion(s.Key, own.GetValueOrDefault(s.Key)?.Title, s.Score, s.Reasons,
                    PostFormats.Starters.Contains(s.Key), own.GetValueOrDefault(s.Key)?.Published ?? false))
                .ToList();
            var design = await designs.FirstOrDefaultAsync(new DesignByPostSpec(query.PostId), ct);
            return new FormatSuggestions(post.Id, post.Kind, device.ToString().ToLowerInvariant(), features, items, design?.Draft.Format);
        });
}
