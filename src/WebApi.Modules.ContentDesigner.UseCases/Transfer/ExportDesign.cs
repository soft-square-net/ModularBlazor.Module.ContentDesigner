using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate.Specifications;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.TemplateAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.TemplateAggregate.Specifications;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Templates;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Transfer;

/// <summary>The file (<see cref="DesignFile"/> as JSON), and the displays it names but could not take along.</summary>
public sealed record DesignExportDto(JsonElement File, IReadOnlyList<DisplayNotExported> MissingDisplays);

/// <summary>A document template as a file.</summary>
public sealed record ExportDocumentTemplateQuery(int Id) : IQuery<Result<DesignExportDto>>;

public sealed class ExportDocumentTemplateHandler(IReadRepository<DocumentTemplate> templates, IReadRepository<BlockTemplate> blockTemplates,
    IDisplaysApi displays, TimeProvider clock) : IQueryHandler<ExportDocumentTemplateQuery, Result<DesignExportDto>>
{
    public async ValueTask<Result<DesignExportDto>> Handle(ExportDocumentTemplateQuery query, CancellationToken ct) =>
        await DesignResults.Calling<DesignExportDto>(async () =>
        {
            if (await templates.FirstOrDefaultAsync(new DocumentTemplateByIdSpec(query.Id), ct) is not { } template)
                return Result<DesignExportDto>.NotFound(TemplateResults.NoDocumentTemplate(query.Id));
            return await DesignExport.BuildAsync(new DesignFile
            {
                Type = DesignFile.TemplateType,
                Name = template.Name,
                Description = template.Description,
                Kind = new(template.Kind, template.KindVersion)
            }, template.Views, null, blockTemplates, displays, clock, ct);
        });
}

/// <summary>A post's draft design as a file.</summary>
public sealed record ExportPostDesignQuery(int PostId) : IQuery<Result<DesignExportDto>>;

public sealed class ExportPostDesignHandler(IReadRepository<PostDesign> designs, IContentApi content, IReadRepository<BlockTemplate> blockTemplates,
    IDisplaysApi displays, TimeProvider clock) : IQueryHandler<ExportPostDesignQuery, Result<DesignExportDto>>
{
    public async ValueTask<Result<DesignExportDto>> Handle(ExportPostDesignQuery query, CancellationToken ct) =>
        await DesignResults.Calling<DesignExportDto>(async () =>
        {
            if (await designs.FirstOrDefaultAsync(new DesignByPostSpec(query.PostId), ct) is not { } design)
                return Result<DesignExportDto>.NotFound(DesignResults.NoDesign(query.PostId));
            // Content shows the post only to those who may see it: exporting needs no more than reading it.
            if (await content.GetPostAsync(query.PostId, ct) is not { } post)
                return Result<DesignExportDto>.NotFound(DesignResults.NoPost(query.PostId));
            return await DesignExport.BuildAsync(new DesignFile
            {
                Type = DesignFile.DesignType,
                Name = post.Title,
                Kind = new(design.Kind, design.KindVersion)
            }, design.Draft, post, blockTemplates, displays, clock, ct);
        });
}

/// <summary>Fills a design file: its views, the contents they place, their block templates and the displays they use.</summary>
public static class DesignExport
{
    /// <summary>The post's contents by id, each with its place among the contents of its field.</summary>
    public static IReadOnlyDictionary<string, DesignFileContent> ContentRefs(ContentPost post) =>
        post.Contents.GroupBy(c => c.FieldKey, StringComparer.Ordinal)
            .SelectMany(g => g.OrderBy(c => c.Order).ThenBy(c => c.ContentId, StringComparer.Ordinal)
                .Select((c, i) => new DesignFileContent(c.ContentId, c.FieldKey, i)))
            .GroupBy(c => c.Id, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

    internal static async Task<DesignExportDto> BuildAsync(DesignFile header, DesignViews views, ContentPost? post,
        IReadRepository<BlockTemplate> blockTemplates, IDisplaysApi displays, TimeProvider clock, CancellationToken ct)
    {
        var placements = ViewKinds.All.SelectMany(v => views[v].AllPlacements).ToList();

        var ids = placements.Select(p => p.BlockTemplateId).OfType<int>().Distinct().ToList();
        var templates = ids.Count == 0 ? [] : await blockTemplates.ListAsync(new BlockTemplatesByIdsSpec(ids), ct);
        var keys = new Dictionary<int, string>();
        var taken = new HashSet<string>(StringComparer.Ordinal);
        var files = new List<DesignFileBlockTemplate>();
        foreach (var t in templates.OrderBy(t => t.Id))
        {
            var key = $"{t.FieldKey}/{t.View.Key()}/{t.Name}";
            for (var n = 2; !taken.Add(key); n++) key = $"{t.FieldKey}/{t.View.Key()}/{t.Name}#{n}";
            keys[t.Id] = key;
            files.Add(new(key, t.Name, t.FieldKey, t.View, t.PartOrder, t.HiddenParts, t.Tokens,
                t.ContentJson is null ? null : JsonSerializer.Deserialize<JsonElement>(t.ContentJson)));
        }

        DesignFileView View(ViewDesign view) => view.LinkedTo is { } linked
            ? new(InheritsFrom: linked, Mode: ViewMode.Linked, Base: linked)
            : new(view.AllRegions, [.. view.AllPlacements.Select(p => new DesignFilePlacement(p.Part, p.RegionId, p.Order, p.Hidden, p.Span,
                p.Tokens, p.BlockTemplateId is { } id ? keys.GetValueOrDefault(id) : null, p.Display, p.Nodes, p.Block))],
                Mode: ViewMode.Own, Base: view.Base);

        var contents = new List<DesignFileContent>();
        var wanted = new HashSet<DisplayName>();
        if (views.Format is { } page) wanted.Add(new(header.Kind!.Key, page));
        if (post is not null)
        {
            var refs = ContentRefs(post);
            contents = [.. placements.Select(p => PartRef.Parse(p.Part)).Where(p => p.Kind == PartKind.Content).Select(p => p.Key)
                .Distinct(StringComparer.Ordinal).Where(refs.ContainsKey).Select(id => refs[id])];
            // Every block of the post shows through its field's display: a placed one, else the default.
            foreach (var (field, _) in DesignWorkbench.BlockFields(post.Document))
                if (field.Length > 0) wanted.Add(new(field, DisplayKeys.Default));
            foreach (var c in post.Contents) wanted.Add(new(c.FieldKey, DisplayKeys.Default));
            foreach (var p in placements)
                if (p.Display is { } display && PartRef.Parse(p.Part) is { Kind: PartKind.Content } part && refs.TryGetValue(part.Key, out var c))
                    wanted.Add(new(c.Field, display));
        }
        foreach (var t in templates) wanted.Add(new(t.FieldKey, DisplayKeys.Default));

        JsonElement? bundle = null;
        IReadOnlyList<DisplayNotExported> missing = [];
        if (wanted.Count > 0)
        {
            var answer = await displays.ExportAsync([.. wanted.OrderBy(d => d.Field, StringComparer.Ordinal).ThenBy(d => d.Key, StringComparer.Ordinal)], ct);
            bundle = answer.Bundle;
            // A field without a 'default' display shows its starter layout, here as there: nothing is missing.
            missing = [.. answer.Missing.Where(m => !(m.Key == DisplayKeys.Default && m.Reason == "not-found"))];
        }

        var file = header with
        {
            Format = DesignFile.FormatName,
            FormatVersion = DesignFile.CurrentVersion,
            Views = new(View(views.Mobile), View(views.Tablet), View(views.Desktop), View(views.Amp)),
            PageDisplay = views.Format,
            Contents = contents,
            BlockTemplates = files,
            Displays = bundle,
            ExportedAt = clock.GetUtcNow()
        };
        return new DesignExportDto(file.ToJson(), missing);
    }
}
