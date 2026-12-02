using System.Text.Json;
using System.Text.Json.Nodes;
using soft.square.net.DynamicFields.Rendering.Model;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>One row of the display's outline in Structure: a node, how deep it is, and what it shows.</summary>
public sealed record DisplayOutlineRow(string? Id, string Kind, string? Property, string? As, int Depth, bool HasTokens);

/// <summary>
/// The <b>edit display</b> mode on a placement (SEO rollout wave 7a): the display itself is edited, not this page's
/// overrides. Structure shows the display's tree for the current view (the tree that view shows: its own, else the one it
/// falls back to, as DynamicFields picks it); Properties edits the selected node's tokens; the view switcher picks the
/// device tree. It saves to the display's <b>draft</b> (DynamicFields, <c>dynamicfields.displays</c>), so every page showing
/// the display gets it once published; publishing is the same action and right as in the field builder.
/// The trees are DynamicFields' JSON, kept as is: what this mode doesn't edit (options, conditions, texts) is never lost.
/// </summary>
public sealed class DisplayEdit
{
    private readonly Stack<JsonObject> _undo = new();

    /// <summary>The schema.org properties whose values have an SEO role on the page (title, lead image, byline, date).</summary>
    public static IReadOnlySet<string> RoleSchema { get; } = new HashSet<string>(StringComparer.Ordinal)
        { "headline", "name", "image", "author", "datePublished", "dateModified" };

    /// <summary>The field's values with an SEO role (by <see cref="RoleSchema"/>).</summary>
    public static IReadOnlySet<string> RolesOf(RenderField? field) =>
        field?.Properties.Where(p => p.SchemaProperty is { } s && RoleSchema.Contains(s)).Select(p => p.Key).ToHashSet(StringComparer.Ordinal)
        ?? [];

    private readonly IReadOnlySet<string> _roles;

    public DisplayEdit(string contentId, string field, int fieldVersion, DisplayDraft loaded, IReadOnlySet<string>? roleProperties = null)
    {
        _roles = roleProperties ?? new HashSet<string>();
        ContentId = contentId;
        Field = field;
        FieldVersion = fieldVersion;
        Loaded = loaded;
        Trees = (JsonObject)loaded.Trees.DeepClone();
    }

    public string ContentId { get; }
    public string Part => "content:" + ContentId;
    public string Field { get; }
    public int FieldVersion { get; }
    public string Key => Loaded.Key;

    /// <summary>The draft as last read or saved.</summary>
    public DisplayDraft Loaded { get; private set; }

    /// <summary>The trees as edited.</summary>
    public JsonObject Trees { get; private set; }

    public string? SelectedNode { get; private set; }

    public bool Dirty => !JsonNode.DeepEquals(Trees, Loaded.Trees);

    public bool CanUndo => _undo.Count > 0;

    /// <summary>Whether the display is new (the field's starter, not saved as a display of the tenant yet).</summary>
    public bool IsNew => Loaded.Version == 0;

    /// <summary>The tree key a view edits: the one it shows.</summary>
    public string TreeOf(string view) => DisplayPromotion.SourceTree(Trees, DisplayPromotion.DeviceOf(view));

    /// <summary>Whether the view's device has a tree of its own.</summary>
    public bool HasOwnTree(string view) => Trees[DisplayPromotion.DeviceOf(view)] is JsonObject;

    /// <summary>The outline of the tree a view shows, depth first.</summary>
    public IReadOnlyList<DisplayOutlineRow> Outline(string view)
    {
        var rows = new List<DisplayOutlineRow>();
        void Walk(JsonObject node, int depth)
        {
            rows.Add(new((string?)node["id"], (string?)node["kind"] ?? "", (string?)node["property"], (string?)node["as"], depth,
                node["tokens"] is JsonObject { Count: > 0 }));
            if (node["children"] is JsonArray children)
                foreach (var child in children.OfType<JsonObject>()) Walk(child, depth + 1);
        }
        if (Trees[TreeOf(view)] is JsonObject tree) Walk(tree, 0);
        return rows;
    }

    public void Select(string? node) => SelectedNode = node;

    /// <summary>The tokens of a node in the tree a view shows (string values; a per-breakpoint value shows its base).</summary>
    public IReadOnlyDictionary<string, string> TokensOf(string view, string node)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (Trees[TreeOf(view)] is not JsonObject tree || DisplayPromotion.Find(tree, node, null).Node?["tokens"] is not JsonObject tokens) return result;
        foreach (var (token, value) in tokens)
            if (value?.GetValueKind() == JsonValueKind.String) result[token] = (string)value!;
            else if (value is JsonObject { } responsive && responsive["base"]?.GetValueKind() == JsonValueKind.String) result[token] = (string)responsive["base"]!;
        return result;
    }

    /// <summary>Sets (or with null removes) a shared style token of a node in the tree the view shows.</summary>
    public void SetToken(string view, string node, string token, string? value)
    {
        if (value is not null && !Tokens.IsKnown(token, value)) throw new EditException(L["'{0}' is not a value of the token '{1}'.", value, token]);
        if (token == "level") throw new EditException(L["A display can't set a heading's level."]);
        Change(view, tree =>
        {
            var target = DisplayPromotion.Find(tree, node, null).Node ?? throw new EditException(L["The display has no part '{0}' in this view's tree.", node]);
            if (target["tokens"] is not JsonObject tokens) target["tokens"] = tokens = [];
            if (value is null) tokens.Remove(token); else tokens[token] = value;
            if (tokens.Count == 0) target.Remove("tokens");
        });
    }

    /// <summary>Moves a node one place earlier (-1) or later (1) among its siblings, in the tree the view shows.</summary>
    public void Move(string view, string node, int by) => Change(view, tree =>
    {
        var (target, parent) = DisplayPromotion.Find(tree, node, null);
        if (target is null || parent?["children"] is not JsonArray children) return;
        var at = children.IndexOf(target);
        var to = Math.Clamp(at + by, 0, children.Count - 1);
        if (to == at) return;
        children.RemoveAt(at);
        children.Insert(to, target);
    });

    /// <summary>Leaves a node (and what it holds) out of the tree the view shows. A role node can't be left out (SEO).</summary>
    public void Remove(string view, string node, string? role = null)
    {
        if (role is not null && DesignEditor.SeoRoles.Contains(role))
            throw new EditException(L["The title, the lead image, the byline and the date are part of the page's SEO: they can't be hidden."]);
        Change(view, tree =>
        {
            var (target, parent) = DisplayPromotion.Find(tree, node, null);
            if (target is null) return;
            if (parent?["children"] is not JsonArray children) throw new EditException(L["The display's top node can't be left out."]);
            if (Bound(target).Any(_roles.Contains))
                throw new EditException(L["The title, the lead image, the byline and the date are part of the page's SEO: they can't be hidden."]);
            children.Remove(target);
        });
        if (SelectedNode == node) SelectedNode = null;
    }

    /// <summary>Gives the view's device a tree of its own: a copy of the one it showed (DynamicFields' "Copy into this device").</summary>
    public void OwnTree(string view)
    {
        var device = DisplayPromotion.DeviceOf(view);
        if (Trees[device] is JsonObject) return;
        Snapshot();
        Trees[device] = Trees[TreeOf(view)]!.DeepClone();
    }

    /// <summary>Removes the view's device tree: it shows the one it falls back to again.</summary>
    public void DropOwnTree(string view)
    {
        var device = DisplayPromotion.DeviceOf(view);
        if (Trees[device] is not JsonObject) return;
        Snapshot();
        Trees.Remove(device);
    }

    public void Undo()
    {
        if (_undo.Count > 0) Trees = _undo.Pop();
    }

    /// <summary>The trees as last read or saved.</summary>
    public void Revert()
    {
        _undo.Clear();
        Trees = (JsonObject)Loaded.Trees.DeepClone();
    }

    /// <summary>The draft to save: the loaded one with the edited trees.</summary>
    public DisplayDraft ToSave() => Loaded with { Trees = (JsonObject)Trees.DeepClone() };

    /// <summary>After a save or publish: the answer becomes what is loaded.</summary>
    public void Saved(DisplayDraft saved)
    {
        _undo.Clear();
        Loaded = saved;
        Trees = (JsonObject)saved.Trees.DeepClone();
    }

    /// <summary>The display as edited, for the canvas to render (null when the trees can't be read as a display).</summary>
    public ResolvedDisplay? ToRendered()
    {
        try
        {
            var trees = Trees.Deserialize<DisplayTrees>(RenderJson.Options);
            return trees?.Default is null ? null : new ResolvedDisplay(Key, 0, Loaded.Title, Loaded.Fits, trees, IsDraft: true);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>A starter display (the library's, used while the tenant has none of that key) as a draft to start from.</summary>
    public static DisplayDraft FromStarter(string field, ResolvedDisplay starter) =>
        new(field, starter.Key, starter.Title ?? new Dictionary<string, string> { ["en"] = starter.Key }, starter.Fits,
            JsonSerializer.SerializeToNode(starter.Trees, RenderJson.Options) as JsonObject ?? [], 0);

    private void Change(string view, Action<JsonObject> change)
    {
        if (Trees[TreeOf(view)] is not JsonObject) throw new EditException(L["The display has no tree to edit."]);
        var before = (JsonObject)Trees.DeepClone();
        change((JsonObject)Trees[TreeOf(view)]!);
        if (!JsonNode.DeepEquals(before, Trees)) _undo.Push(before);
    }

    /// <summary>The values a node and the nodes inside it show.</summary>
    private static IEnumerable<string> Bound(JsonObject node)
    {
        if (node["property"]?.GetValueKind() == JsonValueKind.String) yield return (string)node["property"]!;
        if (node["children"] is JsonArray children)
            foreach (var child in children.OfType<JsonObject>())
                foreach (var key in Bound(child)) yield return key;
    }

    private void Snapshot() => _undo.Push((JsonObject)Trees.DeepClone());
}
