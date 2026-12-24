using soft.square.net.ContentDesigner.Rendering.Model;
using System.Text.Json;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>How the panels name things: a part, a content, a region, a feed event.</summary>
public static class StudioText
{
    /// <summary>"Headline", "Paragraph: Doors opened at…", "Row · row-1", "Items (the other contents)".</summary>
    public static string Title(StudioSession session, string id)
    {
        if (DesignEditor.IsRegion(id))
        {
            var regionId = DesignEditor.RegionId(id);
            var region = session.Current is { } view ? DesignEditor.FindRegion(view, regionId) : null;
            return region is null ? L["Region {0}", regionId] : $"{RegionKind(region.Kind)} · {region.Id}";
        }
        if (id == DesignEditor.Body) return L["Body (the body tree and the other contents, in reading order)"];
        if (id.StartsWith("prop:", StringComparison.Ordinal))
        {
            var key = id["prop:".Length..];
            return session.Workspace?.KindValues.FirstOrDefault(v => v.Key == key)?.Label ?? key;
        }
        if (id.StartsWith("content:", StringComparison.Ordinal)) return Content(session, id["content:".Length..]);
        if (DesignEditor.IsBlock(id))
            return session.Current is { } shown && DesignEditor.FindPlacement(shown, id)?.Block is { } block ? BlockLabel(block.Template) : id;
        return id;
    }

    /// <summary>The name of a block template of the catalog ("related-links" → "Related links").</summary>
    public static string BlockLabel(string template) => template switch
    {
        BlockCatalog.RelatedLinks => L["Related links"],
        BlockCatalog.AdSlot => L["Ad slot"],
        BlockCatalog.WidgetArea => L["Widget area"],
        _ => template
    };

    /// <summary>A content: its field's label and the start of its first text.</summary>
    public static string Content(StudioSession session, string contentId)
    {
        var content = session.Workspace?.Contents.FirstOrDefault(c => c.ContentId == contentId);
        var label = content?.FieldLabel ?? (content is null ? L["Content"].Value : Field(content.FieldKey));
        var block = session.Shown is { } document ? StudioThumbs.Block(document, contentId) : null;
        var text = block is null ? null : FirstText(block.Content);
        return text is null || CanvasHtml.PlainText(text) is not { Length: > 0 } words ? label : $"{label}: {Shorten(words, 48)}";
    }

    public static string? FirstText(JsonElement content)
    {
        if (content.ValueKind != JsonValueKind.Object) return null;
        foreach (var property in content.EnumerateObject())
        {
            if (property.Value.ValueKind == JsonValueKind.String && property.Value.GetString() is { Length: > 0 } s && !LooksLikeId(s)) return s;
            if (property.Value.ValueKind == JsonValueKind.Array)
                foreach (var item in property.Value.EnumerateArray())
                    if (item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 } t && !LooksLikeId(t)) return t;
        }
        return null;
    }

    private static bool LooksLikeId(string s) => s.StartsWith("http", StringComparison.OrdinalIgnoreCase) || Guid.TryParse(s, out _) || s.StartsWith("asset-", StringComparison.Ordinal);

    public static string Shorten(string text, int max)
    {
        var line = text.ReplaceLineEndings(" ").Trim();
        return line.Length <= max ? line : line[..(max - 1)].TrimEnd() + "…";
    }

    /// <summary>"content.updated" → "updated"; with the content it is about.</summary>
    public static string Event(StudioSession session, FeedEvent e)
    {
        var what = L[e.Type.Contains('.') ? e.Type[(e.Type.IndexOf('.') + 1)..].Replace('-', ' ') : e.Type].Value;
        var about = e.ContentId is { } id ? Content(session, id) : L["the post"].Value;
        if (e.Type == "content.validation-failed") return L["{0}: refused by Content's validation", about];
        return e.Stage is { Length: > 0 } stage ? $"{about}: {what} ({Stage(stage)})" : $"{about}: {what}";
    }

    /// <summary>The newsroom stages of a content, in the order work moves through them.</summary>
    public static readonly string[] Stages = ["assigned", "in-progress", "submitted", "in-review", "accepted", "returned"];

    /// <summary>"in-progress" → "in progress".</summary>
    public static string Stage(string stage) => L[stage.Replace('-', ' ').ToLowerInvariant()];

    /// <summary>"ReadyForDesk" → "Ready for desk": a NewsRoom project's state.</summary>
    public static string ProjectState(string state) =>
        L[string.Concat(state.Select((c, i) => i > 0 && char.IsUpper(c) ? " " + char.ToLowerInvariant(c) : c.ToString()))];

    /// <summary>"Section" in the UI's language. The design keeps the English kind.</summary>
    public static string RegionKind(string kind) => L[kind];

    /// <summary>A post value's kind as DynamicFields names it ("RichText"), in words.</summary>
    public static string ValueKind(string kind) => ValueKinds.TryGetValue(kind, out var name) ? L[name] : kind;

    /// <summary>DynamicFields' value kinds and their names here.</summary>
    internal static readonly IReadOnlyDictionary<string, string> ValueKinds = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Text"] = "Text", ["RichText"] = "Rich text", ["Integer"] = "Whole number", ["Decimal"] = "Decimal number",
        ["Boolean"] = "Yes or no", ["Date"] = "Date", ["DateTime"] = "Date and time", ["Url"] = "Address (URL)", ["Choice"] = "Choice",
        ["Asset"] = "File", ["Keyword"] = "Keyword", ["Term"] = "Term", ["Lookup"] = "Lookup"
    };

    /// <summary>What a part is: a post value ("prop"), a content or the items.</summary>
    public static string PartKind(string id) => L[id.Split(':')[0]];

    /// <summary>A style token's or a token value's name; one with no translation (h1, 16-9, a number) shows as it is.</summary>
    public static string Token(string token) => L[token];

    /// <summary>A block field's name: "block.video" → "Video".</summary>
    public static string Field(string fieldKey) => RenderMapping.Label(fieldKey);

    /// <summary>A unit's name in the UI's language; its id's start when Organization did not name it.</summary>
    public static string Unit(Guid unitId, string? nameEn, string? nameAr)
    {
        var arabic = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar";
        var name = arabic ? nameAr ?? nameEn : nameEn ?? nameAr;
        return string.IsNullOrWhiteSpace(name) ? L["unit {0}", unitId.ToString()[..8]] : name;
    }

    /// <summary>A stage's badge style: the theme's palette, by how far the content is.</summary>
    public static string StageClass(string stage) => stage.ToLowerInvariant() switch
    {
        "accepted" or "published" or "approved" => "cd-stage cd-stage--done",
        "rejected" or "returned" => "cd-stage cd-stage--back",
        "submitted" or "review" or "in-review" => "cd-stage cd-stage--review",
        "in-progress" => "cd-stage cd-stage--work",
        _ => "cd-stage"
    };

    public static string When(DateTimeOffset at) => at.ToLocalTime().ToString("HH:mm:ss");

    /// <summary>A time today as the hour, another day's with its date.</summary>
    public static string Until(DateTimeOffset at) =>
        at.ToLocalTime().ToString(at.ToLocalTime().Date == DateTimeOffset.Now.Date ? "HH:mm" : "yyyy-MM-dd HH:mm");

    /// <summary>Who holds a content's lock, and until when without more activity.</summary>
    public static string Lock(WorkspaceLock held) =>
        held.Mine
            ? L["You hold the lock of this content until {0}.", Until(held.ExpiresAt)]
            : L["Locked by {0} until {1}.", Holder(held), Until(held.ExpiresAt)];

    /// <summary>A lock holder's name; their id's start when Organization did not name them.</summary>
    public static string Holder(WorkspaceLock held) =>
        held.HolderName is { Length: > 0 } name ? name : held.HolderId.Length > 8 ? held.HolderId[..8] : held.HolderId;
}
