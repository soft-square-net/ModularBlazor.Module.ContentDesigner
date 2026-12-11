using soft.square.net.WebApi.Modules.ContentDesigner.Core;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate.Specifications;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.TemplateAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.TemplateAggregate.Specifications;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Transfer;

/// <summary>What an import's item is about (<see cref="DesignImportItem.Area"/>).</summary>
public static class ImportAreas
{
    /// <summary>The file as a whole, or its kind.</summary>
    public const string File = "file";
    /// <summary>The document template or post design the import writes.</summary>
    public const string Target = "target";
    /// <summary>A part, region, token or view of the arrangement.</summary>
    public const string Part = "part";
    public const string Display = "display";
    public const string BlockTemplate = "block-template";
}

/// <summary>What happens to it (<see cref="DesignImportItem.Action"/>).</summary>
public static class ImportActions
{
    public const string Create = "create";
    public const string Update = "update";
    /// <summary>This tenant has the same already.</summary>
    public const string Same = "same";
    /// <summary>A collision: this tenant's is kept.</summary>
    public const string Keep = "keep";
    /// <summary>A collision: replaced by the file's.</summary>
    public const string Replace = "replace";
    /// <summary>A collision: the file's comes in beside it, under another name.</summary>
    public const string Copy = "copy";
    /// <summary>Left out of the arrangement.</summary>
    public const string Unplaced = "unplaced";
    /// <summary>The import cannot be applied (or, for a display, it cannot come in).</summary>
    public const string Blocked = "blocked";
}

public sealed record DesignImportItem(string Area, string Key, string Action, bool Collision = false, string? Detail = null, string? View = null,
    string? Field = null);

/// <summary>
/// What an import would do, or did. <see cref="Stamp"/> goes back with the apply: if the tenant changed since, the apply is
/// refused (409) and nothing is saved.
/// </summary>
public sealed record DesignImportDto(bool CanApply, bool Applied, string Stamp, string Type, string Name, string Kind,
    IReadOnlyList<DesignImportItem> Items, int? TemplateId = null, PostDesignDto? Design = null);

/// <summary>Where a file goes: a post's design (<see cref="PostId"/>), or a document template.</summary>
public sealed record DesignImportTarget(int? PostId = null);

/// <summary>The choices on the collisions: everything not named here is kept (a template of the same name: copied).</summary>
public sealed record DesignImportChoices(IReadOnlyList<DisplayName>? ReplaceDisplays = null, IReadOnlyList<string>? CopyBlockTemplates = null,
    bool ReplaceTemplate = false, string? Name = null);

/// <summary>The preview of an import: nothing is saved.</summary>
public sealed record PreviewImportQuery(JsonElement File, DesignImportTarget Target, DesignImportChoices? Choices = null)
    : IQuery<Result<DesignImportDto>>;

public sealed class PreviewImportHandler(DesignImporter importer) : IQueryHandler<PreviewImportQuery, Result<DesignImportDto>>
{
    public async ValueTask<Result<DesignImportDto>> Handle(PreviewImportQuery query, CancellationToken ct) =>
        await importer.PreviewAsync(query, ct);
}

/// <summary>Apply an import as previewed (<paramref name="Stamp"/>): all of it, or nothing.</summary>
public sealed record ImportDesignCommand(JsonElement File, DesignImportTarget Target, string Stamp, DesignImportChoices? Choices = null)
    : ICommand<Result<DesignImportDto>>;

public sealed class ImportDesignHandler(DesignImporter importer) : ICommandHandler<ImportDesignCommand, Result<DesignImportDto>>
{
    public async ValueTask<Result<DesignImportDto>> Handle(ImportDesignCommand command, CancellationToken ct) =>
        await importer.ApplyAsync(command, ct);
}

/// <summary>Plans an import and applies the plan. The preview and the apply run the same planning.</summary>
public sealed class DesignImporter(
    IRepository<PostDesign> designs,
    IRepository<DocumentTemplate> templates,
    IRepository<BlockTemplate> blockTemplates,
    IContentApi content,
    IFieldsApi fields,
    IDisplaysApi displays,
    IAccessScopes access,
    DesignRights rights,
    ITransferTransaction transaction,
    DesignRevisionRetention retention,
    TimeProvider clock)
{
    /// <summary>DynamicFields' right to write displays: without it the file's displays stay behind.</summary>
    public const string DisplaysPermission = "dynamicfields.displays";

    /// <summary>A planned import (configuration packs plan templates with it too).</summary>
    internal sealed class Plan
    {
        public required DesignImportDto Dto { get; init; }
        public required DesignFile File { get; init; }
        /// <summary>The views to save, given each file block template key's id here.</summary>
        public required Func<IReadOnlyDictionary<string, int>, DesignViews> Views { get; init; }
        public required IReadOnlyList<(DesignFileBlockTemplate Source, string Name)> NewBlockTemplates { get; init; }
        public required IReadOnlyDictionary<string, int> ExistingBlockTemplates { get; init; }
        public required IReadOnlyList<DisplayImportAnswer> Displays { get; init; }
        public ContentPost? Post { get; init; }
        public int KindVersion { get; init; }
        public int? ReplaceTemplateId { get; init; }
    }

    internal sealed record ViewPlan(DesignFileView Source, List<Region> Regions, List<(Placement Placement, string? Block)> Placements);

    public async Task<Result<DesignImportDto>> PreviewAsync(PreviewImportQuery query, CancellationToken ct) =>
        await DesignResults.Calling<DesignImportDto>(async () =>
        {
            var plan = await PlanAsync(query.File, query.Target, query.Choices, ct);
            return plan.IsSuccess ? Result<DesignImportDto>.Success(plan.Value.Dto) : Failed(plan);
        });

    public async Task<Result<DesignImportDto>> ApplyAsync(ImportDesignCommand command, CancellationToken ct) =>
        await DesignResults.Calling<DesignImportDto>(async () =>
        {
            var planned = await PlanAsync(command.File, command.Target, command.Choices, ct);
            if (!planned.IsSuccess) return Failed(planned);
            var plan = planned.Value;
            var me = access.UserId!;
            if (!plan.Dto.CanApply)
                return Result<DesignImportDto>.Invalid([.. plan.Dto.Items.Where(i => i is { Area: ImportAreas.File, Action: ImportActions.Blocked })
                    .Select(i => new ValidationError("file", i.Detail ?? i.Key))]);
            if (plan.Dto.Stamp != command.Stamp)
                return Result<DesignImportDto>.Conflict(Texts.T("Something changed since the preview; preview the import again."));

            // A file that adds, changes or drops a block whose template asks for a permission (ads.place) needs it, as saving the
            // same design does (BlockRights): importing must not be the way round the right (ads slots plan, A2-4).
            if (plan.Post is { } target)
            {
                var current = await designs.FirstOrDefaultAsync(new DesignByPostSpec(target.Id), ct);
                var refusal = await BlockRights.RefuseAsync(rights, target, current is null ? [] : BlockRights.Of(current.Draft),
                    BlockRights.Of(plan.Views(plan.ExistingBlockTemplates)), ct);
                if (refusal is { } refused) return Result<DesignImportDto>.Forbidden([.. refused.Errors]);
            }

            // DynamicFields first: it saves all its displays or none. If this module's save then fails, the displays it
            // created are removed again (a replaced draft stays a draft: readers never saw it).
            IReadOnlyList<DisplayImportAnswer> done = [];
            if (plan.Displays.Any(d => d.Action is ImportActions.Create or ImportActions.Replace))
                done = await displays.ImportAsync(plan.File.Displays!.Value, dryRun: false, command.Choices?.ReplaceDisplays ?? [],
                    [.. plan.Displays.Select(d => new DisplayVersion(d.Field, d.Key, d.Version))], ct);

            (int? TemplateId, PostDesignDto? Design) saved;
            try
            {
                saved = await transaction.RunAsync(token => SaveAsync(plan, me, token), ct);
            }
            catch
            {
                foreach (var created in done.Where(d => d.Action == ImportActions.Create))
                    try { await displays.DeleteAsync(created.Field, created.Key, created.Version, CancellationToken.None); }
                    catch (ExternalApiException) { /* The first failure is the one to report. */ }
                throw;
            }
            if (saved.Design is { } design) await retention.PruneAsync(design.Id, ct);
            return Result<DesignImportDto>.Success(plan.Dto with { Applied = true, TemplateId = saved.TemplateId, Design = saved.Design });
        });

    private static Result<DesignImportDto> Failed(Result<Plan> plan) => plan.Status switch
    {
        ResultStatus.Unauthorized => Result<DesignImportDto>.Unauthorized([.. plan.Errors]),
        ResultStatus.Forbidden => Result<DesignImportDto>.Forbidden([.. plan.Errors]),
        ResultStatus.NotFound => Result<DesignImportDto>.NotFound([.. plan.Errors]),
        ResultStatus.Invalid => Result<DesignImportDto>.Invalid([.. plan.ValidationErrors]),
        _ => Result<DesignImportDto>.Error(new ErrorList([.. plan.Errors]))
    };

    internal async Task<Result<Plan>> PlanAsync(JsonElement json, DesignImportTarget? target, DesignImportChoices? choices, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 }) return Result<Plan>.Unauthorized(Texts.T("Sign in first."));
        var (file, refusal) = DesignFile.Read(json);
        if (file is null) return Result<Plan>.Invalid(new ValidationError("file", refusal));
        choices ??= new();
        var postId = target?.PostId;
        var kind = PostKindKeys.Normalize(file.Kind!.Key);
        var items = new List<DesignImportItem>();
        var state = new StringBuilder(); // what the apply must find unchanged
        var canTemplates = await access.HasPermissionAsync(ContentDesignerPermissions.Templates, ct);
        var blocked = false;
        void Block(string detail)
        {
            blocked = true;
            items.Add(new(ImportAreas.File, kind, ImportActions.Blocked, Detail: detail));
        }

        // ── where it goes ──
        ContentPost? post = null;
        PostDesign? design = null;
        var kindVersion = 0;
        HashSet<string>? values = null;
        if (postId is { } id)
        {
            post = await content.GetPostAsync(id, ct);
            if (post is null) return Result<Plan>.NotFound(DesignResults.NoPost(id));
            var allowed = await rights.RequireAsync(ContentDesignerPermissions.Arrange, id, post, ct);
            if (!allowed.IsSuccess) return Result<Plan>.Forbidden([.. allowed.Errors]);
            design = await designs.FirstOrDefaultAsync(new DesignByPostSpec(id), ct);
            var postKind = PostKindKeys.Normalize(post.Kind);
            kindVersion = post.KindVersion;
            if (postKind != kind) Block(Texts.T("The file is for '{0}', the post is a '{1}'.", kind, postKind));
            if (await fields.GetFieldVersionAsync(post.DocumentField, post.KindVersion, ct) is { } version)
                values = version.Values.Select(v => v.Key).ToHashSet(StringComparer.Ordinal);
            state.Append("post:").Append(id).Append(':').Append(design?.Version ?? -1).Append(':').Append(post.Version).Append(';');
        }
        else
        {
            if (!canTemplates) return Result<Plan>.Forbidden(Texts.T("Importing a template needs the right to manage templates."));
            var found = (await fields.ListPostKindsAsync(ct)).FirstOrDefault(k => PostKindKeys.Normalize(k.Key) == kind);
            if (found is null) Block(Texts.T("There is no published post kind '{0}' here.", kind));
            else
            {
                kindVersion = found.Version;
                if (await fields.GetFieldVersionAsync(found.Key, found.Version, ct) is { } version)
                    values = version.Values.Select(v => v.Key).ToHashSet(StringComparer.Ordinal);
            }
        }
        if (!blocked && kindVersion != file.Kind.Version)
            items.Add(new(ImportAreas.File, kind, ImportActions.Update,
                Detail: Texts.T("The file was made on version {0} of the kind; here it is version {1}.", file.Kind.Version, kindVersion)));

        // ── displays ──
        var bundled = DesignFile.DisplaysOf(file.Displays);
        IReadOnlyList<DisplayImportAnswer> answers = [];
        var listed = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var arriving = new HashSet<DisplayName>();
        async Task<bool> ListedAsync(string field, string key)
        {
            if (!listed.TryGetValue(field, out var keys))
                listed[field] = keys = (await displays.ListAsync(field, ct)).Select(d => d.Key).ToHashSet(StringComparer.Ordinal);
            return keys.Contains(key);
        }
        async Task<bool> HasDisplayAsync(string field, string key) =>
            key == DisplayKeys.Default || arriving.Contains(new(field, key)) || await ListedAsync(field, key);
        if (bundled.Count > 0)
        {
            if (await access.HasPermissionAsync(DisplaysPermission, ct))
            {
                answers = await displays.ImportAsync(file.Displays!.Value, dryRun: true, choices.ReplaceDisplays ?? [], [], ct);
                foreach (var a in answers)
                {
                    items.Add(new(ImportAreas.Display, a.Key, a.Action, a.Collision, a.Message, Field: a.Field));
                    if (a.Action != ImportActions.Blocked) arriving.Add(new(a.Field, a.Key));
                    state.Append("display:").Append(a.Field).Append('/').Append(a.Key).Append(':').Append(a.Version).Append(';');
                }
            }
            else
                foreach (var d in bundled)
                {
                    var here = await ListedAsync(d.Field, d.Key);
                    items.Add(new(ImportAreas.Display, d.Key, here ? ImportActions.Keep : ImportActions.Blocked, here,
                        here ? Texts.T("The display here is kept: you may not change displays.")
                             : Texts.T("Importing displays needs the right to manage displays."), Field: d.Field));
                }
        }

        // ── block templates ──
        var existing = new Dictionary<string, int>(StringComparer.Ordinal);
        var created = new List<(DesignFileBlockTemplate Source, string Name)>();
        var usable = new HashSet<string>(StringComparer.Ordinal);
        // A template keeps no content of one post, so no block template either.
        var wantedBlocks = postId is null ? [] : (file.BlockTemplates ?? [])
            .Where(b => b is { Key: not null, Name: not null, Field: not null }).GroupBy(b => b.Key).Select(g => g.First()).ToList();
        if (wantedBlocks.Count > 0)
        {
            var here = await blockTemplates.ListAsync(new BlockTemplatesSpec(null, null), ct);
            var copies = (choices.CopyBlockTemplates ?? []).ToHashSet(StringComparer.Ordinal);
            foreach (var source in wantedBlocks)
            {
                var named = here.Where(t => t.FieldKey == source.Field && t.View == source.View).ToList();
                var match = named.Where(t => t.Name == source.Name).OrderBy(t => t.Id).ToList();
                var same = match.FirstOrDefault(t => SameBlock(t, source));
                DesignImportItem Item(string action, bool collision = false, string? detail = null) =>
                    new(ImportAreas.BlockTemplate, source.Key, action, collision, detail, source.View.Key(), source.Field);
                if (same is not null)
                {
                    existing[source.Key] = same.Id;
                    items.Add(Item(ImportActions.Same));
                }
                else if (match.Count > 0 && !(copies.Contains(source.Key) && canTemplates))
                {
                    existing[source.Key] = match[0].Id;
                    items.Add(Item(ImportActions.Keep, true, Texts.T("A different block template has this name; it is used.")));
                }
                else if (!canTemplates)
                {
                    items.Add(Item(ImportActions.Unplaced, detail: Texts.T("Creating block templates needs the right to manage templates.")));
                    continue;
                }
                else if (BlockRefusal(source) is { } reason)
                {
                    items.Add(Item(ImportActions.Unplaced, detail: reason));
                    continue;
                }
                else
                {
                    var free = Free(source.Name, [.. named.Select(t => t.Name)], BlockTemplate.NameMaxLength);
                    created.Add((source, free));
                    items.Add(Item(match.Count > 0 ? ImportActions.Copy : ImportActions.Create, match.Count > 0, free));
                }
                usable.Add(source.Key);
                if (existing.TryGetValue(source.Key, out var kept))
                    state.Append("block:").Append(kept).Append(':').Append(here.First(t => t.Id == kept).Version).Append(';');
            }
        }

        // ── contents: the same ids, else the same field and place ──
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        var fieldOf = new Dictionary<string, string>(StringComparer.Ordinal);
        if (post is not null)
        {
            var targets = DesignExport.ContentRefs(post);
            var sources = (file.Contents ?? []).Where(c => c is { Id: not null, Field: not null }).GroupBy(c => c.Id).Select(g => g.First()).ToList();
            var claimed = new HashSet<string>(StringComparer.Ordinal);
            foreach (var s in sources)
                if (targets.TryGetValue(s.Id, out var t) && t.Field == s.Field && claimed.Add(t.Id)) map[s.Id] = t.Id;
            foreach (var s in sources.Where(s => !map.ContainsKey(s.Id)))
                if (targets.Values.FirstOrDefault(t => t.Field == s.Field && t.Index == s.Index && !claimed.Contains(t.Id)) is { } t)
                {
                    claimed.Add(t.Id);
                    map[s.Id] = t.Id;
                }
            foreach (var t in targets.Values) fieldOf[t.Id] = t.Field;
        }

        // ── the arrangement ──
        var pageDisplay = file.PageDisplay;
        if (pageDisplay is not null && (!DisplayKeys.IsKey(pageDisplay) || !await HasDisplayAsync(file.Kind.Key, pageDisplay)))
        {
            items.Add(new(ImportAreas.Part, pageDisplay, ImportActions.Unplaced,
                Detail: Texts.T("The page's display is not here; the arrangement shows instead."), Field: file.Kind.Key));
            pageDisplay = null;
        }

        var views = new Dictionary<ViewKind, ViewPlan>();
        foreach (var view in ViewKinds.All)
        {
            var source = file.Views![view];
            if (source is null)
            {
                items.Add(new(ImportAreas.Part, view.Key(), ImportActions.Update, Detail: Texts.T("The file has no such view; it inherits Mobile."), View: view.Key()));
                source = new(InheritsFrom: ViewKind.Mobile, Mode: ViewMode.Linked, Base: ViewKind.Mobile);
            }
            void Left(string key, string detail) => items.Add(new(ImportAreas.Part, key, ImportActions.Unplaced, Detail: detail, View: view.Key()));
            void Style(string key) => Left(key, Texts.T("A style this version does not know."));

            var regions = (source.Regions ?? []).Where(r => r?.Id is not null).Select(r => r with
            {
                Span = StyleTokens.IsSpan(r.Span) ? r.Span : null,
                Tokens = Known(r.Tokens, StyleTokens.IsKnown, t => Style($"{r.Id} · {t}"))
            }).ToList();
            var regionIds = regions.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);

            var placements = new List<(Placement, string?)>();
            var placed = new HashSet<string>(StringComparer.Ordinal);
            foreach (var p in (source.Placements ?? []).Where(p => p?.Part is not null))
            {
                if (!PartRef.TryParse(p.Part, out var part)) { Left(p.Part, Texts.T("A part this version does not know.")); continue; }
                if (p.RegionId is null || !regionIds.Contains(p.RegionId)) { Left(p.Part, Texts.T("Its region is not in the file.")); continue; }
                string? field = null;
                if (part.Kind == PartKind.Content)
                {
                    if (post is null) { Left(p.Part, Texts.T("A template keeps no content of one post; it goes into the body.")); continue; }
                    if (!map.TryGetValue(part.Key, out var mine)) { Left(p.Part, Texts.T("The post has no matching content.")); continue; }
                    part = PartRef.Content(mine);
                    field = fieldOf.GetValueOrDefault(mine);
                }
                else if (part.Kind == PartKind.Block && (p.Block is null || !soft.square.net.ContentDesigner.Rendering.Model.BlockCatalog.IsTemplate(p.Block.Template)))
                {
                    Left(p.Part, Texts.T("A block this version does not know."));
                    continue;
                }
                else if (part.Kind == PartKind.Prop && values is not null && !values.Contains(part.Key))
                {
                    Left(p.Part, Texts.T("The kind has no such value here."));
                    continue;
                }
                if (!placed.Add(part.ToString())) { Left(p.Part, Texts.T("It is placed twice.")); continue; }

                var display = p.Display;
                if (display is not null && (field is null || !DisplayKeys.IsKey(display) || !await HasDisplayAsync(field, display)))
                {
                    Left($"{p.Part} · {display}", Texts.T("The display is not here; the content shows through its default one."));
                    display = null;
                }
                var tokens = Known(PageColors.Upgrade(p.Tokens), (t, v) => OverrideTokens.IsKnown(t, v), t => Style($"{p.Part} · {t}"));
                var nodes = part.Kind != PartKind.Content ? null : p.Nodes?.Where(n => n is not null && NodeOverride.IsNodeId(n.Node))
                    .GroupBy(n => n.Node).Select(g => g.First())
                    .Select(n => n with { Tokens = Known(PageColors.Upgrade(n.Tokens), (t, v) => OverrideTokens.IsKnown(t, v, node: true), t => Style($"{p.Part} · {n.Node} · {t}")) })
                    .ToList();
                placements.Add((new Placement(part.ToString(), p.RegionId, p.Order, p.Hidden, StyleTokens.IsSpan(p.Span) ? p.Span : null,
                    tokens, null, display, nodes, part.Kind == PartKind.Block ? p.Block : null), part.Kind == PartKind.Content && p.BlockTemplate is { } key && usable.Contains(key) ? key : null));
            }
            views[view] = new(source, regions, placements);
        }

        DesignViews Build(IReadOnlyDictionary<string, int> blockIds)
        {
            ViewDesign Of(ViewKind view)
            {
                var plan = views[view];
                // A version 1 view (no mode) is read as the views migration reads it; a base version is the one in this post.
                return plan.Source.LinkedTo is { } from
                    ? ViewDesign.Linked(from)
                    : new ViewDesign(plan.Regions, [.. plan.Placements.Select(p =>
                        p.Block is { } key && blockIds.TryGetValue(key, out var blockId) ? p.Placement with { BlockTemplateId = blockId } : p.Placement)],
                        Mode: plan.Source.Mode is null ? null : ViewMode.Own,
                        Base: plan.Source.Mode is null || plan.Source.Base == view ? null : plan.Source.Base);
            }
            return new DesignViews(Of(ViewKind.Mobile), Of(ViewKind.Tablet), Of(ViewKind.Desktop), Of(ViewKind.Amp)) { Format = pageDisplay };
        }

        DesignViews? checkedViews = null;
        try { checkedViews = Build(existing).Checked(); }
        catch (DomainException e) { Block(e.Message); }

        // ── the target ──
        var name = (choices.Name ?? file.Name)?.Trim() is { Length: > 0 } given ? given : kind;
        if (name.Length > DocumentTemplate.NameMaxLength) name = name[..DocumentTemplate.NameMaxLength].Trim();
        var wanted = name;
        int? replaceTemplate = null;
        if (postId is { } targetPost)
        {
            items.Add(design is null
                ? new(ImportAreas.Target, targetPost.ToString(), ImportActions.Create, Detail: Texts.T("The post gets a design from the file."))
                : new(ImportAreas.Target, targetPost.ToString(), ImportActions.Update,
                    Detail: Texts.T("The file becomes the design's draft, as a new revision. The published design does not change.")));
        }
        else
        {
            var ofKind = await templates.ListAsync(new DocumentTemplatesSpec(kind), ct);
            var match = ofKind.Where(t => t.Name == wanted).OrderBy(t => t.Id).FirstOrDefault();
            if (match is null)
                items.Add(new(ImportAreas.Target, wanted, ImportActions.Create));
            else if (checkedViews is not null && PostDesign.Same(match.Views, checkedViews))
            {
                replaceTemplate = match.Id;
                items.Add(new(ImportAreas.Target, wanted, ImportActions.Same));
            }
            else if (choices.ReplaceTemplate)
            {
                replaceTemplate = match.Id;
                items.Add(new(ImportAreas.Target, wanted, ImportActions.Replace, true));
            }
            else
            {
                name = Free(wanted, [.. ofKind.Select(t => t.Name)], DocumentTemplate.NameMaxLength);
                items.Add(new(ImportAreas.Target, wanted, ImportActions.Copy, true, name));
            }
            if (match is not null) state.Append("template:").Append(match.Id).Append(':').Append(match.Version).Append(';');
        }

        state.Append(kindVersion).Append('|').Append(JsonSerializer.Serialize(items.Select(i => new { i.Area, i.Key, i.Action, i.View, i.Field })));
        state.Append('|').Append(json.GetRawText());

        return Result<Plan>.Success(new Plan
        {
            Dto = new DesignImportDto(!blocked, false, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(state.ToString()))),
                postId is null ? DesignFile.TemplateType : DesignFile.DesignType, name, kind, items),
            File = file,
            Views = Build,
            NewBlockTemplates = created,
            ExistingBlockTemplates = existing,
            Displays = answers,
            Post = post,
            KindVersion = kindVersion,
            ReplaceTemplateId = replaceTemplate
        });
    }

    internal async Task<(int? TemplateId, PostDesignDto? Design)> SaveAsync(Plan plan, string me, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var ids = new Dictionary<string, int>(plan.ExistingBlockTemplates, StringComparer.Ordinal);
        foreach (var (source, name) in plan.NewBlockTemplates)
        {
            var block = NewBlock(source, name, me, now);
            await blockTemplates.AddAsync(block, ct);
            ids[source.Key] = block.Id;
        }
        var views = plan.Views(ids);

        if (plan.Post is { } post)
        {
            var design = await designs.FirstOrDefaultAsync(new DesignByPostSpec(post.Id), ct);
            if (design is null)
            {
                design = PostDesign.Create(post.Id, post.PublicId, post.Kind, plan.KindVersion, views, null, me, now);
                await designs.AddAsync(design, ct);
            }
            else
            {
                design.Follow(post.Kind);
                design.Import(views, me, now);
                await designs.UpdateAsync(design, ct);
            }
            return (null, PostDesignDto.From(design));
        }

        var description = plan.File.Description is { Length: > DocumentTemplate.DescriptionMaxLength } tooLong
            ? tooLong[..DocumentTemplate.DescriptionMaxLength]
            : plan.File.Description;
        if (plan.ReplaceTemplateId is { } id && await templates.FirstOrDefaultAsync(new DocumentTemplateByIdSpec(id), ct) is { } existing)
        {
            if (!PostDesign.Same(existing.Views, views.Checked()))
            {
                existing.Edit(existing.Name, description ?? existing.Description, views, now);
                await templates.UpdateAsync(existing, ct);
            }
            return (existing.Id, null);
        }
        var template = DocumentTemplate.Create(plan.Dto.Name, description, plan.Dto.Kind, plan.KindVersion, views, me, now);
        await templates.AddAsync(template, ct);
        return (template.Id, null);
    }

    internal static BlockTemplate NewBlock(DesignFileBlockTemplate source, string name, string by, DateTimeOffset now) =>
        BlockTemplate.Create(name, source.Field, source.View, source.PartOrder, source.HiddenParts,
            Known(source.Tokens, StyleTokens.IsKnown, _ => { }), source.Content is { ValueKind: JsonValueKind.Object } c ? c.GetRawText() : null, by, now);

    private static string? BlockRefusal(DesignFileBlockTemplate source)
    {
        try { NewBlock(source, source.Name, "check", DateTimeOffset.UnixEpoch); return null; }
        catch (DomainException e) { return e.Message; }
    }

    internal static bool SameBlock(BlockTemplate here, DesignFileBlockTemplate source) =>
        here.PartOrder.SequenceEqual(source.PartOrder ?? [])
        && here.HiddenParts.SequenceEqual(source.HiddenParts ?? [])
        && here.Tokens.OrderBy(t => t.Key).SequenceEqual((source.Tokens ?? new Dictionary<string, string>()).OrderBy(t => t.Key))
        && JsonNode.DeepEquals(
            here.ContentJson is null ? null : JsonNode.Parse(here.ContentJson),
            source.Content is { ValueKind: JsonValueKind.Object } c ? JsonNode.Parse(c.GetRawText()) : null);

    /// <summary>The name, or "name (2)", "name (3)"… when it is taken.</summary>
    private static string Free(string name, IReadOnlyCollection<string> taken, int max)
    {
        if (!taken.Contains(name)) return name;
        for (var n = 2; ; n++)
        {
            var suffix = $" ({n})";
            var next = (name.Length + suffix.Length > max ? name[..(max - suffix.Length)].TrimEnd() : name) + suffix;
            if (!taken.Contains(next)) return next;
        }
    }

    /// <summary>The tokens this version knows; the others are reported and left out.</summary>
    private static IReadOnlyDictionary<string, string>? Known(IReadOnlyDictionary<string, string>? tokens, Func<string, string, bool> known,
        Action<string> unknown)
    {
        if (tokens is null) return null;
        var kept = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (token, value) in tokens)
            if (value is not null && known(token, value)) kept[token] = value;
            else unknown(token);
        return kept;
    }
}
