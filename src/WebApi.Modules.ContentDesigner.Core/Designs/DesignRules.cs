using System.Text.Json.Serialization;

namespace soft.square.net.WebApi.Modules.ContentDesigner.Core.Designs;

[JsonConverter(typeof(JsonStringEnumConverter<ProblemSeverity>))]
public enum ProblemSeverity
{
    Warning,
    Error
}

/// <summary>
/// One finding of the checks, for the studio's Problems panel. <see cref="View"/> is null for the whole design;
/// <see cref="Path"/> is a JSON Pointer into the design (<c>/mobile/placements/3</c>) or the document.
/// An error blocks publication; a warning does not. <see cref="Message"/> is in the request's language.
/// <see cref="IssueCode"/> and <see cref="Args"/>: for a problem DynamicFields found (<see cref="Code"/> <c>content</c>),
/// its stable issue code (<c>required</c>, <c>max-length</c>, …) and the values its text names; null otherwise.
/// </summary>
public sealed record DesignProblem(ViewKind? View, ProblemSeverity Severity, string Code, string Path, string Message, string? NodeId = null,
    string? IssueCode = null, IReadOnlyDictionary<string, string>? Args = null);

/// <summary>A root value of the post's kind (a DynamicFields property of the root field version).</summary>
public sealed record KindValue(string Key, bool Required, string? SchemaProperty = null);

/// <summary>A content attached to the post: its id, node id, field, reading order and whether the post requires it.</summary>
public sealed record DesignContent(string Id, string NodeId, string FieldKey, int FieldVersion, int Order, bool Required,
    IReadOnlyDictionary<string, string>? Style = null);

/// <summary>A block template a placement names: its field and view.</summary>
public sealed record BlockTemplateRef(string FieldKey, ViewKind View);

/// <summary>How a field renders: a renderer of its own (else the fallback) and an AMP variant.</summary>
public sealed record RendererSupport(bool HasRenderer, bool HasAmp);

/// <summary>
/// What the checks need to know about the post, gathered by the caller (Content and DynamicFields, over HTTP).
/// <see cref="FieldStyles"/> holds the style tokens each content's field version allows (token → values); a field
/// missing from it is not checked for tokens.
/// </summary>
public sealed record DesignContext(
    string Kind,
    int KindVersion,
    IReadOnlyList<KindValue> KindValues,
    IReadOnlyList<DesignContent> Contents,
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, IReadOnlyList<string>>> FieldStyles,
    IReadOnlyDictionary<int, BlockTemplateRef> BlockTemplates,
    Func<string, RendererSupport> Renderers,
    bool RootMissing = false);

/// <summary>
/// The design checks (plan section 4.2 to 4.4), pure: placed parts exist; required values and contents are visible in
/// every view; tokens fit the field; version drift; web views never re-parent a part; visual against reading order and
/// heading levels; AMP renderers only. Content validation, JSON-LD essentials and the AMP page itself are checked by the
/// caller, which calls DynamicFields and renders the page.
/// </summary>
public static class DesignRules
{
    public static class Codes
    {
        public const string UnknownPart = "unknown-part";
        public const string RequiredHidden = "required-hidden";
        public const string Unplaced = "unplaced";
        public const string Token = "token";
        public const string KindDrift = "kind-drift";
        public const string BlockTemplate = "block-template";
        public const string Reparented = "reparented";
        public const string ReadingOrder = "reading-order";
        public const string HeadingLevel = "heading-level";
        public const string AmpRenderer = "amp-renderer";
        public const string Fallback = "fallback";
        public const string MobileMissing = "mobile-missing";
    }

    public static IReadOnlyList<DesignProblem> Check(DesignViews views, int designKindVersion, DesignContext context, IReadOnlyCollection<ViewKind>? only = null)
    {
        var problems = new List<DesignProblem>();
        if (designKindVersion != context.KindVersion)
            problems.Add(new(null, ProblemSeverity.Warning, Codes.KindDrift, "",
                Texts.T("The design was made on version {0} of '{1}'; the post is on version {2}. Check the views.", designKindVersion, context.Kind, context.KindVersion)));

        var contents = context.Contents.ToDictionary(c => c.Id, StringComparer.Ordinal);
        var values = context.KindValues.ToDictionary(v => v.Key, StringComparer.Ordinal);

        foreach (var view in only is { Count: > 0 } ? only : ViewKinds.All)
        {
            var own = !views[view].IsLinked;
            var design = views.Resolve(view);
            var path = "/" + view.Key();
            if (own)
            {
                Parts(view, design, path, contents, values, context, problems);
                Visibility(view, design, contents, context, problems);
                Accessibility(view, design, path, contents, problems);
            }
            if (view == ViewKind.Amp) Amp(design, path, contents, context, problems, views.Amp.IsLinked ? views.SourceOf(ViewKind.Amp) : null);
            else if (own) Fallbacks(view, design, contents, context, problems);
        }
        if (only is not { Count: > 0 } || only.Any(v => v != ViewKind.Amp)) Reparenting(views, problems);
        if (only is not { Count: > 0 } || only.Contains(ViewKind.Mobile) || only.Contains(ViewKind.Desktop)) MobileFirst(views, contents, problems);
        return problems;
    }

    private static string ViewName(ViewKind view) => Texts.T(view.Key());

    public static bool HasErrors(this IEnumerable<DesignProblem> problems) => problems.Any(p => p.Severity == ProblemSeverity.Error);

    private static void Parts(ViewKind view, ViewDesign design, string path, Dictionary<string, DesignContent> contents,
        Dictionary<string, KindValue> values, DesignContext context, List<DesignProblem> problems)
    {
        for (var i = 0; i < design.AllPlacements.Count; i++)
        {
            var placement = design.AllPlacements[i];
            var at = $"{path}/placements/{i}";
            var part = PartRef.Parse(placement.Part);
            switch (part.Kind)
            {
                // A post without its kind's root has none of the kind's values: the caller reports that once.
                case PartKind.Prop when !context.RootMissing && !values.ContainsKey(part.Key):
                    problems.Add(new(view, ProblemSeverity.Error, Codes.UnknownPart, at, Texts.T("'{0}' has no value '{1}'.", context.Kind, part.Key)));
                    break;
                case PartKind.Content when !contents.TryGetValue(part.Key, out _):
                    problems.Add(new(view, ProblemSeverity.Error, Codes.UnknownPart, at, Texts.T("Content {0} is not attached to the post any more.", part.Key)));
                    break;
                case PartKind.Content:
                    var content = contents[part.Key];
                    if (context.FieldStyles.TryGetValue(content.FieldKey, out var styles))
                        foreach (var (token, value) in placement.Tokens ?? StyleTokens.Empty)
                            if (!OverrideTokens.AnyField.Contains(token) && (!styles.TryGetValue(token, out var allowed) || !allowed.Contains(value)))
                                problems.Add(new(view, ProblemSeverity.Error, Codes.Token, $"{at}/tokens/{token}",
                                    styles.ContainsKey(token)
                                        ? Texts.T("'{0}' allows {1} {2}, not '{3}'.", content.FieldKey, token, string.Join(", ", styles[token]), value)
                                        : Texts.T("'{0}' has no style '{1}'.", content.FieldKey, token)));
                    // A placement that shows through a display keeps its old template id only as the way back from the
                    // migration (Displays D2): nothing to check on it then.
                    if (placement.BlockTemplateId is { } templateId && placement.Display is null)
                    {
                        if (!context.BlockTemplates.TryGetValue(templateId, out var template))
                            problems.Add(new(view, ProblemSeverity.Error, Codes.BlockTemplate, $"{at}/blockTemplateId", Texts.T("Block template {0} does not exist.", templateId)));
                        else if (template.FieldKey != content.FieldKey)
                            problems.Add(new(view, ProblemSeverity.Error, Codes.BlockTemplate, $"{at}/blockTemplateId",
                                Texts.T("Block template {0} is for '{1}', the content is a '{2}'.", templateId, template.FieldKey, content.FieldKey)));
                        else if (template.View != view)
                            problems.Add(new(view, ProblemSeverity.Warning, Codes.BlockTemplate, $"{at}/blockTemplateId",
                                Texts.T("Block template {0} was made for the {1} view.", templateId, ViewName(template.View))));
                    }
                    break;
            }
        }
    }

    private static void Visibility(ViewKind view, ViewDesign design, Dictionary<string, DesignContent> contents, DesignContext context, List<DesignProblem> problems)
    {
        var path = "/" + view.Key();
        foreach (var value in context.KindValues.Where(v => v.Required))
        {
            var placement = design.PlacementOf(PartRef.Prop(value.Key));
            if (placement is null || !design.Shows(placement))
                problems.Add(new(view, ProblemSeverity.Error, Codes.RequiredHidden, path,
                    Texts.T("The required value '{0}'{1} is {2} in the {3} view.", value.Key, value.SchemaProperty is { } p ? $" (schema.org {p})" : "",
                        Texts.T(placement is null ? "not placed" : "hidden"), ViewName(view))));
        }

        var items = design.PlacementOf(PartRef.Body);
        foreach (var content in context.Contents)
        {
            var placement = design.PlacementOf(PartRef.Content(content.Id)) ?? items;
            if (placement is not null && design.Shows(placement)) continue;
            var how = Texts.T(placement is null ? "not placed (and the view has no body)" : "hidden");
            problems.Add(content.Required
                ? new(view, ProblemSeverity.Error, Codes.RequiredHidden, path, Texts.T("The required content {0} ({1}) is {2} in the {3} view.", content.Id, content.FieldKey, how, ViewName(view)))
                : new(view, ProblemSeverity.Warning, Codes.Unplaced, path, Texts.T("Content {0} ({1}) is {2} in the {3} view.", content.Id, content.FieldKey, how, ViewName(view))));
        }
    }

    /// <summary>The visible parts of a view in visual order: regions by order, depth first; the body expanded.</summary>
    public static IReadOnlyList<PartRef> VisualOrder(ViewDesign design, IReadOnlyList<DesignContent> contents)
    {
        var explicitContents = design.AllPlacements.Select(p => PartRef.Parse(p.Part)).Where(p => p.Kind == PartKind.Content)
            .Select(p => p.Key).ToHashSet(StringComparer.Ordinal);
        var result = new List<PartRef>();

        void Walk(string? regionId)
        {
            var children = design.AllRegions.Where(r => r.ParentId == regionId && !r.Hidden).Select(r => (r.Order, 0, (object)r))
                .Concat(regionId is null ? [] : design.AllPlacements.Where(p => p.RegionId == regionId && !p.Hidden).Select(p => (p.Order, 1, (object)p)))
                .OrderBy(c => c.Item1).ThenBy(c => c.Item2);
            foreach (var (_, _, child) in children)
            {
                if (child is Region region) { Walk(region.Id); continue; }
                var part = PartRef.Parse(((Placement)child).Part);
                if (part.Kind == PartKind.Body)
                    result.AddRange(contents.OrderBy(c => c.Order).Where(c => !explicitContents.Contains(c.Id)).Select(c => PartRef.Content(c.Id)));
                else result.Add(part);
            }
        }

        Walk(null);
        return result;
    }

    private static void Accessibility(ViewKind view, ViewDesign design, string path, Dictionary<string, DesignContent> contents, List<DesignProblem> problems)
    {
        var visual = VisualOrder(design, [.. contents.Values]);
        var shown = visual.Where(p => p.Kind == PartKind.Content && contents.ContainsKey(p.Key)).Select(p => p.Key).ToList();
        var reading = contents.Values.Where(c => shown.Contains(c.Id)).OrderBy(c => c.Order).Select(c => c.Id).ToList();
        if (!shown.SequenceEqual(reading))
            problems.Add(new(view, ProblemSeverity.Warning, Codes.ReadingOrder, path,
                Texts.T("In the {0} view the contents show in another order than the post reads; screen readers and AMP follow the post's order.", ViewName(view))));

        var last = 0;
        foreach (var part in visual)
        {
            var level = part switch
            {
                { Kind: PartKind.Prop, Key: "headline" } => 1,
                { Kind: PartKind.Content } when contents.TryGetValue(part.Key, out var c) && c.FieldKey == "block.heading" =>
                    Level(design.PlacementOf(part)?.Tokens, c.Style),
                _ => 0
            };
            if (level == 0) continue;
            if (last > 0 && level > last + 1)
                problems.Add(new(view, ProblemSeverity.Warning, Codes.HeadingLevel, path,
                    Texts.T("In the {0} view a heading of level {1} follows one of level {2}; levels should not skip.", ViewName(view), level, last)));
            last = level;
        }
    }

    private static int Level(IReadOnlyDictionary<string, string>? tokens, IReadOnlyDictionary<string, string>? style)
    {
        var text = tokens?.GetValueOrDefault("level") ?? style?.GetValueOrDefault("level") ?? "h2";
        return text is ['h', >= '1' and <= '6'] ? text[1] - '0' : 2;
    }

    private static IEnumerable<DesignContent> ShownContents(ViewDesign design, Dictionary<string, DesignContent> contents) =>
        VisualOrder(design, [.. contents.Values]).Where(p => p.Kind == PartKind.Content && contents.ContainsKey(p.Key)).Select(p => contents[p.Key]);

    /// <summary>The AMP view's blocks; <paramref name="linkedTo"/> is the view AMP follows, when it is Linked.</summary>
    private static void Amp(ViewDesign design, string path, Dictionary<string, DesignContent> contents, DesignContext context, List<DesignProblem> problems,
        ViewKind? linkedTo)
    {
        foreach (var content in ShownContents(design, contents).DistinctBy(c => c.FieldKey))
        {
            var support = context.Renderers(content.FieldKey);
            if (!support.HasAmp)
                problems.Add(new(ViewKind.Amp, ProblemSeverity.Error, Codes.AmpRenderer, path, linkedTo is { } source
                    ? Texts.T("The AMP view is linked to the {0} view, which shows '{1}', and '{1}' has no AMP renderer: give the AMP view its own design and hide it there.", ViewName(source), content.FieldKey)
                    : Texts.T("'{0}' has no AMP renderer; hide it in the AMP view.", content.FieldKey)));
            else if (!support.HasRenderer)
                problems.Add(new(ViewKind.Amp, ProblemSeverity.Warning, Codes.Fallback, path, Texts.T("'{0}' shows with the fallback renderer in AMP (its values as text).", content.FieldKey)));
        }
    }

    private static void Fallbacks(ViewKind view, ViewDesign design, Dictionary<string, DesignContent> contents, DesignContext context, List<DesignProblem> problems)
    {
        foreach (var content in ShownContents(design, contents).DistinctBy(c => c.FieldKey))
            if (!context.Renderers(content.FieldKey).HasRenderer)
                problems.Add(new(view, ProblemSeverity.Warning, Codes.Fallback, "/" + view.Key(), Texts.T("'{0}' shows with the fallback renderer (its values as text).", content.FieldKey)));
    }

    /// <summary>
    /// The web views merge into one page, so they share one tree: the same regions in the same parents, and every part
    /// in the same region. Only order, hidden, span and tokens differ per view.
    /// </summary>
    private static void Reparenting(DesignViews views, List<DesignProblem> problems)
    {
        var mobile = views.Resolve(ViewKind.Mobile);
        var regions = mobile.AllRegions.ToDictionary(r => r.Id, r => r.ParentId, StringComparer.Ordinal);
        var parts = mobile.AllPlacements.ToDictionary(p => p.Part, p => p.RegionId, StringComparer.Ordinal);
        foreach (var view in new[] { ViewKind.Tablet, ViewKind.Desktop })
        {
            if (views[view].IsLinked && ReferenceEquals(views.Resolve(view), mobile)) continue;
            var design = views.Resolve(view);
            var other = design.AllRegions.ToDictionary(r => r.Id, r => r.ParentId, StringComparer.Ordinal);
            if (other.Count != regions.Count || other.Any(r => !regions.TryGetValue(r.Key, out var parent) || parent != r.Value))
                problems.Add(new(view, ProblemSeverity.Error, Codes.Reparented, "/" + view.Key() + "/regions",
                    Texts.T("The {0} view has other regions than the mobile view; web views share one tree (hide, order or span instead).", ViewName(view))));
            foreach (var placement in design.AllPlacements)
                if (parts.TryGetValue(placement.Part, out var region) ? region != placement.RegionId : true)
                    problems.Add(new(view, ProblemSeverity.Error, Codes.Reparented, "/" + view.Key() + "/placements",
                        Texts.T(parts.ContainsKey(placement.Part)
                            ? "'{0}' is in another region than in the mobile view; web views share one tree."
                            : "'{0}' is not placed in the mobile view; web views share one tree.", placement.Part)));
            foreach (var part in parts.Keys.Where(p => design.PlacementOf(PartRef.Parse(p)) is null))
                problems.Add(new(view, ProblemSeverity.Error, Codes.Reparented, "/" + view.Key() + "/placements",
                    Texts.T("'{0}' is placed in the mobile view but not in the {1} view; hide it there instead.", part, ViewName(view))));
        }
    }
    /// <summary>
    /// Search engines index the mobile page first: a warning for each part the desktop view shows that the mobile view does
    /// not (not placed, or hidden). A content the mobile view shows through its body counts as shown. The problem is the
    /// mobile view's; its path names the block where it shows, in the desktop view (<c>/desktop/placements/{n}</c>), so
    /// the studio's Problems list can go to it.
    /// </summary>
    private static void MobileFirst(DesignViews views, Dictionary<string, DesignContent> contents, List<DesignProblem> problems)
    {
        ViewDesign mobile, desktop;
        try { (mobile, desktop) = (views.Resolve(ViewKind.Mobile), views.Resolve(ViewKind.Desktop)); }
        catch (DomainException) { return; }
        if (ReferenceEquals(mobile, desktop)) return;
        var body = mobile.PlacementOf(PartRef.Body) is { } b && mobile.Shows(b);
        for (var index = 0; index < desktop.AllPlacements.Count; index++)
        {
            var placement = desktop.AllPlacements[index];
            if (!desktop.Shows(placement)) continue;
            var part = PartRef.Parse(placement.Part);
            if (part.Kind == PartKind.Body) continue;
            if (mobile.PlacementOf(part) is { } there ? mobile.Shows(there) : part.Kind == PartKind.Content && body && contents.ContainsKey(part.Key))
                continue;
            problems.Add(new(ViewKind.Mobile, ProblemSeverity.Warning, Codes.MobileMissing, $"/desktop/placements/{index}",
                Texts.T("The mobile view does not show '{0}', which the desktop view shows; search engines index the mobile page first.", placement.Part)));
        }
    }
}
