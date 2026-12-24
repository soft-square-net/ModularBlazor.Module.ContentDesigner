using Microsoft.Extensions.Options;
using soft.square.net.Organization.Contracts;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;

/// <summary>Why the caller may not arrange a post (<see cref="PostRightsDto.Reason"/>).</summary>
public static class PostRightsReasons
{
    /// <summary>The post is in no unit yet: only the moderator, the Desk and its writer (while they may edit it) may arrange it.</summary>
    public const string NoUnit = "no-unit";

    /// <summary>The caller's rights cover neither the post's unit (or one above it) nor its press or categories.</summary>
    public const string NoRight = "no-right";

    /// <summary>Content does not show the caller the post (any more).</summary>
    public const string PostHidden = "post-hidden";
}

/// <summary>
/// What the caller may do with one post's design right now (grants count only while they run). <see cref="Publishing"/>
/// is the newsroom workflow's say on publishing, asked only for a caller who <see cref="CanPublish"/> (else null);
/// publishing needs both.
/// </summary>
public sealed record PostRightsDto(int PostId, bool CanArrange, bool CanPublish, string? Reason, Guid? UnitId, PublishGateDto? Publishing = null)
{
    /// <summary>
    /// The new studio permissions on this post (<c>contentdesigner.structure</c>, <c>views</c>, <c>source</c>,
    /// <c>layouts.manage</c>); null when the server did not say (an older one): the studio then leaves the command on.
    /// </summary>
    public bool? CanStructure { get; init; }
    public bool? CanViews { get; init; }
    public bool? CanSource { get; init; }
    public bool? CanManageLayouts { get; init; }

    /// <summary>
    /// The permissions the caller holds among the ones the block templates ask for (<c>ads.place</c> for an ad slot), on this
    /// post; a block of a template that asks for one the list lacks may not be added, changed, moved or removed. Null when the
    /// server did not say (an older one): the studio then leaves the command on, and the server checks every save.
    /// </summary>
    public IReadOnlyList<string>? BlockPermissions { get; init; }

    /// <summary>
    /// Content id → what the caller may do to that content's rich text now: <c>none</c>, <c>basic</c> or <c>full</c>, as
    /// Content says (it checks every save). A content Content did not say it for is left out.
    /// </summary>
    public IReadOnlyDictionary<string, string> RichText { get; init; } = new Dictionary<string, string>();
}

/// <summary>
/// The fine-grained rights on one post's design. The endpoints check that the caller holds the permission somewhere; this
/// checks it for <em>this</em> post, with the caller's grants as they are now: <c>contentdesigner.arrange</c> and
/// <c>contentdesigner.publish</c> must cover one of the post's scopes: its unit or a unit above it
/// (<c>unit:{id}</c>, from the unit path Content sends), or, for compatibility until the newsroom workflow ships, its
/// press or one of its categories. A grant on the whole tenant covers every post. So a shift's rights, which start at
/// check-in and end at check-out, open and close the studio with the shift.
/// <para>A post in no unit yet is the moderator's and the Desk's alone: the caller also needs one of
/// <see cref="ContentDesignerOptions.UnitlessEditorPermissions"/> on the post's press or categories. The one who wrote it may
/// arrange it too (with the arrange right on it) while Content lets them edit it, or they could not write a post that no
/// workflow has taken yet; they may not publish it.</para>
/// </summary>
public sealed class DesignRights(IAccessScopes access, IContentApi content, IOptions<ContentDesignerOptions> options)
{
    /// <summary>The post's scopes: its press, its categories, and its unit with every unit above it.</summary>
    public static IReadOnlyList<string> ScopesOf(ContentPost post)
    {
        var scopes = new List<string>();
        if (post.PressId is { Length: > 0 } press) scopes.Add(AccessScope.Press(press));
        scopes.AddRange((post.Categories ?? []).Distinct(StringComparer.Ordinal).Select(AccessScope.Category));
        var units = UnitScopes.For(post.UnitPath);
        if (units.Count > 0) scopes.AddRange(units);
        else if (post.UnitId is { } unit) scopes.Add(UnitScopes.Of(unit));
        return scopes;
    }

    /// <summary>
    /// The rights on a post as Content showed it to the caller; <paramref name="post"/> null when it showed none, which
    /// leaves only rights on the whole tenant.
    /// </summary>
    public async Task<PostRightsDto> EvaluateAsync(int postId, ContentPost? post, CancellationToken ct)
    {
        IReadOnlyList<string> scopes = post is null ? [] : ScopesOf(post);
        var arrange = await access.HasPermissionAsync(ContentDesignerPermissions.Arrange, scopes, ct);
        var publish = await access.HasPermissionAsync(ContentDesignerPermissions.Publish, scopes, ct);
        var unitless = post is { UnitId: null } && (arrange || publish) && !await IsUnitlessEditorAsync(scopes, ct);
        if (unitless && arrange && post is { OwnerMayEdit: true, OwnerId: { } owner } && owner == access.UserId)
            (unitless, publish) = (false, false);
        if (unitless)
            return new PostRightsDto(postId, false, false, PostRightsReasons.NoUnit, null)
            {
                CanStructure = false, CanViews = false, CanSource = await HoldsAsync(ContentDesignerPermissions.Source, scopes, ct),
                CanManageLayouts = await HoldsAsync(ContentDesignerPermissions.LayoutsManage, [], ct),
                BlockPermissions = []
            };
        var reason = arrange ? null : post is null ? PostRightsReasons.PostHidden : PostRightsReasons.NoRight;
        return new PostRightsDto(postId, arrange, publish, reason, post?.UnitId)
        {
            // Structure and views are changes to the design, so they also need the right to arrange this post.
            CanStructure = arrange && await HoldsAsync(ContentDesignerPermissions.Structure, scopes, ct),
            CanViews = arrange && await HoldsAsync(ContentDesignerPermissions.Views, scopes, ct),
            CanSource = await HoldsAsync(ContentDesignerPermissions.Source, scopes, ct),
            CanManageLayouts = await HoldsAsync(ContentDesignerPermissions.LayoutsManage, [], ct),
            // Blocks are part of the design, so these too need the right to arrange this post.
            BlockPermissions = arrange ? await BlockRights.HeldAsync(this, scopes, ct) : [],
            RichText = (post?.Contents ?? []).Where(c => c.RichText is not null)
                .GroupBy(c => c.ContentId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().RichText!, StringComparer.Ordinal)
        };
    }

    /// <summary>
    /// Whether the caller holds one of the new studio permissions for these scopes: the permission itself, or (while
    /// <see cref="StudioOptions.ImplyNewPermissions"/> is on) the one that <see cref="ContentDesignerPermissions.ImpliedBy"/>
    /// names. No scopes: held in some scope.
    /// </summary>
    public async Task<bool> HoldsAsync(string permission, IReadOnlyCollection<string> scopes, CancellationToken ct = default)
    {
        if (await HasAsync(permission, scopes, ct)) return true;
        return options.Value.Studio.ImplyNewPermissions && ContentDesignerPermissions.ImpliedBy(permission) is { } implied
            && await HasAsync(implied, scopes, ct);
    }

    private Task<bool> HasAsync(string permission, IReadOnlyCollection<string> scopes, CancellationToken ct) =>
        scopes.Count == 0 ? access.HasPermissionAsync(permission, ct) : access.HasPermissionAsync(permission, scopes, ct);

    /// <summary>Success when the caller holds a new studio permission (somewhere, or on the post's scopes when it is given); else 403.</summary>
    public async Task<Result> RequireHeldAsync(string permission, ContentPost? post, CancellationToken ct) =>
        await HoldsAsync(permission, post is null ? [] : ScopesOf(post), ct)
            ? Result.Success()
            : Result.Forbidden(Texts.T("You need the right «{0}» ({1}) to do this.", ContentDesignerPermissions.DisplayName(permission), permission));

    /// <summary>Success when the caller holds <paramref name="permission"/> (arrange or publish) on the post now; else 403.</summary>
    public async Task<Result> RequireAsync(string permission, int postId, ContentPost? post, CancellationToken ct)
    {
        var rights = await EvaluateAsync(postId, post, ct);
        var allowed = permission == ContentDesignerPermissions.Publish ? rights.CanPublish : rights.CanArrange;
        return allowed ? Result.Success() : Result.Forbidden(Refusal(permission, rights));
    }

    /// <summary><see cref="RequireAsync(string, int, ContentPost?, CancellationToken)"/>, reading the post from Content.</summary>
    public async Task<Result> RequireAsync(string permission, int postId, CancellationToken ct) =>
        (await RequireAndReadAsync(permission, postId, ct)).Allowed;

    /// <summary>As <see cref="RequireAsync(string, int, CancellationToken)"/>, also handing back the post it read.</summary>
    public async Task<(Result Allowed, ContentPost? Post)> RequireAndReadAsync(string permission, int postId, CancellationToken ct)
    {
        ContentPost? post;
        try
        {
            post = await content.GetPostAsync(postId, ct);
        }
        catch (ExternalApiException e)
        {
            return (e.ToResult<PostRightsDto>().ToFailure(), null);
        }
        return (await RequireAsync(permission, postId, post, ct), post);
    }

    private async Task<bool> IsUnitlessEditorAsync(IReadOnlyList<string> scopes, CancellationToken ct)
    {
        foreach (var permission in options.Value.UnitlessEditorPermissions.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (await access.HasPermissionAsync(permission, scopes, ct)) return true;
        return false;
    }

    private static string Refusal(string permission, PostRightsDto rights) => rights.Reason switch
    {
        PostRightsReasons.NoUnit =>
            Texts.T("Post {0} is in no unit yet: only the moderator and the Desk may change its design ({1}). The workflow assigns the unit.", rights.PostId, permission),
        PostRightsReasons.PostHidden => Texts.T("You may not see post {0} in Content now, so you may not change its design ({1}).", rights.PostId, permission),
        _ => Texts.T("You may not change the design of post {0} now ({1}): your rights cover neither its unit nor its press or categories.", rights.PostId, permission)
    };
}

/// <summary>The caller's rights on one post's design: the studio asks again after a refusal, until they come back.</summary>
public sealed record GetPostRightsQuery(int PostId) : IQuery<Result<PostRightsDto>>;

public sealed class GetPostRightsHandler(IContentApi content, DesignRights rights, PublishGate gate)
    : IQueryHandler<GetPostRightsQuery, Result<PostRightsDto>>
{
    public async ValueTask<Result<PostRightsDto>> Handle(GetPostRightsQuery query, CancellationToken ct) =>
        await DesignResults.Calling<PostRightsDto>(async () =>
            await gate.AddToAsync(await rights.EvaluateAsync(query.PostId, await content.GetPostAsync(query.PostId, ct), ct), ct));
}
