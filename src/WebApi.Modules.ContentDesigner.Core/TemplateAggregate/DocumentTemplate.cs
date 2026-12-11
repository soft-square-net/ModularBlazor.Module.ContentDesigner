using soft.square.net.WebApi.Modules.ContentDesigner.Core;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.Designs;

namespace soft.square.net.WebApi.Modules.ContentDesigner.Core.TemplateAggregate;

/// <summary>
/// A document template: four views for posts of one kind (a DynamicFields root field and the version it was made
/// on). A view may inherit another. One template per kind may be the default, which a post with no design starts from;
/// the use case that makes one the default clears the previous one in the same save.
/// <para>
/// For the template library (L2), a template also has an Arabic name and description next to its <see cref="Name"/> and
/// <see cref="Description"/> (the English ones, or whatever language a template made before L2 was written in), tags and
/// an optional preview image (a Storage file id). The tags are kept twice: as rows (<see cref="TagRows"/>, so the
/// <c>contentdesigner.template-tags</c> lookup lists them in SQL) and as one column, <see cref="TagList"/>
/// (<c>|tag|other|</c>, so <c>contentdesigner.templates</c> filters and shows them in SQL on every engine).
/// </para>
/// </summary>
public sealed class DocumentTemplate : AggregateRoot<int>, ITenantOwned
{
    public const int NameMaxLength = 200;
    public const int DescriptionMaxLength = 1000;
    public const int TagMaxLength = 50;
    public const int MaxTags = 20;

    /// <summary>Room for <see cref="MaxTags"/> tags of <see cref="TagMaxLength"/> with their separators.</summary>
    public const int TagListMaxLength = MaxTags * (TagMaxLength + 1) + 1;

    /// <summary>A Storage file id (a GUID, 36 characters).</summary>
    public const int PreviewAssetIdMaxLength = 36;

    /// <summary>What separates the tags in <see cref="TagList"/>, and starts and ends it.</summary>
    public const char TagSeparator = '|';

    private readonly List<DocumentTemplateTag> _tagRows = [];

    private DocumentTemplate() { } // EF Core

    public string TenantId { get; set; } = "";
    public string Name { get; private set; } = "";
    public string? Description { get; private set; }

    /// <summary>The Arabic name, or null (then <see cref="Name"/> shows in Arabic too).</summary>
    public string? NameAr { get; private set; }

    /// <summary>The Arabic description, or null (then <see cref="Description"/> shows in Arabic too).</summary>
    public string? DescriptionAr { get; private set; }

    /// <summary>
    /// The tags as one column: <c>|news|long-read|</c>, or null when there are none (not empty: Oracle stores an empty
    /// string as NULL).
    /// </summary>
    public string? TagList { get; private set; }

    /// <summary>The tags as rows (one per tag), for the tags lookup.</summary>
    public IReadOnlyCollection<DocumentTemplateTag> TagRows => _tagRows;

    /// <summary>The tags, in the order they were given (lower case, trimmed, each once).</summary>
    public IReadOnlyList<string> Tags => SplitTags(TagList);

    /// <summary>A curated preview image: the id of a Storage file, or null (the library then draws a skeleton).</summary>
    public string? PreviewAssetId { get; private set; }

    /// <summary>The names per language: <c>ar</c> when there is an Arabic name, <c>en</c> (<see cref="Name"/>) always.</summary>
    public IReadOnlyDictionary<string, string> Titles => Languages(NameAr, Name);

    /// <summary>The descriptions per language (none, one or both).</summary>
    public IReadOnlyDictionary<string, string> Descriptions => Languages(DescriptionAr, Description);
    public string Kind { get; private set; } = "";
    public int KindVersion { get; private set; }
    public DesignViews Views { get; private set; } = DesignViews.Starter;
    public bool IsDefault { get; private set; }
    public string CreatedBy { get; private set; } = "";
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public int Version { get; private set; }

    public static DocumentTemplate Create(string name, string? description, string kind, int kindVersion, DesignViews views, string by, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(by)) throw new DomainException(Texts.T("A template needs its author."));
        kind = PostKindKeys.Normalize(kind);
        if (kind.Length == 0 || kind.Length > PostDesignAggregate.PostDesign.KindMaxLength) throw new DomainException(Texts.T("A template is for a kind (a root field key)."));
        if (kindVersion < 1) throw new DomainException(Texts.T("A template is made on a published version of its kind."));
        var template = new DocumentTemplate { Kind = kind, KindVersion = kindVersion, CreatedBy = by, CreatedAt = now, UpdatedAt = now };
        template.Set(name, description, views);
        return template;
    }

    public void Edit(string name, string? description, DesignViews views, DateTimeOffset now)
    {
        Set(name, description, views);
        UpdatedAt = now;
        Version++;
    }

    /// <summary>
    /// Sets what the template library shows: the Arabic name and description, the tags and the preview image. The
    /// English name and description stay those of <see cref="Edit"/>.
    /// </summary>
    public void Describe(string? nameAr, string? descriptionAr, IReadOnlyList<string>? tags, string? previewAssetId, DateTimeOffset now)
    {
        if (nameAr is { } arabic && arabic.Trim().Length > NameMaxLength)
            throw new DomainException(Texts.T("{0} needs a name (at most {1} characters).", "A template", NameMaxLength));
        if (descriptionAr is { Length: > DescriptionMaxLength }) throw new DomainException(Texts.T("A description is at most {0} characters.", DescriptionMaxLength));
        var checkedTags = CheckedTags(tags);
        string? preview = null;
        if (!string.IsNullOrWhiteSpace(previewAssetId))
        {
            if (!Guid.TryParse(previewAssetId.Trim(), out var file) || file == Guid.Empty)
                throw new DomainException(Texts.T("A preview image is a file in Storage (its id)."));
            preview = file.ToString("D");
        }

        NameAr = string.IsNullOrWhiteSpace(nameAr) ? null : nameAr.Trim();
        DescriptionAr = string.IsNullOrWhiteSpace(descriptionAr) ? null : descriptionAr.Trim();
        PreviewAssetId = preview;
        var joined = JoinTags(checkedTags);
        var list = joined.Length == 0 ? null : joined;
        if (list != TagList)
        {
            TagList = list;
            _tagRows.RemoveAll(r => !checkedTags.Contains(r.Tag, StringComparer.Ordinal));
            foreach (var tag in checkedTags.Where(t => _tagRows.All(r => r.Tag != t))) _tagRows.Add(new DocumentTemplateTag(tag));
        }
        UpdatedAt = now;
        Version++;
    }

    /// <summary>
    /// A tag as it is stored: trimmed, lower case, inner spaces as single hyphens. Null when it is empty, too long, or
    /// holds a separator (<c>|</c> or <c>,</c>).
    /// </summary>
    public static string? NormalizeTag(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return null;
        var normal = string.Join('-', tag.Trim().ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return normal.Length > TagMaxLength || normal.Contains(TagSeparator) || normal.Contains(',') ? null : normal;
    }

    /// <summary>The value a <c>contains</c> filter on the lookup's <c>Tags</c> column takes to match one whole tag: <c>|news|</c>.</summary>
    public static string TagFilterValue(string tag) => $"{TagSeparator}{NormalizeTag(tag) ?? tag}{TagSeparator}";

    private static List<string> CheckedTags(IReadOnlyList<string>? tags)
    {
        if (tags is null || tags.Count == 0) return [];
        var normal = new List<string>();
        foreach (var tag in tags)
        {
            var one = NormalizeTag(tag) ?? throw new DomainException(Texts.T("A tag is a word or two of at most {0} characters, without | or a comma.", TagMaxLength));
            if (!normal.Contains(one, StringComparer.Ordinal)) normal.Add(one);
        }
        if (normal.Count > MaxTags) throw new DomainException(Texts.T("A template has at most {0} tags.", MaxTags));
        return normal;
    }

    private static string JoinTags(IReadOnlyList<string> tags) =>
        tags.Count == 0 ? "" : TagSeparator + string.Join(TagSeparator, tags) + TagSeparator;

    private static IReadOnlyList<string> SplitTags(string? list) =>
        string.IsNullOrEmpty(list) ? [] : list.Split(TagSeparator, StringSplitOptions.RemoveEmptyEntries);

    private static Dictionary<string, string> Languages(string? arabic, string? english)
    {
        var texts = new Dictionary<string, string>(StringComparer.Ordinal);
        if (arabic is { Length: > 0 }) texts["ar"] = arabic;
        if (english is { Length: > 0 }) texts["en"] = english;
        return texts;
    }

    public void MakeDefault(bool isDefault, DateTimeOffset now)
    {
        if (IsDefault == isDefault) return;
        IsDefault = isDefault;
        UpdatedAt = now;
        Version++;
    }

    private void Set(string name, string? description, DesignViews views)
    {
        Name = Names.Checked(name, NameMaxLength, "A template");
        if (description is { Length: > DescriptionMaxLength }) throw new DomainException(Texts.T("A description is at most {0} characters.", DescriptionMaxLength));
        Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        Views = views.Checked();
    }
}

/// <summary>One tag of a document template (a row of <c>document_template_tags</c>, owned by the template).</summary>
public sealed class DocumentTemplateTag
{
    private DocumentTemplateTag() { } // EF Core

    internal DocumentTemplateTag(string tag) => Tag = tag;

    public int Id { get; private set; }

    /// <summary>The tag, as <see cref="DocumentTemplate.NormalizeTag"/> stores it.</summary>
    public string Tag { get; private set; } = "";
}

internal static class Names
{
    public static string Checked(string? name, int max, string what)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > max) throw new DomainException(Texts.T("{0} needs a name (at most {1} characters).", what, max));
        return name.Trim();
    }
}
