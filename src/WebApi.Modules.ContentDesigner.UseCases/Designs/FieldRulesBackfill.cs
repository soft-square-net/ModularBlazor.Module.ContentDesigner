using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate.Specifications;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;

// The backfill for designs published before their field versions were kept (PostDesign.PublishedFields). Until a design
// has them, its public page shows what a "show when" rule hides whenever DynamicFields cannot be read.
//
// - It does for each published design what publishing it again would do for the rules, and nothing else: no new
//   publication, revision, event or design version, so an editor's open studio is not disturbed.
// - A design gets all the field versions of the post readers get, or none: with only some kept, the public page would
//   leave out or refuse what it has no rules for.
// - Idempotent, in batches by design id. dryRun only reports.

/// <summary>A published design the backfill left as it was, and why.</summary>
public sealed record FieldRulesSkipDto(int PostId, string Reason);

/// <summary>
/// One batch of the backfill. <c>Updated</c>: designs that got field rules (on a dry run: that would). <c>UpToDate</c>:
/// designs that had them already. <c>Next</c>: the next batch's <c>after</c>; null when this was the last.
/// </summary>
public sealed record FieldRulesBackfillReport(bool DryRun, int Updated, int UpToDate, IReadOnlyList<FieldRulesSkipDto> Skipped, int? Next);

/// <summary>Keeps the field versions with the published designs after <see cref="After"/> (a design id), <see cref="Limit"/> at a time.</summary>
public sealed record BackfillFieldRulesCommand(bool DryRun = false, int After = 0, int Limit = 100) : ICommand<Result<FieldRulesBackfillReport>>;

public sealed class BackfillFieldRulesHandler(IReadRepository<PostDesign> designs, IPublishedFieldsStore store, IContentApi content,
    DesignWorkbench workbench, IAccessScopes access, DesignRights rights)
    : ICommandHandler<BackfillFieldRulesCommand, Result<FieldRulesBackfillReport>>
{
    public async ValueTask<Result<FieldRulesBackfillReport>> Handle(BackfillFieldRulesCommand command, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 }) return Result<FieldRulesBackfillReport>.Unauthorized(Texts.T("Sign in first."));
        if (command.After < 0 || command.Limit is < 1 or > 500)
            return Result<FieldRulesBackfillReport>.Invalid(new ValidationError(nameof(command.Limit), Texts.T("The batch is 1 to 500 designs, after a design id of 0 or more.")));

        var batch = await designs.ListAsync(new PublishedDesignsAfterSpec(command.After, command.Limit), ct);
        var (updated, upToDate) = (0, 0);
        var skipped = new List<FieldRulesSkipDto>();
        foreach (var design in batch)
        {
            try
            {
                var (changed, reason) = await KeepAsync(design, command.DryRun, ct);
                if (reason is not null) skipped.Add(new FieldRulesSkipDto(design.PostId, reason));
                else if (changed) updated++;
                else upToDate++;
            }
            // No answer at all: asking again for every other design would only wait for each in turn.
            catch (ExternalApiException e) when (e.Status is null)
            {
                return Result<FieldRulesBackfillReport>.Unavailable(Texts.T("{0} cannot be reached. What was done is kept: run this again when it answers.", e.Service));
            }
            catch (ExternalApiException e)
            {
                skipped.Add(new FieldRulesSkipDto(design.PostId, Texts.T("Content could not be read: {0}", e.Detail)));
            }
        }
        return new FieldRulesBackfillReport(command.DryRun, updated, upToDate, skipped,
            batch.Count == command.Limit ? batch[^1].Id : null);
    }

    /// <summary>One design: whether it got field versions it did not have, or why it could not.</summary>
    private async Task<(bool Changed, string? Reason)> KeepAsync(PostDesign design, bool dryRun, CancellationToken ct)
    {
        var post = await content.GetPostAsync(design.PostId, ct);
        var allowed = await rights.RequireAsync(ContentDesignerPermissions.Publish, design.PostId, post, ct);
        if (!allowed.IsSuccess) return (false, string.Join(' ', allowed.Errors));

        // The page is made from the version readers get, so that one's fields must be read; the working copy's are kept
        // for when it goes live. A post that is not live now can go live under this design as it is.
        var live = (await content.GetPublishedAsync(design.PublicId, null, ct))?.Document;
        var working = post?.Document ?? default;
        var (needed, also) = live is { ValueKind: JsonValueKind.Object } served ? (served, working) : (working, default(JsonElement));
        if (needed.ValueKind != JsonValueKind.Object) return (false, Texts.T("Content has no document for the post."));

        var (fields, problem) = await workbench.FieldsToBackfillAsync(design.PublishedFields, needed, also, ct);
        if (problem is not null) return (false, problem);
        if (design.PublishedFields is { } before && before.Count == fields.Count
            && before.Zip(fields).All(pair => JsonElement.DeepEquals(pair.First, pair.Second))) return (false, null);
        if (dryRun) return (true, null);

        return await store.TryKeepAsync(design.Id, design.PublishedVersion, fields, ct)
            ? (true, null)
            : (false, Texts.T("The design was changed while this ran. Run this again."));
    }
}
