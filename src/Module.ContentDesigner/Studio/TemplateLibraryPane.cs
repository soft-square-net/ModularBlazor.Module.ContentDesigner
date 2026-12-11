using System.Globalization;
using System.Text.Json;
using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.ModularBlazor.Abstractions.Lookups;
using soft.square.net.ModularBlazor.Abstractions.Preferences;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>What the Templates pane lists: a field's templates (its DynamicFields displays) or the post's templates.</summary>
public enum LibraryScopeKind
{
    Post,
    Field
}

/// <summary>
/// The Templates pane's scope (template library L3), from the studio's selection (<see cref="StudioSession.Target"/>):
/// a content selected → that content's field; a region or nothing → the post. <see cref="RegionId"/> is the region the
/// selection sits in (the breadcrumb's middle step: المنشور › region › field).
/// </summary>
public sealed record LibraryScope(LibraryScopeKind Kind, string PostKind, string? Part = null, string? ContentId = null, string? Field = null,
    string? RegionId = null, string? Holder = null, bool InBody = false)
{
    public bool IsField => Kind == LibraryScopeKind.Field;

    /// <summary>
    /// A content inside another (a paragraph in the body): it is laid out with its holder (<see cref="Holder"/>, the top
    /// content), so it takes no display of its own. The pane lists its field's templates to look at, but offers no apply,
    /// ghost or save (L4: «طبّق» did nothing there).
    /// </summary>
    public bool IsNested => Holder is not null;

    /// <summary>
    /// Whether a field template can apply here: the content has a placement of its own in the view. One inside another
    /// (<see cref="IsNested"/>) or shown through the <c>body</c> part (<see cref="InBody"/>: in reading order, no display
    /// of its own) has none; the pane then lists its templates to look at only, with no apply, ghost or save.
    /// </summary>
    public bool CanApply => IsField && !IsNested && !InBody;

    /// <summary>The scope of the session's selection; null while the post is not open.</summary>
    public static LibraryScope? Of(StudioSession session)
    {
        if (session.Workspace?.Post is not { } post) return null;
        var selected = session.Selected;
        var region = selected is null || session.Current is not { } current ? null
            : DesignEditor.IsRegion(selected) ? selected[DesignEditor.RegionPrefix.Length..]
            : DesignEditor.FindPlacement(current, selected)?.RegionId;
        if (session.Target is { Part: { } part } && DesignEditor.IsContent(part) && session.FieldOf(part["content:".Length..]) is { } field)
        {
            var nested = NestedBlocks.IsNested(session.Document, part);
            var placed = session.Current is { } view && DesignEditor.FindPlacement(view, part) is not null;
            return new LibraryScope(LibraryScopeKind.Field, post.Kind, part, part["content:".Length..], field, region,
                nested ? NestedBlocks.TopPart(session.Document, part) : null, InBody: !nested && !placed);
        }
        return new LibraryScope(LibraryScopeKind.Post, post.Kind, RegionId: region);
    }

    /// <summary>The key the scope's list is cached and remembered under (a new scope starts a new list).</summary>
    public string Key => IsField ? "field:" + Field : "post:" + PostKind;
}

/// <summary>
/// The Templates pane's filter chips, remembered per user in <see cref="IUserPreferences"/> (<c>contentdesigner</c> /
/// <c>studio.templates.filters</c>): the origin (الكل، المستخدم، المؤسسة، الأساسية، قوالبي), "made for this view",
/// "ready for AMP" and the tags; the search box is not remembered.
/// </summary>
public sealed record LibraryFilters
{
    public const string PreferencesModule = "contentdesigner";
    public const string PreferencesKey = "studio.templates.filters";

    /// <summary><c>all</c>, <c>used</c> (the displays this post already uses), <c>tenant</c>, <c>starter</c> or <c>mine</c>.</summary>
    public string Origin { get; init; } = Origins.All;

    /// <summary>Only displays with a layout of their own for the current view.</summary>
    public bool ForView { get; init; }

    /// <summary>Only displays ready for AMP.</summary>
    public bool AmpReady { get; init; }

    /// <summary>The field templates' tag chips (DynamicFields' display tags).</summary>
    public IReadOnlyList<string> Tags { get; init; } = [];

    /// <summary>
    /// The post templates' tag chips (the Content Designer's template tags): a vocabulary of their own, so a field tag
    /// never filters the post templates, where its chip is not shown (L4: the post scope listed nothing, with no chip on).
    /// </summary>
    public IReadOnlyList<string> PostTags { get; init; } = [];

    public bool IsEmpty => Origin == Origins.All && !ForView && !AmpReady && Tags.Count == 0 && PostTags.Count == 0;

    /// <summary>The tag chips that apply to the scope.</summary>
    public IReadOnlyList<string> TagsOf(LibraryScope scope) => scope.IsField ? Tags : PostTags;

    public static class Origins
    {
        public const string All = "all";
        public const string Used = "used";
        public const string Tenant = "tenant";
        public const string Starter = "starter";
        public const string Mine = "mine";

        /// <summary>The chips in the order the pane shows them (Arabic first: الكل، المستخدم، المؤسسة، الأساسية، قوالبي).</summary>
        public static readonly string[] Chips = [All, Used, Tenant, Starter, Mine];
    }

    /// <summary>The filters the lookup is asked with, for a scope and the current view.</summary>
    public IReadOnlyList<LookupFilter> ToLookupFilters(LibraryScope scope, string view)
    {
        var filters = new List<LookupFilter>();
        if (scope.IsField) filters.Add(new LookupFilter("Field", "eq", scope.Field));
        if (Origin is Origins.Tenant or Origins.Starter or Origins.Mine) filters.Add(new LookupFilter("Origin", "eq", Origin));
        if (scope.IsField && ForView && view != Views.Amp) filters.Add(new LookupFilter("Views", "contains", $"|{DisplayPromotion.DeviceOf(view)}|"));
        if (scope.IsField && (AmpReady || (ForView && view == Views.Amp))) filters.Add(new LookupFilter("AmpReady", "eq", "true"));
        filters.AddRange(TagsOf(scope).Select(TemplateLibrary.TagFilter));
        return filters;
    }

    /// <summary>The filters with the scope's tag chip turned on, or off when it was on.</summary>
    public LibraryFilters WithTag(string tag, LibraryScope scope)
    {
        var tags = TagsOf(scope);
        IReadOnlyList<string> toggled = tags.Contains(tag, StringComparer.Ordinal) ? [.. tags.Where(t => t != tag)] : [.. tags, tag];
        return scope.IsField ? this with { Tags = toggled } : this with { PostTags = toggled };
    }

    public static async Task<LibraryFilters> LoadAsync(IUserPreferences? preferences, CancellationToken ct = default)
    {
        if (preferences is null) return new LibraryFilters();
        try { return await preferences.GetAsync<LibraryFilters>(PreferencesModule, PreferencesKey, ct) ?? new LibraryFilters(); }
        catch (Exception e) when (e is UserPreferenceException or HttpRequestException or JsonException or InvalidOperationException)
        {
            return new LibraryFilters(); // no preferences now: the chips start empty
        }
    }

    public async Task SaveAsync(IUserPreferences? preferences, CancellationToken ct = default)
    {
        if (preferences is null) return;
        try { await preferences.SetAsync(PreferencesModule, PreferencesKey, IsEmpty ? null : this, ct); }
        catch (Exception e) when (e is UserPreferenceException or HttpRequestException or InvalidOperationException)
        {
            // Not remembered this time; the chips still apply.
        }
    }
}

/// <summary>
/// One card of the Templates pane, from a lookup item: a field template (a <c>dynamicfields.displays</c> item, key
/// <c>{field}/{display}</c>) or a post template (a <c>contentdesigner.templates</c> item). Arabic first: the lookup
/// sends the text in the UI's language.
/// </summary>
public sealed record LibraryCard(string Id, string Key, string Title, string? Origin, IReadOnlyList<string> Tags, IReadOnlyList<string> Views,
    bool AmpReady, bool Published, string? PreviewUrl, string? Description = null, bool IsDefault = false)
{
    private static string? Extra(LookupItem item, string name) =>
        item.Extra?.FirstOrDefault(e => string.Equals(e.Key, name, StringComparison.OrdinalIgnoreCase)).Value;

    /// <summary>A field template; its key is the display key (<c>default</c> for <c>post.news/default</c>).</summary>
    public static LibraryCard FromDisplay(LookupItem item)
    {
        var key = Extra(item, "Key") is { Length: > 0 } own ? own : item.Key[(item.Key.LastIndexOf('/') + 1)..];
        return new LibraryCard(item.Key, key, item.Text, Extra(item, "Origin"), TemplateLibrary.SplitTags(Extra(item, "Tags")),
            TemplateLibrary.SplitTags(Extra(item, "Views")), IsTrue(Extra(item, "AmpReady")),
            Extra(item, "Published") is not { } published || IsTrue(published), Extra(item, "PreviewUrl"));
    }

    /// <summary>A post template; its key is the template's id.</summary>
    public static LibraryCard FromPostTemplate(LookupItem item)
    {
        var card = PostTemplateCard.From(item);
        return new LibraryCard(card.Id, card.Id, card.Title, card.Origin, card.Tags, [], false, true, card.PreviewUrl, card.Description, card.IsDefault);
    }

    private static bool IsTrue(string? value) => string.Equals(value, "true", StringComparison.OrdinalIgnoreCase) || value == "1";

    /// <summary>Whether a display has a layout for a studio view (<c>default</c> serves every web view).</summary>
    public bool Fits(string view) =>
        view == Studio.Views.Amp ? AmpReady : Views.Count == 0 || Views.Contains("default") || Views.Contains(DisplayPromotion.DeviceOf(view));
}

/// <summary>
/// The Templates pane's list for one scope: searched (the lookup's folded Arabic search) and filtered on the server, 20
/// at a time, through <see cref="ILookupService"/> only.
/// </summary>
public sealed class LibraryList(ILookupService lookups)
{
    public const int PageSize = 20;

    public LibraryScope? Scope { get; private set; }
    public List<LibraryCard> Items { get; } = [];
    public IReadOnlyList<string> Tags { get; private set; } = [];
    public bool HasMore { get; private set; }
    public bool Loading { get; private set; }
    public string? Error { get; private set; }
    public int? Total { get; private set; }

    public static string LookupOf(LibraryScope scope) => scope.IsField ? DisplayLibrary.DisplaysLookup : TemplateLibrary.TemplatesLookup;
    public static string TagsLookupOf(LibraryScope scope) => scope.IsField ? DisplayLibrary.TagsLookup : TemplateLibrary.TagsLookup;

    public async Task LoadTagsAsync(LibraryScope scope, CancellationToken ct)
    {
        try
        {
            var page = await lookups.SearchAsync(TagsLookupOf(scope), new LookupQuery { Take = 50 }, ct);
            ct.ThrowIfCancellationRequested(); // a scope left meanwhile must not overwrite the new scope's tags
            Tags = [.. page.Items.Select(i => i.Key)];
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or InvalidOperationException)
        {
            Tags = [];
        }
    }

    /// <summary>
    /// The first page (or with <paramref name="more"/> the next) for a scope, a search and the chips. The "used" chip
    /// resolves the displays the post uses by their keys (<paramref name="used"/>) instead of searching.
    /// </summary>
    public async Task SearchAsync(LibraryScope scope, string? q, LibraryFilters filters, string view, bool more, CancellationToken ct,
        IReadOnlyCollection<string>? used = null)
    {
        if (!more || !Equals(Scope, scope)) { Items.Clear(); Total = null; }
        Scope = scope;
        Loading = true;
        Error = null;
        try
        {
            var lookup = LookupOf(scope);
            var make = scope.IsField ? (Func<LookupItem, LibraryCard>)LibraryCard.FromDisplay : LibraryCard.FromPostTemplate;
            if (filters.Origin == LibraryFilters.Origins.Used && scope.IsField)
            {
                var keys = used ?? [];
                var found = keys.Count == 0 ? [] : await lookups.ResolveAsync(lookup, keys, null, ct);
                Items.Clear();
                Items.AddRange(found.Select(make).Where(c => Matches(c, q)));
                HasMore = false;
                Total = Items.Count;
                return;
            }
            var query = new LookupQuery
            {
                Q = string.IsNullOrWhiteSpace(q) ? null : q.Trim(),
                Parent = scope.IsField ? null : scope.PostKind,
                Filters = filters.ToLookupFilters(scope, view),
                Skip = Items.Count,
                Take = PageSize,
                IncludeTotal = Items.Count == 0
            };
            var page = await lookups.SearchAsync(lookup, query, ct);
            Items.AddRange(page.Items.Select(make));
            HasMore = page.HasMore;
            if (page.Total is { } total) Total = total;
            else if (!page.HasMore) Total = Items.Count;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or InvalidOperationException)
        {
            Error = e.Message;
            HasMore = false;
        }
        finally
        {
            Loading = false;
        }
    }

    /// <summary>A resolved card the search would find (the server folds the same way).</summary>
    private static bool Matches(LibraryCard card, string? q) =>
        string.IsNullOrWhiteSpace(q) || ModularBlazor.Abstractions.Localization.ArabicFold.Contains(card.Title, q)
        || ModularBlazor.Abstractions.Localization.ArabicFold.Contains(card.Key, q)
        || card.Tags.Any(t => ModularBlazor.Abstractions.Localization.ArabicFold.Contains(t, q));
}

/// <summary>
/// Which cards draw their preview: those the browser says are in view, at most <see cref="Batch"/> more per render, so a
/// long list never renders all its previews at once.
/// </summary>
public sealed class LazyPreviews
{
    public const int Batch = 4;

    private readonly HashSet<string> _visible = new(StringComparer.Ordinal);
    private readonly HashSet<string> _drawn = new(StringComparer.Ordinal);
    private readonly List<string> _queue = [];

    /// <summary>A card came into view; true when it waits to be drawn.</summary>
    public bool Seen(string id)
    {
        if (!_visible.Add(id) || _drawn.Contains(id)) return false;
        _queue.Add(id);
        return true;
    }

    /// <summary>Lets the next batch draw; true when some did.</summary>
    public bool Release()
    {
        var next = _queue.Take(Batch).ToList();
        if (next.Count == 0) return false;
        _queue.RemoveRange(0, next.Count);
        _drawn.UnionWith(next);
        return true;
    }

    public bool Waiting => _queue.Count > 0;

    public bool Drawn(string id) => _drawn.Contains(id);

    public void Reset()
    {
        _visible.Clear();
        _drawn.Clear();
        _queue.Clear();
    }
}

/// <summary>
/// DynamicFields' side of the library, by name only (the modules share no types): the lookups the pane lists through
/// and the dialogs it opens (DynamicFields' docs/template-library.md).
/// </summary>
public static class DisplayLibrary
{
    public const string DisplaysLookup = "dynamicfields.displays";
    public const string TagsLookup = "dynamicfields.display-tags";

    /// <summary>Picks a display of a field: <c>PickerParameters</c> with the field key in <c>Values[0]</c>; ids are <c>{field}/{display}</c>.</summary>
    public const string PickDialog = "Module.DynamicFields/pick-display";

    /// <summary>Saves a look as a display draft: <c>{ field, trees, title{ar,en}, … }</c> → <c>{ field, key, id, title, published }</c>.</summary>
    public const string SaveDraftDialog = "Module.DynamicFields/save-display-draft";

    /// <summary>The lookup key of a field's display.</summary>
    public static string Id(string field, string key) => field + "/" + key;
}

/// <summary>What <c>Module.DynamicFields/save-display-draft</c> closes with (web JSON).</summary>
public sealed record SavedDisplayDraft(string Field, string Key, string? Id, IReadOnlyDictionary<string, string>? Title, bool Published);

/// <summary>
/// Numbers in the studio's own screens: Arabic-Indic digits (٠١٢٣٤٥٦٧٨٩) while the UI is Arabic (decision 2), Latin
/// digits otherwise. Published pages keep the tenant's own setting.
/// </summary>
public static class StudioDigits
{
    public static bool Arabic => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar";

    public static string Of(int number) => Of(number.ToString(CultureInfo.InvariantCulture));

    /// <summary>The text with its Western digits written in Arabic-Indic digits when the UI is Arabic.</summary>
    public static string Of(string text)
    {
        if (!Arabic) return text;
        return string.Create(text.Length, text, static (span, source) =>
        {
            for (var i = 0; i < source.Length; i++)
                span[i] = source[i] is >= '0' and <= '9' ? (char)('٠' + (source[i] - '0')) : source[i];
        });
    }
}
