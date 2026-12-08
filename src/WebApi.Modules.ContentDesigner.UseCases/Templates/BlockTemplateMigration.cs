using soft.square.net.WebApi.Modules.ContentDesigner.Core;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.TemplateAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Templates;

// The one-time migration of block templates into DynamicFields displays (Displays D2, SEO rollout wave 6b).
//
// - A template used by exactly one placement, holding only style tokens, becomes that placement's overrides: its
//   tokens go onto the placement (the placement's own win).
// - Any other template becomes a display draft of its field, keyed "template-{id}": a stack (the template's tokens) of
//   the field's values in the template's part order, without its hidden parts, as each kind's first "as". Its view
//   becomes the device tree of the same name (and the Default tree). Every placement that named it names the display.
// - Only drafts change: post designs' drafts and document templates. Published designs stay as published.
// - The way back: template rows are kept, placements keep their block template id, and each template records what the
//   migration changed (MigrationJson), so "revert" puts every placement back as it was.
// - Idempotent: a migrated template is not migrated again; a placement that names it later (without a display) is
//   pointed at its display on the next run. A display draft that already exists under the key is overwritten (it is
//   the migration's own).

/// <summary>Where a placement sits: a post design's draft (by the design's id) or a document template.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<MigrationOwnerKind>))]
public enum MigrationOwnerKind
{
    Design,
    DocumentTemplate
}

/// <summary>A post design's draft or a document template, with its views.</summary>
public sealed record MigrationOwner(MigrationOwnerKind Kind, int Id, DesignViews Views);

/// <summary>One placement the migration changed, and how it was before (the way back).</summary>
public sealed record PlacementChange(MigrationOwnerKind Owner, int OwnerId, ViewKind View, string Part, string? DisplayBefore,
    IReadOnlyDictionary<string, string>? TokensBefore);

/// <summary>What a migrated template records (<see cref="BlockTemplate.MigrationJson"/>).</summary>
public sealed record TemplateMigrationRecord(string? Display, IReadOnlyList<PlacementChange> Placements)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static TemplateMigrationRecord? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<TemplateMigrationRecord>(json, Json); }
        catch (JsonException) { return null; }
    }
}

/// <summary>The migration's pure steps: who uses a template, which way it goes, its display tree, the placement edits.</summary>
public static class BlockTemplateMigrationPlan
{
    public const string DisplayPrefix = "display:";
    public const string Overrides = "overrides";

    /// <summary>The display a template becomes: <c>template-{id}</c>, stable, so a second run finds the same one.</summary>
    public static string DisplayKeyOf(int templateId) => $"template-{templateId}";

    /// <summary>The display a migrated template went to, or null (not migrated, or folded into overrides).</summary>
    public static string? DisplayOf(BlockTemplate template) =>
        template.MigratedTo is { } to && to.StartsWith(DisplayPrefix, StringComparison.Ordinal) ? to[DisplayPrefix.Length..] : null;

    /// <summary>Every placement (owner, view, part) that names the template, in the views' own placements.</summary>
    public static IReadOnlyList<(MigrationOwner Owner, ViewKind View, Placement Placement)> Uses(int templateId, IEnumerable<MigrationOwner> owners) =>
        [.. from owner in owners
            from view in ViewKinds.All
            from placement in owner.Views[view].AllPlacements
            where placement.BlockTemplateId == templateId
            select (owner, view, placement)];

    /// <summary>A template of tokens only, used by one placement, becomes that placement's overrides.</summary>
    public static bool ToOverrides(BlockTemplate template, int uses) =>
        uses == 1 && template.PartOrder.Count == 0 && template.HiddenParts.Count == 0;

    /// <summary>The placement's tokens with the template's under them (the placement's own win).</summary>
    public static IReadOnlyDictionary<string, string>? Merge(IReadOnlyDictionary<string, string> template, IReadOnlyDictionary<string, string>? own)
    {
        var merged = new Dictionary<string, string>(template, StringComparer.Ordinal);
        foreach (var (token, value) in own ?? StyleTokens.Empty) merged[token] = value;
        return merged.Count == 0 ? null : merged;
    }

    /// <summary>What a value of a property kind shows as first (DynamicFields' starter layout's choice).</summary>
    public static string AsFor(string kind, string fieldKey, bool first) => kind switch
    {
        "Text" when first && fieldKey.EndsWith(".heading", StringComparison.Ordinal) => "heading",
        "Text" or "Choice" or "Lookup" => "text",
        "RichText" => "rich",
        "Integer" or "Decimal" => "number",
        "Date" or "DateTime" => "date",
        "Boolean" => "badge",
        "Asset" => "image",
        "Keyword" or "Term" => "tags",
        "Url" => "link",
        "User" => "byline",
        _ => "text"
    };

    /// <summary>
    /// The template's tree: a stack with its tokens, holding the field's values in the template's part order (the others
    /// after, in the field's order), without its hidden parts.
    /// </summary>
    public static JsonObject Tree(BlockTemplate template, FieldVersionInfo field)
    {
        var byKey = field.Values.ToDictionary(v => v.Key, StringComparer.Ordinal);
        var ordered = template.PartOrder.Where(byKey.ContainsKey)
            .Concat(field.Values.Select(v => v.Key).Where(k => !template.PartOrder.Contains(k)))
            .Where(k => !template.HiddenParts.Contains(k))
            .ToList();
        var nodes = new JsonArray();
        for (var i = 0; i < ordered.Count; i++)
        {
            var value = byKey[ordered[i]];
            nodes.Add(new JsonObject
            {
                ["kind"] = "value",
                ["id"] = $"v{i}",
                ["property"] = value.Key,
                ["as"] = AsFor(value.Kind, field.Key, i == 0)
            });
        }
        var tree = new JsonObject { ["kind"] = "stack", ["id"] = "template", ["children"] = nodes };
        if (template.Tokens.Count > 0)
            tree["tokens"] = new JsonObject([.. template.Tokens.Select(t => new KeyValuePair<string, JsonNode?>(t.Key, JsonValue.Create(t.Value)))]);
        return tree;
    }

    /// <summary>The display draft: the template's name as its title, its tree as the Default tree and its view's tree.</summary>
    public static DisplayDraftSpec Draft(BlockTemplate template, FieldVersionInfo field)
    {
        var trees = new JsonObject { ["default"] = Tree(template, field) };
        trees[template.View.Key()] = Tree(template, field);
        return new DisplayDraftSpec(new Dictionary<string, string> { ["en"] = template.Name }, trees);
    }

    /// <summary>The views with one placement changed.</summary>
    public static DesignViews Change(DesignViews views, ViewKind view, string part, Func<Placement, Placement> change)
    {
        var design = views[view];
        return views.With(view, design with { Placements = [.. design.AllPlacements.Select(p => p.Part == part ? change(p) : p)] });
    }
}

public sealed record BlockTemplateMigrationItem(int TemplateId, string Name, string FieldKey, string Outcome, string? Display, int Placements,
    string? Note = null);

/// <summary>
/// What a run did (or, for a dry run, would do). Outcomes: <c>display</c>, <c>overrides</c>, <c>already</c> (migrated
/// before; new uses repointed), <c>skipped</c> (with a note), <c>reverted</c>.
/// </summary>
public sealed record BlockTemplateMigrationReport(bool DryRun, int PlacementsChanged, IReadOnlyList<BlockTemplateMigrationItem> Templates);

/// <summary>Migrate the tenant's block templates into displays (or overrides). <paramref name="DryRun"/>: report only.</summary>
public sealed record MigrateBlockTemplatesCommand(bool DryRun = false) : ICommand<Result<BlockTemplateMigrationReport>>;

/// <summary>Put every placement the migration changed back as it was, and mark the templates not migrated.</summary>
public sealed record RevertBlockTemplateMigrationCommand : ICommand<Result<BlockTemplateMigrationReport>>;

/// <summary>The owners' views as loaded and as the migration changes them; saves the changed ones.</summary>
internal sealed class MigrationOwners(IRepository<PostDesign> designs, IRepository<DocumentTemplate> documents)
{
    private readonly Dictionary<(MigrationOwnerKind, int), MigrationOwner> _owners = [];
    private readonly Dictionary<(MigrationOwnerKind, int), object> _entities = [];
    private readonly HashSet<(MigrationOwnerKind, int)> _changed = [];

    public IEnumerable<MigrationOwner> All => _owners.Values;

    public async Task LoadAsync(CancellationToken ct)
    {
        foreach (var design in await designs.ListAsync(ct))
        {
            _owners[(MigrationOwnerKind.Design, design.Id)] = new(MigrationOwnerKind.Design, design.Id, design.Draft);
            _entities[(MigrationOwnerKind.Design, design.Id)] = design;
        }
        foreach (var template in await documents.ListAsync(ct))
        {
            _owners[(MigrationOwnerKind.DocumentTemplate, template.Id)] = new(MigrationOwnerKind.DocumentTemplate, template.Id, template.Views);
            _entities[(MigrationOwnerKind.DocumentTemplate, template.Id)] = template;
        }
    }

    public MigrationOwner? Find(MigrationOwnerKind kind, int id) => _owners.GetValueOrDefault((kind, id));

    public void Set(MigrationOwner owner, DesignViews views)
    {
        _owners[(owner.Kind, owner.Id)] = owner with { Views = views };
        _changed.Add((owner.Kind, owner.Id));
    }

    public async Task SaveAsync(string by, DateTimeOffset now, CancellationToken ct)
    {
        foreach (var key in _changed)
        {
            var views = _owners[key].Views;
            switch (_entities[key])
            {
                case PostDesign design:
                    design.ReplaceDraft(views, by, now);
                    await designs.UpdateAsync(design, ct);
                    break;
                case DocumentTemplate template:
                    template.Edit(template.Name, template.Description, views, now);
                    await documents.UpdateAsync(template, ct);
                    break;
            }
        }
    }
}

public sealed class MigrateBlockTemplatesHandler(IRepository<BlockTemplate> templates, IRepository<PostDesign> designs,
    IRepository<DocumentTemplate> documents, IFieldsApi fields, IDisplaysApi displays, IAccessScopes access, TimeProvider clock)
    : ICommandHandler<MigrateBlockTemplatesCommand, Result<BlockTemplateMigrationReport>>
{
    public async ValueTask<Result<BlockTemplateMigrationReport>> Handle(MigrateBlockTemplatesCommand command, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me) return Result<BlockTemplateMigrationReport>.Unauthorized(Texts.T("Sign in first."));
        var now = clock.GetUtcNow();
        var owners = new MigrationOwners(designs, documents);
        await owners.LoadAsync(ct);

        var items = new List<BlockTemplateMigrationItem>();
        var changedTemplates = new List<BlockTemplate>();
        var placementsChanged = 0;
        foreach (var template in (await templates.ListAsync(ct)).OrderBy(t => t.Id))
        {
            var uses = BlockTemplateMigrationPlan.Uses(template.Id, owners.All);
            if (template.MigratedTo is not null)
            {
                // Migrated before: point placements that name it since then at its display.
                var display = BlockTemplateMigrationPlan.DisplayOf(template);
                var fresh = display is null ? [] : uses.Where(u => u.Placement.Display is null).ToList();
                var record = TemplateMigrationRecord.Parse(template.MigrationJson) ?? new(display, []);
                var changes = record.Placements.ToList();
                foreach (var (owner, view, placement) in fresh)
                {
                    changes.Add(new(owner.Kind, owner.Id, view, placement.Part, placement.Display, placement.Tokens));
                    owners.Set(owner, BlockTemplateMigrationPlan.Change(owners.Find(owner.Kind, owner.Id)!.Views, view, placement.Part,
                        p => p with { Display = display }));
                }
                if (fresh.Count > 0)
                {
                    template.Migrate(template.MigratedTo, (record with { Placements = changes }).ToJson(), template.MigratedAt ?? now);
                    changedTemplates.Add(template);
                }
                placementsChanged += fresh.Count;
                items.Add(new(template.Id, template.Name, template.FieldKey, "already", display, fresh.Count,
                    fresh.Count > 0 ? Texts.T("{0} new placements now name its display.", fresh.Count) : null));
                continue;
            }

            if (BlockTemplateMigrationPlan.ToOverrides(template, uses.Count))
            {
                var (owner, view, placement) = uses[0];
                var change = new PlacementChange(owner.Kind, owner.Id, view, placement.Part, placement.Display, placement.Tokens);
                owners.Set(owner, BlockTemplateMigrationPlan.Change(owners.Find(owner.Kind, owner.Id)!.Views, view, placement.Part,
                    p => p with { Tokens = BlockTemplateMigrationPlan.Merge(template.Tokens, p.Tokens) }));
                template.Migrate(BlockTemplateMigrationPlan.Overrides, new TemplateMigrationRecord(null, [change]).ToJson(), now);
                changedTemplates.Add(template);
                placementsChanged++;
                items.Add(new(template.Id, template.Name, template.FieldKey, BlockTemplateMigrationPlan.Overrides, null, 1));
                continue;
            }

            var key = BlockTemplateMigrationPlan.DisplayKeyOf(template.Id);
            FieldVersionInfo? field;
            try { field = await fields.GetFieldVersionAsync(template.FieldKey, 0, ct); }
            catch (ExternalApiException e) { items.Add(Skipped(template, e.Detail)); continue; }
            if (field is null) { items.Add(Skipped(template, Texts.T("DynamicFields has no published field '{0}'.", template.FieldKey))); continue; }

            if (!command.DryRun)
            {
                try
                {
                    var version = await displays.VersionAsync(template.FieldKey, key, ct) ?? 0;
                    await displays.SaveDraftAsync(template.FieldKey, key, version, BlockTemplateMigrationPlan.Draft(template, field), ct);
                }
                catch (ExternalApiException e)
                {
                    items.Add(Skipped(template, e.Problems.Count > 0 ? string.Join(" ", e.Problems.Select(p => p.Message)) : e.Detail));
                    continue;
                }
            }

            var placementChanges = new List<PlacementChange>();
            foreach (var (owner, view, placement) in uses)
            {
                if (placement.Display is not null) continue; // it names a display already: leave it
                placementChanges.Add(new(owner.Kind, owner.Id, view, placement.Part, placement.Display, placement.Tokens));
                owners.Set(owner, BlockTemplateMigrationPlan.Change(owners.Find(owner.Kind, owner.Id)!.Views, view, placement.Part,
                    p => p with { Display = key }));
            }
            template.Migrate(BlockTemplateMigrationPlan.DisplayPrefix + key, new TemplateMigrationRecord(key, placementChanges).ToJson(), now);
            changedTemplates.Add(template);
            placementsChanged += placementChanges.Count;
            items.Add(new(template.Id, template.Name, template.FieldKey, "display", key, placementChanges.Count));
        }

        if (!command.DryRun)
        {
            await owners.SaveAsync(me, now, ct);
            foreach (var template in changedTemplates) await templates.UpdateAsync(template, ct);
        }
        return new BlockTemplateMigrationReport(command.DryRun, placementsChanged, items);
    }

    private static BlockTemplateMigrationItem Skipped(BlockTemplate template, string why) =>
        new(template.Id, template.Name, template.FieldKey, "skipped", null, 0, why);
}

public sealed class RevertBlockTemplateMigrationHandler(IRepository<BlockTemplate> templates, IRepository<PostDesign> designs,
    IRepository<DocumentTemplate> documents, IAccessScopes access, TimeProvider clock)
    : ICommandHandler<RevertBlockTemplateMigrationCommand, Result<BlockTemplateMigrationReport>>
{
    public async ValueTask<Result<BlockTemplateMigrationReport>> Handle(RevertBlockTemplateMigrationCommand command, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me) return Result<BlockTemplateMigrationReport>.Unauthorized(Texts.T("Sign in first."));
        var now = clock.GetUtcNow();
        var owners = new MigrationOwners(designs, documents);
        await owners.LoadAsync(ct);

        var items = new List<BlockTemplateMigrationItem>();
        var placementsChanged = 0;
        foreach (var template in (await templates.ListAsync(ct)).Where(t => t.MigratedTo is not null).OrderBy(t => t.Id))
        {
            var record = TemplateMigrationRecord.Parse(template.MigrationJson);
            var restored = 0;
            foreach (var change in record?.Placements ?? [])
            {
                // Only a placement that still names the template goes back; one the editors changed since keeps their change.
                if (owners.Find(change.Owner, change.OwnerId) is not { } owner) continue;
                if (owner.Views[change.View].AllPlacements.FirstOrDefault(p => p.Part == change.Part) is not { } placement
                    || placement.BlockTemplateId != template.Id) continue;
                owners.Set(owner, BlockTemplateMigrationPlan.Change(owner.Views, change.View, change.Part,
                    p => p with { Display = change.DisplayBefore, Tokens = change.TokensBefore }));
                restored++;
            }
            placementsChanged += restored;
            items.Add(new(template.Id, template.Name, template.FieldKey, "reverted", record?.Display, restored,
                record?.Display is { } display ? Texts.T("The display draft '{0}' stays in DynamicFields; delete it there if it is not wanted.", display) : null));
            template.Unmigrate();
            await templates.UpdateAsync(template, ct);
        }
        await owners.SaveAsync(me, now, ct);
        return new BlockTemplateMigrationReport(false, placementsChanged, items);
    }
}
