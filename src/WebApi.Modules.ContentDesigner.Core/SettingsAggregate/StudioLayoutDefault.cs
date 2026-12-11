using System.Text;
using System.Text.Json;

namespace soft.square.net.WebApi.Modules.ContentDesigner.Core.SettingsAggregate;

/// <summary>The workspaces of the new studio (new studio layout plan): the tenant sets a default layout for each.</summary>
public static class StudioLayoutWorkspaces
{
    public const string Writer = "writer";
    public const string Editor = "editor";
    public const string Designer = "designer";
    public const string Admin = "admin";

    public static readonly IReadOnlyList<string> All = [Writer, Editor, Designer, Admin];

    public static bool IsValid(string? workspace) => workspace is Writer or Editor or Designer or Admin;
}

/// <summary>
/// A tenant's default for one workspace (new studio layout plan, S5): the dock layout to start from (optional) and the panes
/// the tenant does not offer in that workspace (the dock ids' local names, e.g. <c>ai</c>). One row per tenant and workspace.
/// A user's own saved layout wins over the layout here; this wins over the built-in layout; the hidden panes apply to
/// everyone of the workspace (they are not offered). It never grants: a pane a user may not use stays hidden.
/// </summary>
public sealed class StudioLayoutDefault : AggregateRoot<int>, ITenantOwned
{
    private StudioLayoutDefault() { } // EF Core

    /// <summary>A value (the layout and the hidden list together) is at most 16 KiB, the platform's limit for one preference.</summary>
    public const int MaxBytes = 16 * 1024;

    public const int MaxHidden = 32;
    public const int MaxPaneIdLength = 40;

    /// <summary>Panes the tenant cannot hide: the canvas is the studio, and the Layout manager must stay reachable.</summary>
    public static readonly IReadOnlyList<string> Required = ["canvas", "layouts"];

    public string TenantId { get; set; } = "";

    public string Workspace { get; private set; } = "";

    /// <summary>The dock's layout JSON (an object), or null when the tenant only hides panes.</summary>
    public string? Layout { get; private set; }

    /// <summary>The local ids of the panes the tenant does not offer, as a JSON array.</summary>
    public string Hidden { get; private set; } = "[]";

    public string UpdatedBy { get; private set; } = "";

    public DateTimeOffset UpdatedAt { get; private set; }

    public IReadOnlyList<string> HiddenPanes => JsonSerializer.Deserialize<string[]>(Hidden) ?? [];

    public static StudioLayoutDefault Create(string workspace, string? layout, IEnumerable<string>? hidden, string by, DateTimeOffset now)
    {
        if (!StudioLayoutWorkspaces.IsValid(workspace)) throw new DomainException(Texts.T("The workspace is writer, editor, designer or admin."));
        var row = new StudioLayoutDefault { Workspace = workspace };
        row.Set(layout, hidden, by, now);
        return row;
    }

    public void Set(string? layout, IEnumerable<string>? hidden, string by, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(by)) throw new DomainException(Texts.T("A setting needs the user who changed it."));
        var panes = Normalise(hidden);
        var layoutJson = string.IsNullOrWhiteSpace(layout) ? null : layout;
        if (layoutJson is not null && !IsLayout(layoutJson)) throw new DomainException(Texts.T("The layout is not a dock layout (a JSON object)."));
        var hiddenJson = JsonSerializer.Serialize(panes);
        if (Encoding.UTF8.GetByteCount(layoutJson ?? "") + Encoding.UTF8.GetByteCount(hiddenJson) > MaxBytes)
            throw new DomainException(Texts.T("A layout default is at most 16 KiB."));
        Layout = layoutJson;
        Hidden = hiddenJson;
        UpdatedBy = by;
        UpdatedAt = now;
    }

    private static bool IsLayout(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Object;
        }
        catch (JsonException) { return false; }
    }

    private static List<string> Normalise(IEnumerable<string>? hidden)
    {
        var list = new List<string>();
        foreach (var raw in hidden ?? [])
        {
            var id = raw?.Trim();
            if (string.IsNullOrEmpty(id)) continue;
            if (id.Length > MaxPaneIdLength || id.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or ':')))
                throw new DomainException(Texts.T("A pane id is letters, digits, '-', '_', '.' or ':'."));
            if (Required.Contains(id)) throw new DomainException(Texts.T("The canvas and the Layout manager cannot be hidden."));
            if (!list.Contains(id)) list.Add(id);
        }
        if (list.Count > MaxHidden) throw new DomainException(Texts.T("Too many hidden panes."));
        return list;
    }
}
