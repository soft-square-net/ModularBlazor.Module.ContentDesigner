using System.Globalization;
using System.Text.Json;
using soft.square.net.ModularBlazor.Abstractions.Shell;
using soft.square.net.Share.All;
using RenderDocument = soft.square.net.ContentDesigner.Rendering.Model.RenderDocument;

namespace soft.square.net.Module.ContentDesigner.Studio;

// The studio hosts Module.Seo's SEO panel without referencing it (SEO rollout wave 4b). Module.Seo declares the panel
// for the Designer's dock with the platform's dock-panel contract:
//   [assembly: DockPanel("seo", "SEO", typeof(SeoPanel), ForStudio = "contentdesigner.designer", ForContext = new[] { "content.post" })]
// so the studio lists and mounts it like its own panes, and a tenant without Module.Seo simply has no such panel. The
// two talk through the page context both already share (IPageContext): the studio says when it saved (the panel checks
// then), in which language it shows the post and that its checks use the display drafts; the panel asks the studio to
// "go to" a finding's place.

/// <summary>The page-context keys of the studio ↔ SEO panel contract.</summary>
public static class SeoKeys
{
    /// <summary>The SEO panel's local id: the studio knows it by a dock-panel id ending in ":seo".</summary>
    public const string PanelId = "seo";

    /// <summary>Set by the studio after each save that changes the page: "{postId}:{n}", n counting up. The panel checks on a new value.</summary>
    public const string Saved = "contentdesigner.saved";

    /// <summary>Set by the studio: the language it shows the post in (BCP 47), which the panel checks.</summary>
    public const string Culture = "contentdesigner.culture";

    /// <summary>Set by the studio to the post id while it has unsaved edits (Validate checks the saved post); cleared otherwise.</summary>
    public const string Unsaved = "contentdesigner.unsaved";

    /// <summary>
    /// Set by the studio to <see cref="DraftDisplays"/> while it hosts the panel (SEO rollout wave 6b): the panel's checks
    /// render with the display <b>drafts</b> (Content's <c>GET /posts/{id}/render?displays=draft</c>, DynamicFields'
    /// draft resolve), so a design change shows in the checks before it is published. Publishing still checks the
    /// published displays. Absent: the published displays.
    /// </summary>
    public const string Displays = "contentdesigner.displays";

    /// <summary>The value of <see cref="Displays"/> (and of Content's <c>displays</c> query) for the drafts.</summary>
    public const string DraftDisplays = "draft";

    /// <summary>Set by the panel: <see cref="SeoGoTo"/> as JSON. The studio goes there and clears it.</summary>
    public const string GoTo = "seo.goto";

    /// <summary>
    /// Set (and cleared at once) by the panel after it saved the post's SEO values through Content: "{new version}". The
    /// studio reads the post's changes then, without waiting for the live message or the next poll.
    /// </summary>
    public const string PanelSaved = "seo.saved";
}

/// <summary>A finding's "go to": the post, and the content (Content's id or a node id) and/or the value it is about.</summary>
public sealed record SeoGoTo(int PostId, string? Content, string? Property, long N)
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    /// <summary>The request in a <see cref="SeoKeys.GoTo"/> value; null when the text is not one (or names nothing).</summary>
    public static SeoGoTo? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            var goTo = JsonSerializer.Deserialize<SeoGoTo>(json, Web);
            return goTo is { PostId: > 0 } && (!string.IsNullOrWhiteSpace(goTo.Content) || !string.IsNullOrWhiteSpace(goTo.Property)) ? goTo : null;
        }
        catch (JsonException) { return null; }
    }

    public string ToJson() => JsonSerializer.Serialize(this, Web);
}

/// <summary>
/// Where a "go to" lands: the part to select on the canvas (<c>content:{id}</c> or <c>prop:{key}</c>; null: none) and
/// the content value to focus in Properties (null: none). <see cref="Found"/> is false when the post has no such place.
/// </summary>
public sealed record SeoTarget(string? Select, string? FocusContent, string? FocusProperty)
{
    public bool Found => Select is not null || FocusContent is not null;
}

/// <summary>Maps a finding's place to the studio's selection.</summary>
public static class SeoTargets
{
    /// <summary>
    /// A content (by Content's id or by any node id in its tree, at any depth) is selected,
    /// and its value <see cref="SeoGoTo.Property"/> focused. A post value with no content selects <c>prop:{key}</c> when
    /// the current view places it. Otherwise nothing is found.
    /// </summary>
    public static SeoTarget Of(SeoGoTo goTo, RenderDocument? document, DView? current)
    {
        var property = string.IsNullOrWhiteSpace(goTo.Property) ? null : goTo.Property.Trim();
        if (!string.IsNullOrWhiteSpace(goTo.Content))
        {
            // By Content's id at any depth (a nested node that is no content has its node id for an id: not that), else by node.
            var content = document is not null && StudioThumbs.Block(document, goTo.Content) is { } named
                    && (NestedBlocks.IsContent(named) || document.Contents.Contains(named))
                ? named
                : ProblemTargets.ContentOf(document, goTo.Content);
            if (content is null) return new(null, null, null);
            var part = "content:" + content.Id;
            // A nested content has no placement: it is on the canvas when what holds it is.
            var shown = current is null || DesignEditor.Exists(current, NestedBlocks.TopPart(document, part))
                || NestedBlocks.IsNested(document, part) && DesignEditor.Exists(current, DesignEditor.Body);
            return new(shown ? part : null, content.Id, property);
        }
        if (property is not null && current is not null && DesignEditor.Exists(current, "prop:" + property))
            return new("prop:" + property, null, null);
        return new(null, null, null);
    }
}

/// <summary>
/// The studio's side of the SEO panel: whether one is there, telling it about saves and the shown language, and its
/// "go to" requests. Behind this interface so the transport (today the page context) can change on its own.
/// </summary>
public interface ISeoPanelLink : IDisposable
{
    /// <summary>Whether the user's studio has the SEO panel (Module.Seo installed and visible to them).</summary>
    bool Present { get; }

    /// <summary>The studio saved something that changes the page: the panel checks.</summary>
    void Saved();

    /// <summary>The language shown and whether there are unsaved edits; only changes are passed on.</summary>
    void Show(string? culture, bool unsaved);

    /// <summary>The panel asks to go to a finding's place (for this post only).</summary>
    event Action<SeoGoTo>? GoTo;

    /// <summary>The panel saved the post's SEO values through Content: the studio catches up.</summary>
    event Action? PanelSaved;
}

/// <summary>
/// <see cref="ISeoPanelLink"/> over the page context. While no SEO panel is present it sets nothing, so a tenant
/// without Module.Seo sees the studio exactly as before.
/// </summary>
public sealed class PageContextSeoLink : ISeoPanelLink
{
    private readonly int _postId;
    private readonly IPageContext _context;
    private readonly Func<bool> _present;
    private long _saves;
    private (string? Culture, bool Unsaved)? _shown;
    private long _lastGoTo = -1;
    private string? _lastPanelSave;
    private bool _drafts;

    /// <param name="present">Whether the SEO panel is there now (asked each time: modules load and unload).</param>
    public PageContextSeoLink(int postId, IPageContext context, Func<bool> present)
    {
        _postId = postId;
        _context = context;
        _present = present;
        _context.Changed += OnContextChanged;
    }

    public bool Present => _present();

    public event Action<SeoGoTo>? GoTo;

    public event Action? PanelSaved;

    public void Saved()
    {
        if (!Present) return;
        AskDrafts();
        _context.Set(SeoKeys.Saved, $"{Id}:{++_saves}");
    }

    /// <summary>The studio's checks use the display drafts (set before the first "check now", so that check uses them too).</summary>
    private void AskDrafts()
    {
        if (_context.Get(SeoKeys.Displays) != SeoKeys.DraftDisplays) _context.Set(SeoKeys.Displays, SeoKeys.DraftDisplays);
        _drafts = true;
    }

    public void Show(string? culture, bool unsaved)
    {
        if (!Present) return;
        if (!_drafts) AskDrafts();
        culture = string.IsNullOrWhiteSpace(culture) ? null : culture;
        if (_shown == (culture, unsaved)) return;
        _shown = (culture, unsaved);
        if (culture is null) _context.Clear(SeoKeys.Culture);
        else _context.Set(SeoKeys.Culture, culture);
        if (unsaved) _context.Set(SeoKeys.Unsaved, Id);
        else _context.Clear(SeoKeys.Unsaved);
    }

    private string Id => _postId.ToString(CultureInfo.InvariantCulture);

    private void OnContextChanged()
    {
        if (_context.Get(SeoKeys.PanelSaved) is { Length: > 0 } version && version != _lastPanelSave)
        {
            _lastPanelSave = version;
            PanelSaved?.Invoke();
        }
        if (SeoGoTo.Parse(_context.Get(SeoKeys.GoTo)) is not { } goTo || goTo.PostId != _postId) return;
        if (goTo.N == _lastGoTo) return; // the same request, seen again while it is being cleared
        _lastGoTo = goTo.N;
        _context.Clear(SeoKeys.GoTo);
        GoTo?.Invoke(goTo);
    }

    public void Dispose()
    {
        _context.Changed -= OnContextChanged;
        if (_shown is null && _saves == 0 && !_drafts) return; // it set nothing
        if (_drafts && _context.Get(SeoKeys.Displays) == SeoKeys.DraftDisplays) _context.Clear(SeoKeys.Displays);
        // The keys go with the studio (the post id key is cleared by the page; another studio may have set them since).
        if (_context.Get(SeoKeys.Saved)?.StartsWith(Id + ":", StringComparison.Ordinal) == true) _context.Clear(SeoKeys.Saved);
        if (_context.Get(SeoKeys.Unsaved) == Id) _context.Clear(SeoKeys.Unsaved);
        if (_shown is not null) _context.Clear(SeoKeys.Culture);
    }
}

/// <summary>Finding the SEO panel among a studio's dock panels.</summary>
public static class SeoPanels
{
    public static bool IsSeo(ShellContribution panel) =>
        panel.Id.EndsWith(":" + SeoKeys.PanelId, StringComparison.Ordinal);

    public static bool Any(IEnumerable<ShellContribution> panels) => panels.Any(IsSeo);
}
