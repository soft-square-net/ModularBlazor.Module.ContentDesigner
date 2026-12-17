using soft.square.net.WebApi.Modules.ContentDesigner.Core;
using System.Text.Json;
using System.Text.Json.Nodes;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;

/// <summary>
/// New values of one content of the post, from the studio's Properties panel (its form, or DynamicFields' editor
/// dialog): the whole values object of the content's field, and the node's style when the editor dialog sent one
/// (<see cref="Style"/>; null keeps Content's). <see cref="Before"/> is the values the studio showed and
/// <see cref="StyleBefore"/> the style it showed: when Content has other values now, or a style comes and Content has
/// another one of the styles the field has, someone changed them meanwhile and nothing is saved. Null compares nothing.
/// Returns the post's workspace again.
/// </summary>
public sealed record EditContentValuesCommand(int PostId, string ContentId, JsonElement Values, JsonElement? Before, string? Culture = null,
    JsonElement? Style = null, JsonElement? StyleBefore = null)
    : ICommand<Result<WorkspaceDto>>;

/// <summary>
/// Saves the values through Content (<c>PUT /contents/{id}</c>, a new revision), which decides who may (the stage's
/// editors) and checks them against the field (a 422 names the values it refused). Only the field's own values are
/// taken, with the style when sent; the node's id and children stay as Content has them, and so does a value or a style
/// it holds that the field dropped since. A change the field's value rules do not allow (<see cref="FieldRules.Refused"/>)
/// is refused here: DynamicFields checks neither a locked nor a hidden value, so Content would take it.
/// </summary>
public sealed class EditContentValuesHandler(IContentApi content, DesignWorkbench workbench, ISender sender)
    : ICommandHandler<EditContentValuesCommand, Result<WorkspaceDto>>
{
    public async ValueTask<Result<WorkspaceDto>> Handle(EditContentValuesCommand c, CancellationToken ct)
    {
        if (c.Values.ValueKind != JsonValueKind.Object) return Invalid(nameof(c.Values), Texts.T("The values are a JSON object."));
        if (c.Style is { ValueKind: not (JsonValueKind.Object or JsonValueKind.Null or JsonValueKind.Undefined) })
            return Invalid(nameof(c.Style), Texts.T("The style is a JSON object."));
        if (c.StyleBefore is { ValueKind: not (JsonValueKind.Object or JsonValueKind.Null or JsonValueKind.Undefined) })
            return Invalid(nameof(c.StyleBefore), Texts.T("The style is a JSON object."));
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
            // What the studio showed: Content's values, in the language it reads the post in.
            var now = detail.Node.ValueKind == JsonValueKind.Object && detail.Node.TryGetProperty("content", out var v) ? v : default;
            var chain = PostLanguages.Chain(post, workbench.CultureOf(c.Culture));
            var nodeId = post.Contents.First(x => string.Equals(x.ContentId, c.ContentId, StringComparison.OrdinalIgnoreCase)).NodeId;
            var shown = PostLanguages.Values(now, nodeId, chain);

            // The style too, when one came: DynamicFields' editor answers with the styles it was given, chosen in it or not.
            if (c.Before is { } before && Changed(shown, before)
                || c.Style is { ValueKind: JsonValueKind.Object } && c.StyleBefore is { ValueKind: JsonValueKind.Object } styleBefore
                    && DroppedStyles.Changed(detail.Node, styleBefore, field))
                return Result<WorkspaceDto>.Conflict(Texts.T("The content changed in Content since the studio showed it; the post is reloaded. Edit it again."));

            // The field's values, and what Content holds already: the studio's form sends back a value the field dropped
            // since. Only after the comparison above: it sends back one somebody has taken out meanwhile too.
            var keys = field.Values.Select(x => x.Key).ToHashSet(StringComparer.Ordinal);
            if (now.ValueKind == JsonValueKind.Object) keys.UnionWith(now.EnumerateObject().Select(p => p.Name));
            if (c.Values.EnumerateObject().Select(p => p.Name).FirstOrDefault(name => !keys.Contains(name)) is { } unknown)
                return Invalid(nameof(c.Values), Texts.T("'{0}' is not a value of '{1}'.", unknown, field.Key));

            var values = JsonNode.Parse(c.Values.GetRawText())!.AsObject();
            // A value the field dropped since stays as Content has it, whatever came for it: DynamicFields' editor leaves
            // it out, and the studio's form sends it back as shown, which in a translation is the translated text.
            if (now.ValueKind == JsonValueKind.Object)
                foreach (var dropped in now.EnumerateObject().Where(p => field.Values.All(x => x.Key != p.Name)))
                    values[dropped.Name] = JsonNode.Parse(dropped.Value.GetRawText());
            var translated = chain.Count > 0 ? Split(field, values, now, shown, c.Values, chain[0], nodeId) : [];
            var after = JsonSerializer.SerializeToElement(values);
            if (FieldRules.Refused(field, now, shown, c.Values, after) is { Count: > 0 } refused)
                return Result<WorkspaceDto>.Invalid(refused.Select(r => new ValidationError(nameof(c.Values), FieldRules.Message(r.Value, r.Why))).ToArray());
            // A hidden value DynamicFields' editor left out keeps its translation: nobody emptied it. It may be hidden only
            // in the translation, where the editor read the conditions on the translated texts and their results.
            foreach (var key in translated.Where(t => t.Value is null).Select(t => t.Key).ToList())
                if (FieldRules.LockOf(field, key, after) == RuleLock.Hidden || FieldRules.LockOf(field, key, c.Values) == RuleLock.Hidden)
                    translated.Remove(key);

            var node = JsonNode.Parse(detail.Node.GetRawText())!.AsObject();
            node["content"] = values;
            // A style the field dropped since stays as Content has it, as such a value does above.
            if (c.Style is { ValueKind: JsonValueKind.Object } style) node["style"] = DroppedStyles.ToSave(style, detail.Node, field);
            if (chain.Count == 0 || !JsonNode.DeepEquals(node, JsonNode.Parse(detail.Node.GetRawText())))
                await content.EditContentAsync(c.ContentId, detail.Version, JsonSerializer.SerializeToElement(node), ct);
            if (translated.Count > 0)
            {
                // Read again: saving the content above moves the post on.
                if (await content.GetPostAsync(c.PostId, ct) is not { } saved)
                    return Result<WorkspaceDto>.NotFound(DesignResults.NoPost(c.PostId));
                var overlay = PostLanguages.Chain(saved, chain[0].Language) is [var current, ..] ? current : chain[0] with
                {
                    Nodes = new Dictionary<string, IReadOnlyDictionary<string, OverlayText>>()
                };
                await content.SetPostTranslationAsync(saved.Id, saved.Version, overlay.Language, PostLanguages.With(overlay, nodeId, translated), ct);
            }
            return await sender.Send(new GetWorkspaceQuery(c.PostId, c.Culture), ct);
        });
    }

    /// <summary>
    /// In a translated language, the texts that changed go to the translation: they are taken out of
    /// <paramref name="values"/> (which gets the originals back) and returned, null for a text emptied (the original shows
    /// again). Everything else, and a text the original does not have yet, is saved to the content itself.
    /// <para>
    /// A calculated value is not typed: what the editor <paramref name="sent"/> for it is the translation's result.
    /// <paramref name="values"/> gets the original's, worked out from the values left in it, those the editor left out
    /// because the translation hides them included (<see cref="FieldRules.OwnValues"/>), and a text worked out anew is a
    /// translation only where it comes out different: where both languages get the same, the original shows.
    /// </para>
    /// </summary>
    private static Dictionary<string, OverlayText?> Split(FieldVersionInfo field, JsonObject values, JsonElement now, JsonElement shown,
        JsonElement sent, PostOverlay overlay, string nodeId)
    {
        var translated = new Dictionary<string, OverlayText?>(StringComparer.Ordinal);
        if (now.ValueKind != JsonValueKind.Object) return translated;
        foreach (var value in field.Values.Where(x => x.Kind is "Text" or "RichText" && x.Rules?.Formula is null))
        {
            if (!now.TryGetProperty(value.Key, out var source) || !PostLanguages.HasText(source)) continue;
            var edited = values[value.Key] is { } typed ? JsonSerializer.SerializeToElement(typed) : default;
            var had = shown.GetProperty(value.Key);
            var unchanged = edited.ValueKind != JsonValueKind.Undefined && JsonNode.DeepEquals(JsonNode.Parse(edited.GetRawText()), JsonNode.Parse(had.GetRawText()));
            if (!unchanged)
            {
                if (!PostLanguages.HasText(edited)) translated[value.Key] = null;
                else if (edited.ValueKind == source.ValueKind) translated[value.Key] = new OverlayText(edited, PostLanguages.SourceHash(source));
                else continue;
            }
            values[value.Key] = JsonNode.Parse(source.GetRawText());
        }

        foreach (var (value, result) in FieldRules.OwnValues(field, now, shown, sent, values))
        {
            if (value.Kind is not ("Text" or "RichText") || FieldRules.Same(value, shown, sent)) continue;

            var answer = sent.TryGetProperty(value.Key, out var a) ? a : default;
            if (!PostLanguages.HasText(answer) || FieldRules.Same(value, JsonSerializer.SerializeToElement(values), sent))
            {
                if (overlay.Nodes.TryGetValue(nodeId, out var kept) && kept.ContainsKey(value.Key)) translated[value.Key] = null;
            }
            // Only a text can have a translation: with no result of its own, the original leaves no place for one.
            else if (result is { } source && PostLanguages.HasText(source) && answer.ValueKind == source.ValueKind)
                translated[value.Key] = new OverlayText(answer, PostLanguages.SourceHash(source));
        }
        return translated;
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
