using soft.square.net.WebApi.Modules.ContentDesigner.Core;
using System.Text.Json;
using System.Text.Json.Nodes;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;

/// <summary>
/// New values of one content of the post, from the studio's Properties panel (its form, or DynamicFields' editor
/// dialog): the whole values object of the content's field, and the node's style when the editor dialog sent one
/// (<see cref="Style"/>; null keeps Content's). <see cref="Before"/> is the values the studio showed: when
/// Content has others now, someone changed them meanwhile and nothing is saved. Returns the post's workspace again.
/// </summary>
public sealed record EditContentValuesCommand(int PostId, string ContentId, JsonElement Values, JsonElement? Before, string? Culture = null,
    JsonElement? Style = null)
    : ICommand<Result<WorkspaceDto>>;

/// <summary>
/// Saves the values through Content (<c>PUT /contents/{id}</c>, a new revision), which decides who may (the stage's
/// editors) and checks them against the field (a 422 names the values it refused). Only the field's own values are
/// taken, with the style when sent; the node's id and children stay as Content has them.
/// </summary>
public sealed class EditContentValuesHandler(IContentApi content, DesignWorkbench workbench, ISender sender)
    : ICommandHandler<EditContentValuesCommand, Result<WorkspaceDto>>
{
    public async ValueTask<Result<WorkspaceDto>> Handle(EditContentValuesCommand c, CancellationToken ct)
    {
        if (c.Values.ValueKind != JsonValueKind.Object) return Invalid(nameof(c.Values), Texts.T("The values are a JSON object."));
        if (c.Style is { ValueKind: not (JsonValueKind.Object or JsonValueKind.Null or JsonValueKind.Undefined) })
            return Invalid(nameof(c.Style), Texts.T("The style is a JSON object."));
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
            if (field is null) return Invalid(nameof(c.ContentId), Texts.T("The field of this content is not known: edit it in Content."));
            // The field's values, and what Content holds already (a value the field dropped since is kept as it is).
            var now = detail.Node.ValueKind == JsonValueKind.Object && detail.Node.TryGetProperty("content", out var v) ? v : default;
            var keys = field.Values.Select(x => x.Key).ToHashSet(StringComparer.Ordinal);
            if (now.ValueKind == JsonValueKind.Object) keys.UnionWith(now.EnumerateObject().Select(p => p.Name));
            if (c.Values.EnumerateObject().Select(p => p.Name).FirstOrDefault(name => !keys.Contains(name)) is { } unknown)
                return Invalid(nameof(c.Values), Texts.T("'{0}' is not a value of '{1}'.", unknown, field.Key));

            if (c.Before is { } before && Changed(now, before))
                return Result<WorkspaceDto>.Conflict(Texts.T("The content changed in Content since the studio showed it; the post is reloaded. Edit it again."));

            var node = JsonNode.Parse(detail.Node.GetRawText())!.AsObject();
            node["content"] = JsonNode.Parse(c.Values.GetRawText());
            if (c.Style is { ValueKind: JsonValueKind.Object } style) node["style"] = JsonNode.Parse(style.GetRawText());
            await content.EditContentAsync(c.ContentId, detail.Version, JsonSerializer.SerializeToElement(node), ct);
            return await sender.Send(new GetWorkspaceQuery(c.PostId, c.Culture), ct);
        });
    }

    /// <summary>Whether Content's values differ from the ones the studio showed (an absent object counts as empty).</summary>
    internal static bool Changed(JsonElement now, JsonElement before)
    {
        static JsonNode Of(JsonElement e) => e.ValueKind == JsonValueKind.Object ? JsonNode.Parse(e.GetRawText())! : new JsonObject();
        return !JsonNode.DeepEquals(Of(now), Of(before));
    }

    private static Result<WorkspaceDto> Invalid(string name, string message) => Result<WorkspaceDto>.Invalid(new ValidationError(name, message));
}

/// <summary>Stops using a content in the post (it stays in the library), at the post's version; returns the workspace.</summary>
public sealed record DetachContentCommand(int PostId, int PostVersion, string ContentId, string? Culture = null) : ICommand<Result<WorkspaceDto>>;

public sealed class DetachContentHandler(IContentApi content, ISender sender, DesignRights rights) : ICommandHandler<DetachContentCommand, Result<WorkspaceDto>>
{
    public async ValueTask<Result<WorkspaceDto>> Handle(DetachContentCommand c, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(c.ContentId)) return Result<WorkspaceDto>.Invalid(new ValidationError(nameof(c.ContentId), Texts.T("Name the content to remove.")));
        return await DesignResults.Calling<WorkspaceDto>(async () =>
        {
            if (await content.GetPostAsync(c.PostId, ct) is not { } post)
                return Result<WorkspaceDto>.NotFound(DesignResults.NoPost(c.PostId));
            var allowed = await rights.RequireAsync(ContentDesignerPermissions.Arrange, c.PostId, post, ct);
            if (!allowed.IsSuccess) return allowed.As<WorkspaceDto>();
            if (post.Contents.All(x => !string.Equals(x.ContentId, c.ContentId, StringComparison.OrdinalIgnoreCase)))
                return Result<WorkspaceDto>.Invalid(new ValidationError(nameof(c.ContentId), Texts.T("That content is not in this post.")));
            await content.DetachContentAsync(c.PostId, c.PostVersion, c.ContentId, ct);
            return await sender.Send(new GetWorkspaceQuery(c.PostId, c.Culture), ct);
        });
    }
}
