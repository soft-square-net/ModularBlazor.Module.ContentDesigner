using System.Text.Json;
using System.Text.Json.Nodes;
using soft.square.net.WebApi.Modules.ContentDesigner.Core;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;

/// <summary>
/// The values Content holds for a content while the content's field version no longer defines them. DynamicFields reports
/// each one (<c>unknown-value</c>), so Content refuses to send the content for review or to publish its posts, and a
/// values save keeps them: they go only when somebody asks for one (<see cref="RemoveContentValueHandler"/>).
/// </summary>
public static class DroppedValues
{
    /// <summary>DynamicFields' own key beside a content's values (the pinned texts of its files): no field defines it, and it is not dropped.</summary>
    public const string AssetPins = "$assets";

    /// <summary>
    /// Those of the node <paramref name="nodeId"/>, as the post's own document holds them (not a translation), each with
    /// the post's translations of it: they go when the value does. Null when the node has none.
    /// </summary>
    public static IReadOnlyList<WorkspaceDroppedValue>? Of(ContentPost post, string nodeId, FieldVersionInfo field)
    {
        var values = PostLanguages.Source(post.Document, nodeId);
        if (values.ValueKind != JsonValueKind.Object) return null;
        List<WorkspaceDroppedValue> dropped = [.. values.EnumerateObject()
            .Where(p => p.Name != AssetPins && !Defines(field, p.Name))
            .Select(p => new WorkspaceDroppedValue(p.Name, p.Value.Clone(), TranslationsOf(post, nodeId, p.Name)))];
        return dropped.Count == 0 ? null : dropped;
    }

    internal static bool Defines(FieldVersionInfo field, string key) => field.Values.Any(x => x.Key == key);

    private static IReadOnlyList<WorkspaceDroppedText>? TranslationsOf(ContentPost post, string nodeId, string key)
    {
        var texts = new List<WorkspaceDroppedText>();
        foreach (var overlay in post.Overlays)
            if (overlay.Nodes.TryGetValue(nodeId, out var values) && values.TryGetValue(key, out var text))
                texts.Add(new WorkspaceDroppedText(overlay.Language, text.Value));
        return texts.Count == 0 ? null : texts;
    }
}

/// <summary>
/// Takes one value out of a content of the post: a value Content holds for it while the content's field version no longer
/// defines it. <see cref="Revision"/> is the content's revision and <see cref="Before"/> its values as the studio showed
/// them: when Content has another revision or other values now, somebody changed the content meanwhile and nothing is
/// removed. Returns the post's workspace again.
/// </summary>
public sealed record RemoveContentValueCommand(int PostId, string ContentId, string Key, int Revision, JsonElement Before, string? Culture = null)
    : ICommand<Result<WorkspaceDto>>;

/// <summary>
/// Saves the content without the value through Content (<c>PUT /contents/{id}</c>, a new revision), which decides who may
/// (the stage's editors, the lock), as it does for a values save. The rest of the node stays as Content has it. The
/// value's translations are not written here: Content drops them itself, from every post that uses the content, in the
/// save that takes the value out.
/// </summary>
public sealed class RemoveContentValueHandler(IContentApi content, DesignWorkbench workbench, ISender sender)
    : ICommandHandler<RemoveContentValueCommand, Result<WorkspaceDto>>
{
    public async ValueTask<Result<WorkspaceDto>> Handle(RemoveContentValueCommand c, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(c.Key)) return Invalid(nameof(c.Key), Texts.T("Name the value to remove."));
        if (c.Before.ValueKind != JsonValueKind.Object) return Invalid(nameof(c.Before), Texts.T("The values are a JSON object."));
        return await DesignResults.Calling<WorkspaceDto>(async () =>
        {
            if (await content.GetPostAsync(c.PostId, ct) is not { } post)
                return Result<WorkspaceDto>.NotFound(DesignResults.NoPost(c.PostId));
            if (post.Contents.FirstOrDefault(x => string.Equals(x.ContentId, c.ContentId, StringComparison.OrdinalIgnoreCase)) is not { } used)
                return Invalid(nameof(c.ContentId), Texts.T("That content is not in this post."));
            if (await content.GetContentAsync(c.ContentId, ct) is not { } detail)
                return Result<WorkspaceDto>.NotFound(Texts.T("Content {0} does not exist, or you may not see it.", c.ContentId));
            if (detail.Content.Archived) return Invalid(nameof(c.ContentId), Texts.T("That content is archived."));

            var field = (await workbench.FieldsAsync(post.DocumentField, post.KindVersion,
                [(detail.Content.FieldKey, detail.Content.FieldVersion)], ct)).Block(detail.Content.FieldKey, detail.Content.FieldVersion);
            if (field is null) return Invalid(nameof(c.ContentId), Texts.T("The field of this content is not known: edit it in Content."));
            if (c.Key == DroppedValues.AssetPins) return Invalid(nameof(c.Key), Texts.T("'{0}' is kept by the platform and cannot be removed.", c.Key));
            if (DroppedValues.Defines(field, c.Key))
                return Invalid(nameof(c.Key), Texts.T("'{0}' is a value of '{1}'. Only a value the field no longer has can be removed this way.", c.Key, field.Key));

            // What the studio showed: Content's values, in the language it reads the post in. A translated text stays the
            // same when its original changes, so the revision is compared too.
            var now = detail.Node.ValueKind == JsonValueKind.Object && detail.Node.TryGetProperty("content", out var v) ? v : default;
            var shown = PostLanguages.Values(now, used.NodeId, PostLanguages.Chain(post, workbench.CultureOf(c.Culture)));
            if (detail.Content.Revision != c.Revision || EditContentValuesHandler.Changed(shown, c.Before))
                return Result<WorkspaceDto>.Conflict(Texts.T("The content changed in Content since the studio showed it; the post is reloaded. Look at the value again."));
            if (now.ValueKind != JsonValueKind.Object || !now.TryGetProperty(c.Key, out _))
                return Invalid(nameof(c.Key), Texts.T("The content holds no value '{0}'.", c.Key));

            var node = JsonNode.Parse(detail.Node.GetRawText())!.AsObject();
            node["content"]!.AsObject().Remove(c.Key);
            await content.EditContentAsync(c.ContentId, detail.Version, JsonSerializer.SerializeToElement(node), ct);
            return await sender.Send(new GetWorkspaceQuery(c.PostId, c.Culture), ct);
        });
    }

    private static Result<WorkspaceDto> Invalid(string name, string message) => Result<WorkspaceDto>.Invalid(new ValidationError(name, message));
}
