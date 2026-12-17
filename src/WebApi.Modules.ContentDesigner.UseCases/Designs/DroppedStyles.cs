using System.Text.Json;
using System.Text.Json.Nodes;
using soft.square.net.WebApi.Modules.ContentDesigner.Core;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;

/// <summary>
/// The styles Content holds for a content while the content's field version no longer defines them. DynamicFields reports
/// each one (<c>unknown-style</c>), so Content refuses to send the content for review or to publish its posts, and a
/// values save keeps them: they go only when somebody asks for one (<see cref="RemoveContentStyleHandler"/>). A content's
/// values and its style have keys of their own, so a value and a style of the same name have nothing to do with each
/// other. Without the field's list of styles (<see cref="FieldVersionInfo.ListsStyles"/>) no style is taken for dropped.
/// </summary>
public static class DroppedStyles
{
    /// <summary>Those of the node <paramref name="nodeId"/>, as the post's document holds them. Null when the node has none.</summary>
    public static IReadOnlyList<WorkspaceDroppedStyle>? Of(ContentPost post, string nodeId, FieldVersionInfo field)
    {
        if (!field.ListsStyles || Node(post.Document, nodeId) is not { } node) return null;
        List<WorkspaceDroppedStyle> dropped = [.. Held(node)
            .Where(p => !Defines(field, p.Name))
            .Select(p => new WorkspaceDroppedStyle(p.Name, p.Value.Clone()))];
        return dropped.Count == 0 ? null : dropped;
    }

    internal static bool Defines(FieldVersionInfo field, string key) => field.Styles.Any(x => x.Key == key);

    /// <summary>
    /// The style a values save stores for <paramref name="node"/>: of the one that came the styles the field has, and the
    /// styles the field dropped since as Content has them, whatever came for them. DynamicFields' editor answers with the
    /// field's own styles only, but a field's own dialog may answer with all it was given: one that somebody removed
    /// meanwhile stays removed. Without the field's list of styles, the node's own style.
    /// </summary>
    internal static JsonNode? ToSave(JsonElement sent, JsonElement node, FieldVersionInfo field)
    {
        if (!field.ListsStyles) return JsonNode.Parse(StyleOf(node) is { ValueKind: not JsonValueKind.Undefined } own ? own.GetRawText() : "{}");
        var style = JsonNode.Parse(sent.GetRawText())!.AsObject();
        foreach (var key in style.Select(p => p.Key).Where(key => !Defines(field, key)).ToList()) style.Remove(key);
        foreach (var dropped in Held(node).Where(p => !Defines(field, p.Name)))
            style[dropped.Name] = JsonNode.Parse(dropped.Value.GetRawText());
        return style;
    }

    /// <summary>
    /// Whether a style the field has is another one in <paramref name="node"/> now than in <paramref name="shown"/>, the style
    /// the studio showed: <see cref="ToSave"/> takes those as they came, so a save would put the old one back. One that is
    /// not set is the same absent or null. The styles the field dropped are not compared: a save keeps them as the node has
    /// them, and goes on without one that somebody removed. Without the field's list of styles a save takes none.
    /// </summary>
    internal static bool Changed(JsonElement node, JsonElement shown, FieldVersionInfo field)
    {
        static JsonNode? Set(JsonElement style, string key) =>
            style.ValueKind == JsonValueKind.Object && style.TryGetProperty(key, out var value) ? JsonNode.Parse(value.GetRawText()) : null;
        var now = StyleOf(node);
        return field.ListsStyles && field.Styles.Any(x => !JsonNode.DeepEquals(Set(now, x.Key), Set(shown, x.Key)));
    }

    internal static JsonElement StyleOf(JsonElement node) =>
        node.ValueKind == JsonValueKind.Object && node.TryGetProperty("style", out var style) ? style : default;

    private static IEnumerable<JsonProperty> Held(JsonElement node) =>
        StyleOf(node) is { ValueKind: JsonValueKind.Object } style ? style.EnumerateObject() : [];

    /// <summary>The document's node with that id, at any depth.</summary>
    private static JsonElement? Node(JsonElement document, string nodeId)
    {
        foreach (var child in PostDocuments.Children(document))
        {
            if (child.TryGetProperty("nodeId", out var id) && id.ValueKind == JsonValueKind.String && id.GetString() == nodeId) return child;
            if (Node(child, nodeId) is { } found) return found;
        }
        return null;
    }
}

/// <summary>
/// Takes one style out of a content of the post: a style Content holds for it while the content's field version no longer
/// defines it. <see cref="Revision"/> is the content's revision and <see cref="Before"/> its style as the studio showed
/// it: when Content has another revision or another style now, somebody changed the content meanwhile and nothing is
/// removed. Returns the post's workspace again.
/// </summary>
public sealed record RemoveContentStyleCommand(int PostId, string ContentId, string Key, int Revision, JsonElement Before, string? Culture = null)
    : ICommand<Result<WorkspaceDto>>;

/// <summary>
/// Saves the content without the style through Content (<c>PUT /contents/{id}</c>, a new revision), which decides who may
/// (the stage's editors, the lock), as it does for a values save. The rest of the node, its values included, stays as
/// Content has it.
/// </summary>
public sealed class RemoveContentStyleHandler(IContentApi content, DesignWorkbench workbench, ISender sender)
    : ICommandHandler<RemoveContentStyleCommand, Result<WorkspaceDto>>
{
    public async ValueTask<Result<WorkspaceDto>> Handle(RemoveContentStyleCommand c, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(c.Key)) return Invalid(nameof(c.Key), Texts.T("Name the style to remove."));
        if (c.Before.ValueKind != JsonValueKind.Object) return Invalid(nameof(c.Before), Texts.T("The style is a JSON object."));
        return await DesignResults.Calling<WorkspaceDto>(async () =>
        {
            if (await content.GetPostAsync(c.PostId, ct) is not { } post)
                return Result<WorkspaceDto>.NotFound(DesignResults.NoPost(c.PostId));
            if (post.Contents.All(x => !string.Equals(x.ContentId, c.ContentId, StringComparison.OrdinalIgnoreCase)))
                return Invalid(nameof(c.ContentId), Texts.T("That content is not in this post."));
            if (await content.GetContentAsync(c.ContentId, ct) is not { } detail)
                return Result<WorkspaceDto>.NotFound(Texts.T("Content {0} does not exist, or you may not see it.", c.ContentId));
            if (detail.Content.Archived) return Invalid(nameof(c.ContentId), Texts.T("That content is archived."));

            var field = (await workbench.FieldsAsync(post.DocumentField, post.KindVersion,
                [(detail.Content.FieldKey, detail.Content.FieldVersion)], ct)).Block(detail.Content.FieldKey, detail.Content.FieldVersion);
            if (field is not { ListsStyles: true }) return Invalid(nameof(c.ContentId), Texts.T("The field of this content is not known: edit it in Content."));
            if (DroppedStyles.Defines(field, c.Key))
                return Invalid(nameof(c.Key), Texts.T("'{0}' is a style of '{1}'. Only a style the field no longer has can be removed this way.", c.Key, field.Key));

            // A style has no translations: what the studio showed is Content's own, whatever language it reads the post in.
            var now = DroppedStyles.StyleOf(detail.Node);
            if (detail.Content.Revision != c.Revision || EditContentValuesHandler.Changed(now, c.Before))
                return Result<WorkspaceDto>.Conflict(Texts.T("The content changed in Content since the studio showed it; the post is reloaded. Look at the style again."));
            if (now.ValueKind != JsonValueKind.Object || !now.TryGetProperty(c.Key, out _))
                return Invalid(nameof(c.Key), Texts.T("The content holds no style '{0}'.", c.Key));

            var node = JsonNode.Parse(detail.Node.GetRawText())!.AsObject();
            node["style"]!.AsObject().Remove(c.Key);
            await content.EditContentAsync(c.ContentId, detail.Version, JsonSerializer.SerializeToElement(node), ct);
            return await sender.Send(new GetWorkspaceQuery(c.PostId, c.Culture), ct);
        });
    }

    private static Result<WorkspaceDto> Invalid(string name, string message) => Result<WorkspaceDto>.Invalid(new ValidationError(name, message));
}
