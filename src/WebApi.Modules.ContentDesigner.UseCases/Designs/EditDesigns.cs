using soft.square.net.WebApi.Modules.ContentDesigner.Core;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate.Specifications;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.TemplateAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.TemplateAggregate.Specifications;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Events;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Templates;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;

/// <summary>
/// Open a post in the designer: its design, made from the template named, else the kind's default template, else the
/// starter (one section with the headline, the kind's other required values and main image, and every content, so it
/// passes the publish checks). 409 if the post has a design already.
/// </summary>
public sealed record OpenDesignCommand(int PostId, int? TemplateId = null) : ICommand<Result<PostDesignDto>>, IChangesDesign;

public sealed class OpenDesignHandler(IRepository<PostDesign> designs, IReadRepository<DocumentTemplate> templates, IContentApi content,
    IFieldsApi fields, IAccessScopes access, DesignRights rights, TimeProvider clock) : ICommandHandler<OpenDesignCommand, Result<PostDesignDto>>
{
    public async ValueTask<Result<PostDesignDto>> Handle(OpenDesignCommand command, CancellationToken ct) =>
        await DesignResults.Calling<PostDesignDto>(async () =>
        {
            if (access.UserId is not { Length: > 0 } me) return Result<PostDesignDto>.Unauthorized(Texts.T("Sign in first."));
            if (await designs.AnyAsync(new DesignByPostSpec(command.PostId), ct))
                return Result<PostDesignDto>.Conflict(Texts.T("Post {0} has a design already.", command.PostId));
            if (await content.GetPostAsync(command.PostId, ct) is not { } post)
                return Result<PostDesignDto>.NotFound(DesignResults.NoPost(command.PostId));
            var allowed = await rights.RequireAsync(ContentDesignerPermissions.Arrange, command.PostId, post, ct);
            if (!allowed.IsSuccess) return allowed.As<PostDesignDto>();

            DocumentTemplate? template;
            if (command.TemplateId is { } id)
            {
                template = await templates.FirstOrDefaultAsync(new DocumentTemplateByIdSpec(id), ct);
                if (template is null) return Result<PostDesignDto>.NotFound(TemplateResults.NoDocumentTemplate(id));
                if (template.Kind != post.Kind) return Result<PostDesignDto>.Conflict(Texts.T("Template {0} is for '{1}', the post is a '{2}'.", id, template.Kind, post.Kind));
            }
            else template = (await templates.ListAsync(new DefaultTemplatesSpec(post.Kind), ct)).FirstOrDefault();

            var views = template?.Views ?? DesignViews.StarterFor(await KindValuesAsync(post, ct));
            var design = PostDesign.Create(post.Id, post.PublicId, post.Kind, post.KindVersion, views, template?.Id, me, clock.GetUtcNow());
            return PostDesignDto.From(await designs.AddAsync(design, ct));
        });

    /// <summary>
    /// The root values of the post's kind, for the starter; none for a post made from a title and a body only, or when
    /// DynamicFields does not answer (the starter is then the headline and the body, and the checks say what to add).
    /// </summary>
    private async Task<IReadOnlyList<KindValue>> KindValuesAsync(ContentPost post, CancellationToken ct)
    {
        if (post.HasLegacyRoot) return [];
        try
        {
            var kind = await fields.GetFieldVersionAsync(post.DocumentField, post.KindVersion, ct);
            return [.. (kind?.Values ?? []).Select(v => new KindValue(v.Key, v.Required, v.SchemaProperty))];
        }
        catch (Exception e) when (e is ExternalApiException or HttpRequestException) { return []; }
    }
}

/// <summary>Replace the whole draft (the four views). <see cref="Version"/> is the version the caller read.</summary>
public sealed record SaveDesignCommand(int PostId, int Version, DesignViews Views) : ICommand<Result<PostDesignDto>>, IChangesDesign;

public sealed class SaveDesignHandler(IRepository<PostDesign> designs, IAccessScopes access, DesignRights rights, TimeProvider clock)
    : ICommandHandler<SaveDesignCommand, Result<PostDesignDto>>
{
    public async ValueTask<Result<PostDesignDto>> Handle(SaveDesignCommand command, CancellationToken ct)
    {
        var whole = DesignResults.CheckViews(command.Views);
        if (!whole.IsSuccess) return whole.As<PostDesignDto>();
        return await DesignEdits.EditAsync(designs, access, rights, ContentDesignerPermissions.Arrange, command.PostId, command.Version,
            (design, me) => design.ReplaceDraft(command.Views, me, clock.GetUtcNow()), ct,
            guard: (design, post) => BlockRights.RefuseAsync(rights, post, BlockRights.Of(design.Draft), BlockRights.Of(command.Views), ct));
    }
}

/// <summary>Arrange one view.</summary>
public sealed record ArrangeViewCommand(int PostId, ViewKind View, int Version, ViewDesign Design) : ICommand<Result<PostDesignDto>>, IChangesDesign;

public sealed class ArrangeViewHandler(IRepository<PostDesign> designs, IAccessScopes access, DesignRights rights, TimeProvider clock)
    : ICommandHandler<ArrangeViewCommand, Result<PostDesignDto>>
{
    public async ValueTask<Result<PostDesignDto>> Handle(ArrangeViewCommand command, CancellationToken ct)
    {
        if (!ViewDesign.IsComplete(command.Design))
            return Result<PostDesignDto>.Invalid(new ValidationError("design", Texts.T("Send the view's design, with whole regions and placements.")));
        return await DesignEdits.EditAsync(designs, access, rights, ContentDesignerPermissions.Arrange, command.PostId, command.Version,
            (design, me) => design.Arrange(command.View, command.Design, me, clock.GetUtcNow()), ct,
            guard: (design, post) => BlockRights.RefuseAsync(rights, post, [(command.View.Key(), design.Draft[command.View].AllPlacements)],
                [(command.View.Key(), command.Design.AllPlacements)], ct));
    }
}

/// <summary>Take a document template's views (all, or the ones named) into the draft.</summary>
public sealed record ApplyTemplateCommand(int PostId, int Version, int TemplateId, IReadOnlyList<ViewKind>? Views = null) : ICommand<Result<PostDesignDto>>, IChangesDesign;

public sealed class ApplyTemplateHandler(IRepository<PostDesign> designs, IReadRepository<DocumentTemplate> templates, IAccessScopes access,
    DesignRights rights, TimeProvider clock)
    : ICommandHandler<ApplyTemplateCommand, Result<PostDesignDto>>
{
    public async ValueTask<Result<PostDesignDto>> Handle(ApplyTemplateCommand command, CancellationToken ct)
    {
        if (await templates.FirstOrDefaultAsync(new DocumentTemplateByIdSpec(command.TemplateId), ct) is not { } template)
            return Result<PostDesignDto>.NotFound(TemplateResults.NoDocumentTemplate(command.TemplateId));
        return await DesignEdits.EditAsync(designs, access, rights, ContentDesignerPermissions.Arrange, command.PostId, command.Version,
            (design, me) => design.ApplyTemplate(template.Id, template.Kind, template.Views, command.Views, me, clock.GetUtcNow()), ct);
    }
}

/// <summary>
/// Publish the draft, while the newsroom workflow lets it (<see cref="PublishGate"/>): every check runs first against the post as it is now, and any error is a 409 that lists them.
/// The design then pins the revision of each content the checks saw and moves to the post's kind version.
/// </summary>
public sealed record PublishDesignCommand(int PostId, int Version, string? Culture = null) : ICommand<Result<PostDesignDto>>, IChangesDesign;

public sealed class PublishDesignHandler(IRepository<PostDesign> designs, IContentApi content, DesignWorkbench workbench, IAccessScopes access,
    DesignRights rights, PublishGate gate, DesignEvents events, TimeProvider clock)
    : ICommandHandler<PublishDesignCommand, Result<PostDesignDto>>
{
    public async ValueTask<Result<PostDesignDto>> Handle(PublishDesignCommand command, CancellationToken ct) =>
        await DesignResults.Calling<PostDesignDto>(async () =>
        {
            if (access.UserId is not { Length: > 0 } me) return Result<PostDesignDto>.Unauthorized(Texts.T("Sign in first."));
            if (await designs.FirstOrDefaultAsync(new DesignByPostSpec(command.PostId), ct) is not { } design)
                return Result<PostDesignDto>.NotFound(DesignResults.NoDesign(command.PostId));
            var found = await content.GetPostAsync(command.PostId, ct);
            var allowed = await rights.RequireAsync(ContentDesignerPermissions.Publish, command.PostId, found, ct);
            if (!allowed.IsSuccess) return allowed.As<PostDesignDto>();
            if (design.Version != command.Version)
                return Result<PostDesignDto>.Conflict(DesignResults.Stale(Texts.T("The design of post {0}", command.PostId), design.Version, command.Version));
            if (found is not { } post)
                return Result<PostDesignDto>.NotFound(DesignResults.NoPost(command.PostId));
            var workflow = await gate.EvaluateAsync(command.PostId, ct);
            if (!workflow.Allows)
                return workflow.Status == PublishGateStatuses.Unknown
                    ? Result<PostDesignDto>.Unavailable(workflow.Message!)
                    : Result<PostDesignDto>.Conflict(workflow.Message!);

            var problems = await workbench.CheckAsync(design.Draft, post.KindVersion, post, null, command.Culture, ct);
            if (problems.HasErrors())
                return Result<PostDesignDto>.Conflict([.. problems.Where(p => p.Severity == ProblemSeverity.Error)
                    .Select(p => $"{(p.View is { } v ? v.Key() + ": " : "")}{p.Message}")]);

            // What the public page applies the value rules with while DynamicFields cannot be read.
            var live = await LiveDocumentAsync(post.PublicId, ct);
            if (await workbench.FieldsToKeepAsync(design.PublishedFields, post.Document, live, ct) is not { } fields)
                return Result<PostDesignDto>.Unavailable(Texts.T("The design cannot be published now: the rules of its fields could not be read. Try again later."));
            // The displays its blocks show through, as they are now. Without a default display there is a block renderer to
            // fall back on; a display a block names was chosen for it.
            var displays = await workbench.DisplaysToKeepAsync(design.Draft, fields, post, live, ct);
            if (displays.NamedUnread)
                return Result<PostDesignDto>.Unavailable(Texts.T("The design cannot be published now: a display one of its blocks names could not be read. Try again later."));
            var outputs = await workbench.OutputsAsync(design.Draft, post, fields, displays.Displays, ct);
            var now = clock.GetUtcNow();
            design.Follow(post.Kind);
            design.Rebase(post.KindVersion, me, now);
            design.Publish(
                post.Contents.ToDictionary(c => c.ContentId, c => c.Revision, StringComparer.Ordinal),
                post.Contents.ToDictionary(c => c.ContentId, c => c.NodeId, StringComparer.Ordinal),
                me, now, fields, displays.Displays);
            var adSlots = await workbench.AdSlotsAsync(design.Draft, outputs, ct);
            events.Published(design, post, now, outputs, adSlots); // in the outbox of the same save
            await designs.UpdateAsync(design, ct);
            return PostDesignDto.From(design);
        });

    /// <summary>The document Content serves readers now; none when the post is not published or Content does not say.</summary>
    private async Task<JsonElement> LiveDocumentAsync(string publicId, CancellationToken ct)
    {
        try { return (await content.GetPublishedAsync(publicId, null, ct))?.Document ?? default; }
        catch (ExternalApiException) { return default; }
    }
}

/// <summary>Take the published design down; the public pages answer 404 until it is published again.</summary>
public sealed record UnpublishDesignCommand(int PostId, int Version) : ICommand<Result<PostDesignDto>>;

public sealed class UnpublishDesignHandler(IRepository<PostDesign> designs, IAccessScopes access, DesignRights rights, DesignEvents events,
    TimeProvider clock)
    : ICommandHandler<UnpublishDesignCommand, Result<PostDesignDto>>
{
    public ValueTask<Result<PostDesignDto>> Handle(UnpublishDesignCommand command, CancellationToken ct) =>
        DesignEdits.EditAsync(designs, access, rights, ContentDesignerPermissions.Publish, command.PostId, command.Version,
            (design, me, post) =>
            {
                var now = clock.GetUtcNow();
                design.Unpublish(me, now);
                events.Withdrawn(design, post, now);
            }, ct);
}

/// <summary>Delete a post's design (and its published state).</summary>
public sealed record DeleteDesignCommand(int PostId, int Version) : ICommand<Result>;

public sealed class DeleteDesignHandler(IRepository<PostDesign> designs, DesignRights rights, DesignEvents events, TimeProvider clock)
    : ICommandHandler<DeleteDesignCommand, Result>
{
    public async ValueTask<Result> Handle(DeleteDesignCommand command, CancellationToken ct)
    {
        if (await designs.FirstOrDefaultAsync(new DesignByPostSpec(command.PostId), ct) is not { } design)
            return Result.NotFound(DesignResults.NoDesign(command.PostId));
        var (allowed, post) = await rights.RequireAndReadAsync(ContentDesignerPermissions.Arrange, command.PostId, ct);
        if (!allowed.IsSuccess) return allowed;
        if (design.Version != command.Version)
            return Result.Conflict(DesignResults.Stale(Texts.T("The design of post {0}", command.PostId), design.Version, command.Version));
        if (design.Published is not null) events.Deleted(design, post, clock.GetUtcNow());
        await designs.DeleteAsync(design, ct);
        return Result.NoContent();
    }
}

internal static class DesignEdits
{
    /// <summary>Load, check the caller, their right on the post and the version, change through the aggregate, save.</summary>
    public static async ValueTask<Result<PostDesignDto>> EditAsync(IRepository<PostDesign> designs, IAccessScopes access, DesignRights rights,
        string permission, int postId, int version, Action<PostDesign, string> change, CancellationToken ct, Func<Result?>? refuse = null,
        string? also = null, Func<PostDesign, ContentPost?, ValueTask<Result?>>? guard = null) =>
        await EditAsync(designs, access, rights, permission, postId, version, (design, me, _) => change(design, me), ct, refuse, also, guard);

    /// <summary>
    /// As above, for a change that also needs the post as Content showed it (null: it showed none). <paramref name="refuse"/>
    /// asked after the change: a failure it returns is answered, and nothing is saved.
    /// </summary>
    public static async ValueTask<Result<PostDesignDto>> EditAsync(IRepository<PostDesign> designs, IAccessScopes access, DesignRights rights,
        string permission, int postId, int version, Action<PostDesign, string, ContentPost?> change, CancellationToken ct, Func<Result?>? refuse = null,
        string? also = null, Func<PostDesign, ContentPost?, ValueTask<Result?>>? guard = null)
    {
        if (access.UserId is not { Length: > 0 } me) return Result<PostDesignDto>.Unauthorized(Texts.T("Sign in first."));
        if (await designs.FirstOrDefaultAsync(new DesignByPostSpec(postId), ct) is not { } design)
            return Result<PostDesignDto>.NotFound(DesignResults.NoDesign(postId));
        var (allowed, post) = await rights.RequireAndReadAsync(permission, postId, ct);
        if (!allowed.IsSuccess) return allowed.As<PostDesignDto>();
        // A new studio permission the change needs too (the view commands: contentdesigner.views), on the post's scopes.
        if (also is not null && await rights.RequireHeldAsync(also, post, ct) is { IsSuccess: false } refusedAlso) return refusedAlso.As<PostDesignDto>();
        if (design.Version != version)
            return Result<PostDesignDto>.Conflict(DesignResults.Stale(Texts.T("The design of post {0}", postId), design.Version, version));
        // The rights of the blocks the change touches (a block template that asks for a permission), asked before anything changes.
        if (guard is not null && await guard(design, post) is { IsSuccess: false } guarded) return guarded.As<PostDesignDto>();
        if (post is not null) design.Follow(post.Kind);
        change(design, me, post);
        if (refuse?.Invoke() is { IsSuccess: false } refused) return refused.As<PostDesignDto>();
        await designs.UpdateAsync(design, ct);
        return PostDesignDto.From(design);
    }
}
