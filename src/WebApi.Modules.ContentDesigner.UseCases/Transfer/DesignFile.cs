using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Transfer;

/// <summary>
/// A post design or a document template as a file (<c>contentdesigner.design</c>, version 2: views are Linked or Own,
/// <see cref="DesignFileView"/>; version 1 files, whose views only <c>inheritsFrom</c>, are read and upgraded). Nothing in it is a database
/// id of the tenant it came from: the kind is a field key and version, block templates are named by a key of the file,
/// contents by their field and place among the post's contents of that field, and the displays travel with it by field and
/// key (<see cref="Displays"/>, DynamicFields' <c>dynamicfields.displays</c> bundle). Configuration packs can reuse it.
/// <para>A reader refuses a newer <see cref="FormatVersion"/>, ignores properties it does not know, and leaves what it
/// cannot place out of the arrangement ("unplaced").</para>
/// </summary>
public sealed record DesignFile
{
    public const string FormatName = "contentdesigner.design";
    public const int CurrentVersion = 2;
    public const string TemplateType = "template";
    public const string DesignType = "design";

    /// <summary>The largest file an import reads.</summary>
    public const int MaxLength = 2 * 1024 * 1024;

    public string? Format { get; init; }
    public int FormatVersion { get; init; }

    /// <summary>What it was exported from: <see cref="TemplateType"/> or <see cref="DesignType"/>.</summary>
    public string? Type { get; init; }

    public string? Name { get; init; }
    public string? Description { get; init; }
    public DesignFileKind? Kind { get; init; }
    public DesignFileViews? Views { get; init; }

    /// <summary>The page display the post shows through (<see cref="DesignViews.Format"/>), or null.</summary>
    public string? PageDisplay { get; init; }

    /// <summary>The contents the views place, so they can be found again in another post.</summary>
    public IReadOnlyList<DesignFileContent>? Contents { get; init; }

    public IReadOnlyList<DesignFileBlockTemplate>? BlockTemplates { get; init; }

    /// <summary>DynamicFields' display bundle: the displays the views use, each with the revision it was.</summary>
    public JsonElement? Displays { get; init; }

    public DateTimeOffset? ExportedAt { get; init; }

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
    };

    public JsonElement ToJson() => JsonSerializer.SerializeToElement(this, Json);

    /// <summary>The displays of the bundle, by field and key.</summary>
    public static IReadOnlyList<DisplayName> DisplaysOf(JsonElement? bundle)
    {
        if (bundle is not { ValueKind: JsonValueKind.Object } o || !o.TryGetProperty("displays", out var list) || list.ValueKind != JsonValueKind.Array)
            return [];
        var names = new List<DisplayName>();
        foreach (var item in list.EnumerateArray())
            if (item.ValueKind == JsonValueKind.Object
                && item.TryGetProperty("field", out var field) && field.ValueKind == JsonValueKind.String
                && item.TryGetProperty("key", out var key) && key.ValueKind == JsonValueKind.String)
                names.Add(new(field.GetString()!, key.GetString()!));
        return names;
    }

    /// <summary>Reads a file, or says (in the caller's language) why it is not one.</summary>
    public static (DesignFile? File, string? Refusal) Read(JsonElement json)
    {
        if (json.ValueKind != JsonValueKind.Object) return (null, Texts.T("This is not a design file."));
        if (json.GetRawText().Length > MaxLength) return (null, Texts.T("The file is larger than {0} MB.", MaxLength / (1024 * 1024)));
        DesignFile? file;
        try { file = json.Deserialize<DesignFile>(Json); }
        catch (JsonException e) { return (null, Texts.T("The file cannot be read: {0}", e.Message)); }
        if (file is null || file.Format != FormatName) return (null, Texts.T("This is not a design file."));
        if (file.FormatVersion is < 1 or > CurrentVersion)
            return (null, Texts.T("Version {0} of the design file is not supported (up to {1}).", file.FormatVersion, CurrentVersion));
        if (file.Kind?.Key is not { Length: > 0 }) return (null, Texts.T("The file names no kind."));
        if (file.Views?.Mobile is null) return (null, Texts.T("The file has no mobile view."));
        return (file, null);
    }
}

public sealed record DesignFileKind(string Key, int Version);

/// <summary>The four views. A view missing from a file inherits Mobile.</summary>
public sealed record DesignFileViews(DesignFileView? Mobile, DesignFileView? Tablet, DesignFileView? Desktop, DesignFileView? Amp)
{
    public DesignFileView? this[ViewKind view] => view switch
    {
        ViewKind.Mobile => Mobile,
        ViewKind.Tablet => Tablet,
        ViewKind.Desktop => Desktop,
        _ => Amp
    };
}

/// <summary>
/// One view of a file. Version 2 writes its <see cref="Mode"/> and <see cref="Base"/> (and <see cref="InheritsFrom"/>, the
/// base of a Linked view, for version 1 readers); a version 1 view has only <see cref="InheritsFrom"/>, and is read as the
/// views migration reads it (<see cref="ViewsMigration"/>). A base version is not carried: the importer takes the base's
/// version in the post it lands in.
/// </summary>
public sealed record DesignFileView(IReadOnlyList<Region>? Regions = null, IReadOnlyList<DesignFilePlacement>? Placements = null,
    ViewKind? InheritsFrom = null, ViewMode? Mode = null, ViewKind? Base = null)
{
    /// <summary>The view a Linked view follows (as <see cref="ViewDesign.LinkedTo"/>), or null.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public ViewKind? LinkedTo => Mode switch
    {
        ViewMode.Linked => Base ?? InheritsFrom,
        ViewMode.Own => null,
        _ => InheritsFrom
    };
}

/// <summary>A <see cref="Placement"/> whose block template is a key of the file.</summary>
public sealed record DesignFilePlacement(string Part, string RegionId, int Order = 0, bool Hidden = false, string? Span = null,
    IReadOnlyDictionary<string, string>? Tokens = null, string? BlockTemplate = null, string? Display = null,
    IReadOnlyList<NodeOverride>? Nodes = null, BlockPart? Block = null);

/// <summary>A content the views place (<c>content:{Id}</c>): its block field, and which of the post's contents of it (from 0).</summary>
public sealed record DesignFileContent(string Id, string Field, int Index);

public sealed record DesignFileBlockTemplate(string Key, string Name, string Field, ViewKind View, IReadOnlyList<string>? PartOrder = null,
    IReadOnlyList<string>? HiddenParts = null, IReadOnlyDictionary<string, string>? Tokens = null, JsonElement? Content = null);
