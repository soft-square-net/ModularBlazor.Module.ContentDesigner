using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>The post's own values as Content holds them: those of its kind's field, at a version of it.</summary>
/// <param name="CanEdit">Content's own answer (its <c>actions.editValues</c>).</param>
public sealed record PostRoot(int Version, string Field, int FieldVersion, JsonElement Content, JsonElement Style, string? RichText, bool CanEdit);

/// <summary>
/// The post's own values (summary, main picture, author...) for the Writer's "Story details": read from Content and saved
/// there (PUT /posts/{id}/root) on the host's "WebApi" client, as Content's own post page does. Content decides who may.
/// </summary>
public sealed class PostDetails(HttpClient http)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static string Post(int postId) => string.Create(CultureInfo.InvariantCulture, $"api/content/posts/{postId}");

    /// <summary>Null when Content does not show the user the post, does not answer, or the post has no values of a kind yet.</summary>
    public async Task<PostRoot?> ReadAsync(int postId, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.GetAsync(Post(postId), ct);
            if (!response.IsSuccessStatusCode) return null;
            var post = await response.Content.ReadFromJsonAsync<JsonElement>(Json, ct);
            if (!post.TryGetProperty("version", out var version) || !version.TryGetInt32(out var number)
                || !post.TryGetProperty("document", out var document) || document.ValueKind != JsonValueKind.Object
                || !document.TryGetProperty("schemaId", out var field) || field.GetString() is not { Length: > 0 } key || key.StartsWith("legacy.", StringComparison.Ordinal)
                || !document.TryGetProperty("schemaVersion", out var pinned) || !pinned.TryGetInt32(out var fieldVersion))
                return null;
            var can = post.TryGetProperty("actions", out var actions) && actions.TryGetProperty("editValues", out var edit) && edit.ValueKind == JsonValueKind.True;
            var rich = post.TryGetProperty("richText", out var r) && r.ValueKind == JsonValueKind.String ? r.GetString() : null;
            return new(number, key, fieldVersion, Part(document, "content"), Part(document, "style"), rich, can);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException) { return null; }
    }

    /// <summary>
    /// Saves what the editor answered. <paramref name="known"/> is the keys the field has: a value the post holds that the
    /// field no longer has is not shown in the editor, so it is kept. A save elsewhere that left these values alone does not
    /// matter; one that changed them is not overwritten. Null when Content took it; else the reason.
    /// </summary>
    public async Task<string?> SaveAsync(int postId, PostRoot seen, WriterValues edited, IReadOnlyCollection<string> known,
        string changed, CancellationToken ct = default)
    {
        try
        {
            if (await ReadAsync(postId, ct) is not { } now || now.Field != seen.Field || now.FieldVersion != seen.FieldVersion
                || !JsonElement.DeepEquals(now.Content, seen.Content) || !JsonElement.DeepEquals(now.Style, seen.Style))
                return changed;
            var values = edited.Content.EnumerateObject().ToDictionary(p => p.Name, p => p.Value);
            foreach (var held in seen.Content.EnumerateObject().Where(p => !known.Contains(p.Name))) values.TryAdd(held.Name, held.Value);
            using var response = await http.PutAsJsonAsync($"{Post(postId)}/root",
                new { version = now.Version, fieldVersion = edited.Version, content = values, style = edited.Style }, Json, ct);
            await ContentRevisions.ThrowIfRefusedAsync(response, ct);
            return null;
        }
        catch (ContentRevisionsException e) { return e.Detail ?? e.Message; }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return e.Message; }
    }

    private static JsonElement Part(JsonElement document, string name) =>
        document.TryGetProperty(name, out var part) && part.ValueKind == JsonValueKind.Object ? part.Clone() : JsonSerializer.SerializeToElement(new { });
}
