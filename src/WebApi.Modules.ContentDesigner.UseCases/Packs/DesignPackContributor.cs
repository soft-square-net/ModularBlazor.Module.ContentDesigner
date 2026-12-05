using System.Globalization;
using System.Text;
using soft.square.net.WebApi.Contracts.Packs;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.TemplateAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.TemplateAggregate.Specifications;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Templates;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Transfer;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Packs;

/// <summary>
/// The module's side of configuration packs (<see cref="IConfigurationPackContributor"/>): document templates and block
/// templates. A template is matched by kind and name, a block template by field, view and name: missing is created, the
/// same is skipped, a different one is kept unless the caller replaces it. A kind or field that is not there blocks.
/// Templates are planned and saved by the same code as a design import (<see cref="DesignImporter"/>).
/// </summary>
public sealed class DesignPackContributor(
    IRepository<PostDesign> designs,
    IRepository<DocumentTemplate> templates,
    IRepository<BlockTemplate> blockTemplates,
    IReadRepository<BlockTemplate> readBlockTemplates,
    IContentApi content,
    IDisplaysApi displays,
    IAccessScopes access,
    DesignRights rights,
    ITransferTransaction transaction,
    DesignRevisionRetention retention,
    TimeProvider clock) : IConfigurationPackContributor
{
    public const string ModuleKey = "contentdesigner";

    /// <summary>Who made what the platform itself installed (a tenant seed): there is no user.</summary>
    public const string SystemAuthor = "platform:pack";

    public string Key => ModuleKey;

    // ---- catalog ----

    public async Task<PackCatalog> ListAsync(CancellationToken ct)
    {
        if (!await access.HasPermissionAsync(ContentDesignerPermissions.Read, ct)) return new([]);

        var items = (await templates.ListAsync(new DocumentTemplatesSpec(null), ct))
            .Select(t => new PackCatalogItem(DesignPackContent.TemplateType, TemplateKey(t.Kind, t.Name), t.Name, t.Kind))
            .ToList();
        items.AddRange((await blockTemplates.ListAsync(new BlockTemplatesSpec(null, null), ct))
            .Select(t => new PackCatalogItem(DesignPackContent.BlockTemplateType, BlockKey(t.FieldKey, t.View, t.Name), t.Name,
                $"{t.FieldKey} · {t.View.Key()}")));
        return new([.. items.DistinctBy(i => (i.Type, i.Key)).OrderBy(i => i.Type, StringComparer.Ordinal).ThenBy(i => i.Key, StringComparer.Ordinal)]);
    }

    // ---- export ----

    public async Task<PackExported> ExportAsync(PackExportRequest request, CancellationToken ct)
    {
        if (!await access.HasPermissionAsync(ContentDesignerPermissions.Read, ct))
            return new(null, [], [Texts.T("You may not read this tenant's templates.")]);

        var warnings = new List<string>();
        var wanted = new WantedDisplays();
        var fields = new SortedSet<string>(StringComparer.Ordinal);

        var allTemplates = await templates.ListAsync(new DocumentTemplatesSpec(null), ct);
        var allBlocks = await blockTemplates.ListAsync(new BlockTemplatesSpec(null, null), ct);
        var blockIds = new HashSet<int>();

        var packed = new List<PackedTemplate>();
        foreach (var key in request.Selection.Where(s => s.Type == DesignPackContent.TemplateType).Select(s => s.Key).Distinct())
        {
            if (allTemplates.Where(t => TemplateKey(t.Kind, t.Name) == key).OrderBy(t => t.Id).FirstOrDefault() is not { } template)
            {
                warnings.Add(Texts.T("There is no document template '{0}' here.", key));
                continue;
            }
            var built = await DesignExport.BuildAsync(new DesignFile
            {
                Type = DesignFile.TemplateType,
                Name = template.Name,
                Description = template.Description,
                Kind = new(template.Kind, template.KindVersion)
            }, template.Views, null, readBlockTemplates, wanted, clock, ct);
            var file = built.File.Deserialize<DesignFile>(DesignFile.Json)!;
            // The displays and block templates travel in their own places; a pack has no export date.
            packed.Add(new(file with { Displays = null, BlockTemplates = null, Contents = null, ExportedAt = null }, template.IsDefault));
            fields.Add(template.Kind);
            blockIds.UnionWith(ViewKinds.All.SelectMany(v => template.Views[v].AllPlacements).Select(p => p.BlockTemplateId).OfType<int>());
        }

        foreach (var key in request.Selection.Where(s => s.Type == DesignPackContent.BlockTemplateType).Select(s => s.Key).Distinct())
        {
            if (allBlocks.Where(t => BlockKey(t.FieldKey, t.View, t.Name) == key).OrderBy(t => t.Id).FirstOrDefault() is { } block)
                blockIds.Add(block.Id);
            else
                warnings.Add(Texts.T("There is no block template '{0}' here.", key));
        }
        var blocks = allBlocks.Where(t => blockIds.Contains(t.Id)).OrderBy(t => t.Id)
            .DistinctBy(t => BlockKey(t.FieldKey, t.View, t.Name))
            .Select(t => new DesignFileBlockTemplate(BlockKey(t.FieldKey, t.View, t.Name), t.Name, t.FieldKey, t.View, t.PartOrder,
                t.HiddenParts, t.Tokens, t.ContentJson is null ? null : JsonSerializer.Deserialize<JsonElement>(t.ContentJson)))
            .ToList();
        foreach (var block in blocks)
        {
            fields.Add(block.Field);
            wanted.Names.Add(new(block.Field, DisplayKeys.Default));
        }

        if (packed.Count == 0 && blocks.Count == 0) return new(null, [], warnings);
        if (packed.Count > DesignPackContent.MaxItems || blocks.Count > DesignPackContent.MaxItems)
            return new(null, [], [.. warnings, Texts.T("A pack holds at most {0} templates.", DesignPackContent.MaxItems)]);

        // Of the displays the templates would use, the ones that exist (a field without one shows its starter layout).
        var requires = fields.Select(f => new PackResource(ProvidedResources.FieldType, f)).ToList();
        foreach (var group in wanted.Names.GroupBy(n => n.Field).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var here = (await displays.ListAsync(group.Key, ct)).Select(d => d.Key).ToHashSet(StringComparer.Ordinal);
            foreach (var name in group.OrderBy(n => n.Key, StringComparer.Ordinal))
            {
                if (here.Contains(name.Key))
                    requires.Add(new(ProvidedResources.DisplayType, $"{name.Field}/{name.Key}"));
                else if (name.Key != DisplayKeys.Default)
                    warnings.Add(Texts.T("The display '{0}' of '{1}' was not found; the pack goes without it.", name.Key, name.Field));
            }
        }

        var part = new DesignPackContent(DesignPackContent.FormatName, DesignPackContent.CurrentVersion, packed, blocks);
        return new(JsonSerializer.SerializeToElement(part, DesignFile.Json), requires, warnings);
    }

    // ---- plan and apply ----

    public async Task<PackPlan> PlanAsync(PackPartRequest request, CancellationToken ct)
    {
        var run = await RunAsync(request, write: false, ct);
        return new(run.Items, run.Provides, run.State.ToString());
    }

    public async Task<PackApplied> ApplyAsync(PackPartRequest request, CancellationToken ct)
    {
        var planned = await RunAsync(request, write: false, ct);
        if (planned.Blocks || !planned.Changes) return new(planned.Items, planned.Provides);
        if (!request.System && access.UserId is not { Length: > 0 })
            return new([Refused(Texts.T("Sign in first."))], []);

        Run done;
        try
        {
            done = await transaction.RunAsync(async token =>
            {
                var run = await RunAsync(request, write: true, token);
                // Something changed since the plan: give up the whole transaction.
                return run.Blocks ? throw new Blocked(run) : run;
            }, ct);
        }
        catch (Blocked blocked)
        {
            return new(blocked.Run.Items, blocked.Run.Provides);
        }
        return new(done.Items, done.Provides, JsonSerializer.SerializeToElement(done.Undo, DesignFile.Json));
    }

    public async Task UndoAsync(PackUndoRequest request, CancellationToken ct)
    {
        var undo = request.Undo.Deserialize<PackUndo>(DesignFile.Json) ?? throw new ArgumentException("Not an undo token.", nameof(request));
        if (!request.System && !await access.HasPermissionAsync(ContentDesignerPermissions.Templates, ct))
            throw new UnauthorizedAccessException(Texts.T("You may not undo this."));

        await transaction.RunAsync(async token =>
        {
            var now = clock.GetUtcNow();
            // Each only while it is as the pack left it: what somebody changed since stays.
            foreach (var made in undo.CreatedTemplates)
                if (await templates.FirstOrDefaultAsync(new DocumentTemplateByIdSpec(made.Id), token) is { } template
                    && template.Version == made.Version)
                    await templates.DeleteAsync(template, token);
            foreach (var was in undo.ReplacedTemplates)
                if (await templates.FirstOrDefaultAsync(new DocumentTemplateByIdSpec(was.Id), token) is { } template
                    && template.Version == was.Version)
                {
                    template.Edit(template.Name, was.Description, was.Views, now);
                    await templates.UpdateAsync(template, token);
                }
            foreach (var made in undo.CreatedBlocks)
                if (await blockTemplates.FirstOrDefaultAsync(new BlockTemplateByIdSpec(made.Id), token) is { } block
                    && block.Version == made.Version)
                    await blockTemplates.DeleteAsync(block, token);
            foreach (var was in undo.ReplacedBlocks)
                if (await blockTemplates.FirstOrDefaultAsync(new BlockTemplateByIdSpec(was.Id), token) is { } block
                    && block.Version == was.Version)
                {
                    block.Edit(block.Name, was.PartOrder, was.HiddenParts, was.Tokens, was.Content, now);
                    await blockTemplates.UpdateAsync(block, token);
                }
            return true;
        }, ct);
    }

    /// <summary>The plan, and with <paramref name="write"/> the same steps saved.</summary>
    private async Task<Run> RunAsync(PackPartRequest request, bool write, CancellationToken ct)
    {
        var run = new Run();
        if (Read(request.Content, out var pack) is { } problem)
        {
            run.Items.Add(Refused(problem));
            return run;
        }

        var provided = new ProvidedResources(request.Provided);
        var replace = request.Replace.ToHashSet(StringComparer.Ordinal);
        var may = request.System || await access.HasPermissionAsync(ContentDesignerPermissions.Templates, ct);
        var author = !request.System && access.UserId is { Length: > 0 } me ? me : SystemAuthor;

        if (pack.BlockTemplates is { Count: > 0 } blocks)
            await BlockTemplatesAsync(run, blocks, provided, replace, may, author, write, ct);

        var importer = new DesignImporter(designs, templates, blockTemplates, content, provided, provided,
            request.System || access.UserId is null ? new SystemAccess() : access, rights, transaction, retention, clock);
        foreach (var packed in pack.Templates ?? [])
            await TemplateAsync(run, importer, packed, replace, may, author, write, ct);

        return run;
    }

    private async Task BlockTemplatesAsync(Run run, IReadOnlyList<DesignFileBlockTemplate> blocks, ProvidedResources provided,
        HashSet<string> replace, bool may, string author, bool write, CancellationToken ct)
    {
        var here = await readBlockTemplates.ListAsync(new BlockTemplatesSpec(null, null), ct);
        var now = clock.GetUtcNow();
        foreach (var source in blocks)
        {
            var key = BlockKey(source.Field, source.View, source.Name);
            PackItem Item(string action, string? detail = null, bool replaceable = false, bool blocking = false) =>
                new(DesignPackContent.BlockTemplateType, key, action, detail, replaceable, blocking);
            PackItem Refuse(string detail) => Item(PackActions.Conflict, detail, blocking: true);

            var match = here.Where(t => t.FieldKey == source.Field && t.View == source.View && t.Name == source.Name)
                .OrderBy(t => t.Id).ToList();
            if (match.FirstOrDefault(t => DesignImporter.SameBlock(t, source)) is { } same)
            {
                run.State.Append(CultureInfo.InvariantCulture, $"block:{same.Id}={same.Version};");
                run.Add(Item(PackActions.Skip));
                continue;
            }
            if (match.Count > 0) run.State.Append(CultureInfo.InvariantCulture, $"block:{match[0].Id}={match[0].Version};");

            if (match.Count > 0 && !replace.Contains($"{DesignPackContent.BlockTemplateType}:{key}"))
            {
                run.Add(Item(PackActions.Conflict, Texts.T("A different block template has this name; this tenant's is kept."), replaceable: true));
                continue;
            }
            if (!may) { run.Add(Refuse(Texts.T("You may not create or change templates."))); continue; }
            if (!provided.HasField(source.Field)) { run.Add(Refuse(Texts.T("There is no field '{0}' here.", source.Field))); continue; }

            BlockTemplate made;
            try { made = DesignImporter.NewBlock(source, source.Name, author, now); }
            catch (DomainException e) { run.Add(Refuse(e.Message)); continue; }

            if (match.Count == 0)
            {
                run.Add(Item(PackActions.Create));
                if (!write) continue;
                await blockTemplates.AddAsync(made, ct);
                run.Undo.CreatedBlocks.Add(new(made.Id, made.Version));
            }
            else
            {
                run.Add(Item(PackActions.Update));
                if (!write) continue;
                var tracked = await blockTemplates.FirstOrDefaultAsync(new BlockTemplateByIdSpec(match[0].Id), ct) ?? throw new Blocked(run);
                var previous = (tracked.PartOrder.ToList(), tracked.HiddenParts.ToList(),
                    tracked.Tokens.ToDictionary(t => t.Key, t => t.Value), tracked.ContentJson);
                tracked.Edit(tracked.Name, made.PartOrder, made.HiddenParts, made.Tokens, made.ContentJson, now);
                await blockTemplates.UpdateAsync(tracked, ct);
                run.Undo.ReplacedBlocks.Add(new(tracked.Id, tracked.Version, previous.Item1, previous.Item2, previous.Item3, previous.Item4));
            }
        }
    }

    private async Task TemplateAsync(Run run, DesignImporter importer, PackedTemplate packed, HashSet<string> replace, bool may,
        string author, bool write, CancellationToken ct)
    {
        var kind = PostKindKeys.Normalize(packed.Design.Kind!.Key);
        var key = TemplateKey(kind, packed.Design.Name!.Trim());
        PackItem Item(string action, string? detail = null, bool replaceable = false, bool blocking = false) =>
            new(DesignPackContent.TemplateType, key, action, detail, replaceable, blocking);
        PackItem Refuse(string detail) => Item(PackActions.Conflict, detail, blocking: true);

        var chosen = replace.Contains($"{DesignPackContent.TemplateType}:{key}");
        var planned = await importer.PlanAsync(packed.Design.ToJson(), new DesignImportTarget(),
            new DesignImportChoices(ReplaceTemplate: chosen), ct);
        if (!planned.IsSuccess)
        {
            run.Add(Refuse(string.Join(" ", planned.ValidationErrors.Select(e => e.ErrorMessage).Concat(planned.Errors))));
            return;
        }

        var plan = planned.Value;
        var blockers = plan.Dto.Items.Where(i => i is { Area: ImportAreas.File, Action: ImportActions.Blocked }).ToList();
        if (blockers.Count > 0)
        {
            run.Add(Refuse(string.Join(" ", blockers.Select(i => i.Detail))));
            return;
        }

        var target = plan.Dto.Items.Single(i => i.Area == ImportAreas.Target);
        var left = plan.Dto.Items.Where(i => i is { Area: ImportAreas.Part, Action: ImportActions.Unplaced })
            .Select(i => i.Key).Distinct().ToList();
        var note = left.Count == 0 ? null : Texts.T("Left out: {0}.", string.Join(", ", left));
        if (plan.ReplaceTemplateId is { } existingId
            && await templates.FirstOrDefaultAsync(new DocumentTemplateByIdSpec(existingId), ct) is { } existing)
        {
            run.State.Append(CultureInfo.InvariantCulture, $"template:{existing.Id}={existing.Version};");
        }

        switch (target.Action)
        {
            case ImportActions.Same:
                run.Add(Item(PackActions.Skip));
                return;
            case ImportActions.Copy:
                run.Add(Item(PackActions.Conflict, Texts.T("A different template has this name; this tenant's is kept."), replaceable: true));
                return;
        }
        if (!may) { run.Add(Refuse(Texts.T("You may not create or change templates."))); return; }

        var replacing = target.Action == ImportActions.Replace;
        run.Add(Item(replacing ? PackActions.Update : PackActions.Create, note));
        if (!write) return;

        (string? Description, DesignViews Views)? previous = null;
        if (replacing && await templates.FirstOrDefaultAsync(new DocumentTemplateByIdSpec(plan.ReplaceTemplateId!.Value), ct) is { } before)
            previous = (before.Description, before.Views);

        var saved = await importer.SaveAsync(plan, author, ct);
        var template = await templates.FirstOrDefaultAsync(new DocumentTemplateByIdSpec(saved.TemplateId!.Value), ct) ?? throw new Blocked(run);
        if (replacing)
        {
            if (previous is { } was) run.Undo.ReplacedTemplates.Add(new(template.Id, template.Version, was.Description, was.Views));
            return;
        }
        if (packed.IsDefault && !(await templates.ListAsync(new DefaultTemplatesSpec(template.Kind), ct)).Any(t => t.Id != template.Id))
        {
            template.MakeDefault(true, clock.GetUtcNow());
            await templates.UpdateAsync(template, ct);
        }
        run.Undo.CreatedTemplates.Add(new(template.Id, template.Version));
    }

    /// <summary>Why the content cannot be read, or null. <c>{}</c> is an empty part: the module is only asked what it has.</summary>
    private static string? Read(JsonElement json, out DesignPackContent content)
    {
        content = new(DesignPackContent.FormatName, DesignPackContent.CurrentVersion);
        if (json.ValueKind == JsonValueKind.Object && !json.EnumerateObject().Any()) return null;
        DesignPackContent? read;
        try { read = json.Deserialize<DesignPackContent>(DesignFile.Json); }
        catch (Exception e) when (e is JsonException or NotSupportedException)
        {
            return Texts.T("This part of the pack cannot be read: {0}", e.Message);
        }
        if (read?.Format != DesignPackContent.FormatName || read.FormatVersion is < 1 or > DesignPackContent.CurrentVersion)
            return Texts.T("This is not a '{0}' file this version reads.", DesignPackContent.FormatName);

        var designs = read.Templates ?? [];
        var blocks = read.BlockTemplates ?? [];
        if (designs.Count > DesignPackContent.MaxItems || blocks.Count > DesignPackContent.MaxItems)
            return Texts.T("A pack holds at most {0} templates.", DesignPackContent.MaxItems);
        if (designs.Any(t => t?.Design is not { Name: { } name, Kind.Key.Length: > 0 } || name.Trim().Length is 0 or > DocumentTemplate.NameMaxLength)
            || blocks.Any(b => b is not { Name.Length: > 0, Field.Length: > 0 }))
            return Texts.T("Each template of the pack needs its name and its kind or field.");
        if (designs.GroupBy(t => TemplateKey(PostKindKeys.Normalize(t.Design.Kind!.Key), t.Design.Name!.Trim())).Any(g => g.Count() > 1)
            || blocks.GroupBy(b => BlockKey(b.Field, b.View, b.Name)).Any(g => g.Count() > 1))
            return Texts.T("The pack names a template twice.");
        content = read;
        return null;
    }

    private static string TemplateKey(string kind, string name) => $"{kind}/{name}";

    private static string BlockKey(string field, ViewKind view, string name) => $"{field}/{view.Key()}/{name}";

    private static PackItem Refused(string detail) =>
        new(DesignPackContent.PartType, ModuleKey, PackActions.Conflict, detail, Blocks: true);

    /// <summary>One plan, or one write: what it reports, and what an undo needs.</summary>
    private sealed class Run
    {
        public List<PackItem> Items { get; } = [];
        public List<PackResource> Provides { get; } = [];
        public StringBuilder State { get; } = new();
        public PackUndo Undo { get; } = new([], [], [], []);
        public bool Blocks => Items.Any(i => i.Blocks);
        public bool Changes => Items.Any(i => i.Action is PackActions.Create or PackActions.Update);

        public void Add(PackItem item)
        {
            Items.Add(item);
            if (!item.Blocks) Provides.Add(new(item.Type, item.Key));
        }
    }

    private sealed class Blocked(Run run) : Exception
    {
        public Run Run { get; } = run;
    }
}

/// <summary>Something the undo takes back, at the row version the pack left it at.</summary>
internal sealed record TemplateUndone(int Id, int Version);

internal sealed record TemplateReplaced(int Id, int Version, string? Description, DesignViews Views);

internal sealed record BlockReplaced(int Id, int Version, List<string> PartOrder, List<string> HiddenParts,
    Dictionary<string, string> Tokens, string? Content);

/// <summary>The undo token of one apply.</summary>
internal sealed record PackUndo(List<TemplateUndone> CreatedTemplates, List<TemplateReplaced> ReplacedTemplates,
    List<TemplateUndone> CreatedBlocks, List<BlockReplaced> ReplacedBlocks);
