using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>A block a writer may add to the story: its field at the version the story takes.</summary>
public sealed record StoryBlock(string Field, int Version);

/// <summary>Where new story blocks go: the post's body (<paramref name="Parent"/>), or the top of a post whose kind has no body.</summary>
/// <param name="Blocks">What that place takes, of the blocks offered to a writer.</param>
public sealed record StoryPlace(string PostKind, string? Parent, IReadOnlyList<StoryBlock> Blocks);

/// <summary>
/// The Writer's own blocks: a new post's body is empty, so there is nothing on the page to write in. A paragraph, a heading,
/// a picture or a quote is a new content made in the post (POST /contents) on the host's "WebApi" client, as Content's own
/// post page does; Content decides who may. The design does not change: they show through the body.
/// </summary>
public sealed class StoryBlocks(HttpClient http)
{
    private const string Body = "block.body";

    /// <summary>The blocks a story is written with, in the order offered; a plain text only where there is no paragraph.</summary>
    private static readonly string[] Offered = ["block.paragraph", "block.text", "block.heading", "block.image", "block.quote"];

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static string Post(int postId) => string.Create(CultureInfo.InvariantCulture, $"api/content/posts/{postId}");

    /// <summary>Null when nothing can be added now: no right, the post cannot be edited, or a module did not answer.</summary>
    public async Task<StoryPlace?> PlaceAsync(int postId, CancellationToken ct = default)
    {
        try
        {
            var post = await http.GetFromJsonAsync<PostWire>(Post(postId), Json, ct);
            if (post is not { Actions.AddContent: true, Document: { SchemaId: { Length: > 0 } kind } document } || kind.StartsWith("legacy.", StringComparison.Ordinal)) return null;
            var body = BodyOf(post);
            var (field, version) = body is null ? (kind, document.SchemaVersion) : (body.FieldKey, body.FieldVersion);
            var holder = await http.GetFromJsonAsync<FieldWire>(
                string.Create(CultureInfo.InvariantCulture, $"api/dynamicfields/fields/{Uri.EscapeDataString(field)}/versions/{version}"), Json, ct);
            var children = holder?.Field?.Children ?? [];
            var used = (post.Contents ?? []).Where(c => c.Parent == body?.ContentId && !c.InTray).Select(c => c.FieldKey).ToList();
            var blocks = Offered.Select(key => children.FirstOrDefault(c => c.FieldKey == key)).OfType<ChildWire>()
                .Where(c => c.Max is not { } max || used.Count(k => k == c.FieldKey) < max)
                .Select(c => new StoryBlock(c.FieldKey, c.Version)).ToList();
            if (blocks.Any(b => b.Field == "block.paragraph")) blocks.RemoveAll(b => b.Field == "block.text");
            return new(kind, body?.ContentId, blocks);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or NotSupportedException or TaskCanceledException) { return null; }
    }

    /// <summary>
    /// Makes the block in the post, after the content <paramref name="after"/> when that one stands in the same place, else at
    /// the end. Answers the new content's id, or why Content refused.
    /// </summary>
    public async Task<(string? ContentId, string? Refused)> AddAsync(int postId, StoryPlace place, string field, int version, JsonElement content,
        JsonElement style, string? after, CancellationToken ct = default)
    {
        try
        {
            // At the post's version now: a value typed on the page moves it on, and does not matter to a new block.
            var post = await http.GetFromJsonAsync<PostWire>(Post(postId), Json, ct);
            var siblings = (post?.Contents ?? []).Where(c => c.Parent == place.Parent && !c.InTray).ToList();
            var at = after is null ? -1 : siblings.FindIndex(c => string.Equals(c.ContentId, after, StringComparison.OrdinalIgnoreCase));
            using var response = await http.PostAsJsonAsync("api/content/contents", new
            {
                postId, postVersion = post?.Version ?? 0, required = true, parent = place.Parent, index = at < 0 ? (int?)null : at + 1,
                values = new { nodeId = "", postKind = place.PostKind, schemaId = field, schemaVersion = version, content, style, children = Array.Empty<object>() }
            }, Json, ct);
            await ContentRevisions.ThrowIfRefusedAsync(response, ct);
            var made = await response.Content.ReadFromJsonAsync<JsonElement>(Json, ct);
            return (made.TryGetProperty("id", out var id) ? id.GetString() : null, null);
        }
        catch (ContentRevisionsException e) { return (null, e.Detail ?? e.Message); }
        catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException) { return (null, e.Message); }
    }

    private static ContentWire? BodyOf(PostWire post) => (post.Contents ?? []).FirstOrDefault(c => c is { FieldKey: Body, Parent: null, InTray: false });

    private sealed record PostWire(int Version, DocumentWire? Document, List<ContentWire>? Contents, ActionsWire? Actions);
    private sealed record DocumentWire(string? SchemaId, int SchemaVersion);
    private sealed record ActionsWire(bool AddContent);
    private sealed record ContentWire(string ContentId, string FieldKey, int FieldVersion, string? Parent, bool InTray);
    private sealed record FieldWire(FieldBody? Field);
    private sealed record FieldBody(List<ChildWire>? Children);
    private sealed record ChildWire(string FieldKey, int Version, int? Max);
}
