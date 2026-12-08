using soft.square.net.WebApi.Modules.ContentDesigner.Core;
using System.Text.Json.Serialization;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.TemplateAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;

// The one-time migration of raw page colors to theme tokens (2026-12-08, Q4 (a): colors are theme tokens only).
//
// - Every stored `color` (#rgb / #rrggbb) on a placement or a node becomes `foreground`: the nearest theme color of the
//   light palette (PageColors). A target that already has a foreground keeps it and loses the raw color.
// - Every `color-dark` is dropped: a theme token follows the dark theme by itself.
// - Post designs (draft and published) and document templates. Revisions stay as they were (history); restoring one
//   maps its colors the same way.
// - Idempotent: a second run finds nothing. dryRun=true only reports.
// - A content placement (the whole block) now holding `foreground` is checked against its field's styles as any token:
//   the report marks those (`checkFieldStyles`), and the design's Problems panel says when the field doesn't allow it.

/// <summary>Where a color was: a post design's draft or published state, or a document template.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ColorOwnerKind>))]
public enum ColorOwnerKind
{
    DesignDraft,
    DesignPublished,
    DocumentTemplate
}

/// <summary>
/// One color the migration moved. <c>CheckFieldStyles</c>: a whole content now sets <c>foreground</c>, which its field's
/// styles may not allow (the Problems panel says). <c>CheckByEye</c>: the theme color is far from the raw one (ΔE over 25).
/// </summary>
public sealed record PageColorMoveDto(ColorOwnerKind Owner, int OwnerId, int? PostId, string View, string Part, string? Node,
    string Token, string Hex, string Outcome, string? To, double? Distance, bool CheckFieldStyles, bool CheckByEye);

/// <summary>What the migration moved (or, on a dry run, would move).</summary>
public sealed record PageColorMigrationReport(bool DryRun, int Designs, int DocumentTemplates, int Mapped, int Kept, int Dropped,
    IReadOnlyList<PageColorMoveDto> Moves);

/// <summary>Maps every stored raw page color to the nearest theme token; dryRun only reports.</summary>
public sealed record MigratePageColorsCommand(bool DryRun = false) : ICommand<Result<PageColorMigrationReport>>;

public sealed class MigratePageColorsHandler(IRepository<PostDesign> designs, IRepository<DocumentTemplate> documents,
    IAccessScopes access, TimeProvider clock)
    : ICommandHandler<MigratePageColorsCommand, Result<PageColorMigrationReport>>
{
    public async ValueTask<Result<PageColorMigrationReport>> Handle(MigratePageColorsCommand command, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me) return Result<PageColorMigrationReport>.Unauthorized(Texts.T("Sign in first."));
        var now = clock.GetUtcNow();
        var moves = new List<PageColorMoveDto>();
        var (designCount, templateCount) = (0, 0);

        foreach (var design in (await designs.ListAsync(ct)).OrderBy(d => d.Id))
        {
            IReadOnlyList<ColorMove> draft, published;
            if (command.DryRun)
            {
                draft = PageColors.Migrate(design.Draft).Moves;
                published = design.Published is { } p ? PageColors.Migrate(p.Views).Moves : [];
            }
            else (draft, published) = design.MigrateColors(me, now);
            if (draft.Count == 0 && published.Count == 0) continue;
            designCount++;
            moves.AddRange(draft.Select(m => Dto(m, ColorOwnerKind.DesignDraft, design.Id, design.PostId)));
            moves.AddRange(published.Select(m => Dto(m, ColorOwnerKind.DesignPublished, design.Id, design.PostId)));
            if (!command.DryRun) await designs.UpdateAsync(design, ct);
        }

        foreach (var template in (await documents.ListAsync(ct)).OrderBy(t => t.Id))
        {
            var (views, found) = PageColors.Migrate(template.Views);
            if (found.Count == 0) continue;
            templateCount++;
            moves.AddRange(found.Select(m => Dto(m, ColorOwnerKind.DocumentTemplate, template.Id, null)));
            if (command.DryRun) continue;
            template.Edit(template.Name, template.Description, views, now);
            await documents.UpdateAsync(template, ct);
        }

        return new PageColorMigrationReport(command.DryRun, designCount, templateCount,
            moves.Count(m => m.Outcome == PageColors.Mapped), moves.Count(m => m.Outcome == PageColors.Kept),
            moves.Count(m => m.Outcome == PageColors.Dropped), moves);
    }

    private static PageColorMoveDto Dto(ColorMove m, ColorOwnerKind owner, int id, int? postId) =>
        new(owner, id, postId, m.View.Key(), m.Part, m.Node, m.Token, m.Hex, m.Outcome, m.To, m.Distance,
            CheckFieldStyles: m.Outcome == PageColors.Mapped && m.Node is null && m.Part.StartsWith("content:", StringComparison.Ordinal),
            CheckByEye: m.Distance > PageColors.Far);
}
