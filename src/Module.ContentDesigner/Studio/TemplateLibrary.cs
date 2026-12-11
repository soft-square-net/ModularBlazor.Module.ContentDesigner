using System.Globalization;
using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.ModularBlazor.Abstractions.Lookups;
using soft.square.net.ModularBlazor.Abstractions.Shell;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>
/// The template library's dialogs (L2): their ids, the capability the picker provides, the permission each needs, and
/// how they read Arabic first. The dialogs open right to left unless the UI is in a left-to-right language.
/// </summary>
public static class TemplateLibrary
{
    public const string PickDialog = "Module.ContentDesigner/pick-post-template";
    public const string ApplyDialog = "Module.ContentDesigner/apply-post-template";
    public const string SaveDialog = "Module.ContentDesigner/save-post-template";

    /// <summary>
    /// The dialogs' titles. The host shows a dialog's title as its attribute gives it (it has no lookup), so they are
    /// written in Arabic, the designer's default; a caller with an English UI passes its own <c>DialogOptions.Title</c>.
    /// </summary>
    public const string PickTitle = "اختر قالب منشور";
    public const string ApplyTitle = "طبّق قالب منشور";
    public const string SaveTitle = "احفظ تصميم المنشور قالبًا";

    /// <summary>
    /// The post-template picker capability. The Platform adds it as <c>PickerCapabilities.PostTemplate</c> (L1p); until
    /// the module builds against that release it is spelled here.
    /// </summary>
    public const string PostTemplatePicker = PickerCapabilities.PostTemplate;

    /// <summary>The lookups the picker lists through (the server's <c>ContentDesignerLookups</c>).</summary>
    public const string TemplatesLookup = "contentdesigner.templates";
    public const string TagsLookup = "contentdesigner.template-tags";

    public const string ReadPermission = "contentdesigner.read";
    public const string ArrangePermission = "contentdesigner.arrange";
    public const string TemplatesPermission = "contentdesigner.templates";

    /// <summary>Right to left unless the UI culture is a left-to-right language: Arabic is the designer's default.</summary>
    public static bool Rtl
    {
        get
        {
            var culture = CultureInfo.CurrentUICulture;
            return culture.TextInfo.IsRightToLeft || culture.TwoLetterISOLanguageName is "iv" or "";
        }
    }

    public static string Dir => Rtl ? "rtl" : "ltr";

    /// <summary>The text in the UI's language: Arabic first (then English) unless the UI is English.</summary>
    public static string? Pick(IReadOnlyDictionary<string, string>? texts, string? fallback = null)
    {
        if (texts is null || texts.Count == 0) return fallback;
        string[] order = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "en" ? ["en", "ar"] : ["ar", "en"];
        foreach (var language in order)
            if (texts.TryGetValue(language, out var text) && !string.IsNullOrWhiteSpace(text)) return text;
        return texts.Values.FirstOrDefault(t => !string.IsNullOrWhiteSpace(t)) ?? fallback;
    }

    /// <summary>
    /// Whether the signed-in user holds <paramref name="permission"/> as far as the client knows (the server checks again).
    /// No permission service, or permissions not loaded yet: true, and the server decides.
    /// </summary>
    public static bool Holds(IUserPermissions? permissions, string permission) =>
        permissions is not { IsLoaded: true } || permissions.Has(permission);

    /// <summary>The tags of a lookup row's <c>Tags</c> column (<c>|news|long-read|</c>).</summary>
    public static IReadOnlyList<string> SplitTags(string? list) =>
        string.IsNullOrEmpty(list) ? [] : list.Split('|', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>The value of a <c>Tags contains</c> filter that matches the whole tag.</summary>
    public static LookupFilter TagFilter(string tag) => new("Tags", "contains", $"|{tag.Trim().ToLowerInvariant()}|");

    /// <summary>The tags typed in one box, separated by commas (Arabic or Latin) or new lines.</summary>
    public static IReadOnlyList<string> ParseTags(string? text) =>
        [.. (text ?? "").Split([',', '،', '\n', ';', '؛'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(t => string.Join('-', t.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)))
            .Where(t => t.Length > 0).Distinct(StringComparer.Ordinal)];

    public static IReadOnlyList<ViewKind?>? Views(IReadOnlyList<string>? keys)
    {
        if (keys is not { Count: > 0 }) return null;
        var views = keys.Select(k => Enum.TryParse<ViewKind>(k, ignoreCase: true, out var v) ? v : (ViewKind?)null).Where(v => v is not null).ToList();
        return views.Count > 0 ? views : null;
    }
}

/// <summary>One post template as the picker shows it, from a <c>contentdesigner.templates</c> item.</summary>
public sealed record PostTemplateCard(string Id, string Title, string? Description, IReadOnlyList<string> Tags, string? PreviewUrl, string? Origin,
    string? Kind, bool IsDefault)
{
    public static PostTemplateCard From(LookupItem item)
    {
        string? Extra(string name) =>
            item.Extra?.FirstOrDefault(e => string.Equals(e.Key, name, StringComparison.OrdinalIgnoreCase)).Value;
        var english = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "en";
        var description = english ? Extra("DescriptionEn") ?? Extra("Description") : Extra("Description") ?? Extra("DescriptionEn");
        return new PostTemplateCard(item.Key, item.Text, string.IsNullOrWhiteSpace(description) ? null : description,
            TemplateLibrary.SplitTags(Extra("Tags")), Extra("PreviewUrl"), Extra("Origin"), Extra("Kind"),
            string.Equals(Extra("IsDefault"), "true", StringComparison.OrdinalIgnoreCase));
    }

    public PickedItem Picked() => new(Id, Title, PreviewUrl, null, Description);
}

/// <summary>
/// The picker of post templates (<c>Module.ContentDesigner/pick-post-template</c>): one post kind's templates, through
/// the <c>contentdesigner.templates</c> lookup only, searched and filtered by tag on the server, 20 at a time.
/// </summary>
public sealed class PostTemplatePickerModel(ILookupService lookups, PickerParameters? parameters)
{
    public const int PageSize = 20;

    /// <summary>The post kind (<see cref="PickerParameters.Values"/>[0]), or null: every kind.</summary>
    public string? Kind { get; } = parameters?.Values is { Count: > 0 } values && !string.IsNullOrWhiteSpace(values[0]) ? values[0].Trim() : null;

    public bool Multiple { get; } = parameters?.Multiple == true;

    public string Query { get; set; } = "";
    public string? Tag { get; set; }
    public List<PostTemplateCard> Items { get; } = [];
    public IReadOnlyList<string> Tags { get; private set; } = [];
    public bool HasMore { get; private set; }
    public List<string> Selected { get; } = [.. parameters?.Selected ?? []];
    private readonly Dictionary<string, PostTemplateCard> _known = [];

    public async Task LoadTagsAsync(CancellationToken ct)
    {
        var page = await lookups.SearchAsync(TemplateLibrary.TagsLookup, new LookupQuery { Take = 50 }, ct);
        Tags = [.. page.Items.Select(i => i.Key)];
    }

    /// <summary>The first page for the current search and tag (<paramref name="more"/>: the next page).</summary>
    public async Task SearchAsync(bool more, CancellationToken ct)
    {
        if (!more) Items.Clear();
        var query = new LookupQuery
        {
            Q = string.IsNullOrWhiteSpace(Query) ? null : Query.Trim(),
            Parent = Kind,
            Filters = Tag is { Length: > 0 } tag ? [TemplateLibrary.TagFilter(tag)] : null,
            Skip = Items.Count,
            Take = PageSize
        };
        var page = await lookups.SearchAsync(TemplateLibrary.TemplatesLookup, query, ct);
        foreach (var card in page.Items.Select(PostTemplateCard.From))
        {
            Items.Add(card);
            _known[card.Id] = card;
        }
        HasMore = page.HasMore;
    }

    public bool IsSelected(string id) => Selected.Contains(id);

    public void Toggle(string id)
    {
        if (Selected.Remove(id)) return;
        if (!Multiple) Selected.Clear();
        Selected.Add(id);
    }

    /// <summary>What the dialog closes with: the ids picked, in order, and enough to show each.</summary>
    public PickerResult Result() =>
        new([.. Selected], [.. Selected.Select(id => _known.TryGetValue(id, out var card) ? card.Picked() : new PickedItem(id, id))]);
}

/// <summary>
/// The confirmation of a post template (<c>Module.ContentDesigner/apply-post-template</c>): the dry run first, then, on
/// Confirm, the apply itself with the version the dry run answered (or only the answer, for a caller that applies through
/// its own session: <see cref="ApplyParameters.ApplyOnConfirm"/> false).
/// </summary>
public sealed class TemplateApplyModel(Func<ContentDesignerClient> api, ApplyParameters parameters)
{
    public ApplyParameters Parameters { get; } = parameters;
    public PostDesignDto? DryRun { get; private set; }
    public ApplyTemplatePreview? Preview => DryRun?.Preview;
    public PostDesignDto? Applied { get; private set; }

    public bool CanConfirm => Preview is not null && Applied is null;

    public async Task LoadAsync(CancellationToken ct)
    {
        var version = Parameters.Version;
        if (version is null)
        {
            var design = await api().GetDesignAsync(Parameters.PostId, ct);
            version = design.Version;
        }
        DryRun = await api().ApplyTemplateAsync(Parameters.PostId, Request(version.Value), dryRun: true, ct);
    }

    /// <summary>Applies (or only confirms) and answers what the dialog closes with.</summary>
    public async Task<ApplyAnswer> ConfirmAsync(CancellationToken ct)
    {
        if (DryRun is null) throw new InvalidOperationException("The dry run has not answered.");
        if (Parameters.ApplyOnConfirm)
            Applied = await api().ApplyTemplateAsync(Parameters.PostId, Request(DryRun.Version), dryRun: false, ct);
        return new ApplyAnswer(Applied is not null, Parameters.TemplateId, Applied?.Version ?? DryRun.Version,
            [.. (Preview?.Views ?? []).Where(v => v.Applied && v.Changed).Select(v => v.View)]);
    }

    private ApplyRequest Request(int version) =>
        new() { Version = version, TemplateId = Parameters.TemplateId, Views = TemplateLibrary.Views(Parameters.Views) };
}

/// <summary>
/// What <c>Module.ContentDesigner/apply-post-template</c> is opened with (web JSON):
/// <c>{ postId, templateId, version?, views?: ["mobile", …], applyOnConfirm?: true }</c>. Without a version, the
/// design's current one is read.
/// </summary>
public sealed record ApplyParameters(int PostId, int TemplateId, int? Version = null, IReadOnlyList<string>? Views = null, bool ApplyOnConfirm = true);

/// <summary>
/// What <c>apply-post-template</c> closes with on Confirm (web JSON): <c>{ applied, templateId, version, views }</c>:
/// whether it applied, the design's version after it (or the one confirmed), and the views that change. Canceled: nothing.
/// </summary>
public sealed record ApplyAnswer(bool Applied, int TemplateId, int Version, IReadOnlyList<string> Views);

/// <summary>
/// What <c>Module.ContentDesigner/save-post-template</c> is opened with (web JSON):
/// <c>{ postId, titles?: { ar, en }, descriptions?: { ar, en }, tags?: [], previewAssetId?, makeDefault? }</c>, all
/// but the post suggestions the user edits.
/// </summary>
public sealed record SaveParameters(int PostId, IReadOnlyDictionary<string, string>? Titles = null, IReadOnlyDictionary<string, string>? Descriptions = null,
    IReadOnlyList<string>? Tags = null, string? PreviewAssetId = null, bool MakeDefault = false);

/// <summary>
/// The form of <c>save-post-template</c>: the Arabic and English titles (one is needed), descriptions and tags; Save
/// writes the post's draft as a template of its kind (<c>POST /posts/{id}/design/save-as-template</c>).
/// </summary>
public sealed class TemplateSaveModel(Func<ContentDesignerClient> api, SaveParameters parameters)
{
    public const int NameMax = 200;
    public const int DescriptionMax = 1000;

    public SaveParameters Parameters { get; } = parameters;
    public string TitleAr { get; set; } = parameters.Titles?.GetValueOrDefault("ar") ?? "";
    public string TitleEn { get; set; } = parameters.Titles?.GetValueOrDefault("en") ?? "";
    public string DescriptionAr { get; set; } = parameters.Descriptions?.GetValueOrDefault("ar") ?? "";
    public string DescriptionEn { get; set; } = parameters.Descriptions?.GetValueOrDefault("en") ?? "";
    public string TagsText { get; set; } = string.Join("، ", parameters.Tags ?? []);
    public bool MakeDefault { get; set; } = parameters.MakeDefault;

    public bool HasTitle => !string.IsNullOrWhiteSpace(TitleAr) || !string.IsNullOrWhiteSpace(TitleEn);

    /// <summary>The request: the English title is the name (else the Arabic one), the Arabic title its Arabic name.</summary>
    public SaveAsTemplateRequest Request() => new()
    {
        Name = (string.IsNullOrWhiteSpace(TitleEn) ? TitleAr : TitleEn).Trim(),
        NameAr = string.IsNullOrWhiteSpace(TitleAr) ? null : TitleAr.Trim(),
        Description = string.IsNullOrWhiteSpace(DescriptionEn) ? null : DescriptionEn.Trim(),
        DescriptionAr = string.IsNullOrWhiteSpace(DescriptionAr) ? null : DescriptionAr.Trim(),
        Tags = TemplateLibrary.ParseTags(TagsText),
        PreviewAssetId = Parameters.PreviewAssetId,
        MakeDefault = MakeDefault
    };

    public Task<DocumentTemplateDto> SaveAsync(CancellationToken ct) => api().SaveDesignAsTemplateAsync(Parameters.PostId, Request(), ct);
}
