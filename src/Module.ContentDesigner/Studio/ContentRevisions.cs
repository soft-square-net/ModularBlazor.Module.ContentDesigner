using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace soft.square.net.Module.ContentDesigner.Studio;

// Content's revision API (R1) as the diff window reads it: the post's revisions, the structured diff by node and value,
// one side as the tree the diff compares (for the "Raw" tab), and a restore. Content owns these routes; the window calls
// them through the gateway with the user's token, so Content's own rights decide what may be read and restored. The
// records mirror Content's JSON (docs/revisions.md in Module.Content); only what the window shows is read.

/// <summary>A post's revisions, newest first, and whether the caller may restore one (<see cref="CanRestore"/>).</summary>
public sealed record ContentRevisionList(int PostId, int Version, int Revision, int? PublishedRevision, bool HasLive, bool CanRestore,
    IReadOnlyList<ContentRevisionEntry> Revisions);

/// <summary>One revision of a post: <c>working</c> or <c>published</c>, who made it and when.</summary>
public sealed record ContentRevisionEntry(int Revision, string Kind, string Action, string By, DateTimeOffset At, string State, string Title,
    bool Live, bool Latest);

/// <summary>The structured diff between two sides of a post (Content's <c>RevisionDiff</c>).</summary>
public sealed record ContentDiff(string Subject, string SubjectId, ContentSide From, ContentSide To, bool Identical, ContentDiffSummary Summary,
    IReadOnlyList<ContentNodeDiff> Nodes, bool FieldsKnown);

/// <summary>One side: <see cref="Label"/> is <c>revision</c>, <c>working</c> or <c>published</c>; <see cref="Revision"/> its number when it has one.</summary>
public sealed record ContentSide(int? Revision, string Label, string? By, DateTimeOffset? At, string? State);

public sealed record ContentDiffSummary(int Changed, int Added, int Removed, int Moved, int StyleChanged);

/// <summary>One node (the post's root <c>$root</c>, a content, a block) with its change and the values that differ.</summary>
public sealed record ContentNodeDiff(string NodeId, string Change, bool Moved, string FieldKey, int FieldVersion, int? FromFieldVersion,
    string FieldTitle, string Title, string? ParentId, string? FromParentId, int Depth, Guid? ContentId,
    IReadOnlyList<ContentValueDiff> Values, IReadOnlyList<ContentStyleChange> Style);

public sealed record ContentValueDiff(string Key, string Label, string Kind, string Change, JsonElement? Before, JsonElement? After,
    IReadOnlyList<ContentTextDiff>? Texts, IReadOnlyList<ContentAssetChange>? Assets);

/// <summary>Word-level runs of one text (per language when the value is kept per language).</summary>
public sealed record ContentTextDiff(string? Language, IReadOnlyList<ContentWord> Words, bool FormatOnly);

/// <summary>A run of text: <c>equal</c>, <c>insert</c> or <c>delete</c>.</summary>
public sealed record ContentWord(string Op, string Text);

public sealed record ContentAssetChange(ContentAssetRef? Before, ContentAssetRef? After);

public sealed record ContentAssetRef(string FileId, int? FileVersion, string? Caption, string? Alt, string? Credit);

public sealed record ContentStyleChange(string Path, string Change, JsonElement? Before, JsonElement? After);

/// <summary>A refusal of Content's API, with its status and the problem's detail when it sent one.</summary>
public sealed class ContentRevisionsException(HttpStatusCode status, string? detail)
    : Exception(detail is null ? $"{(int)status}" : $"{(int)status}: {detail}")
{
    public HttpStatusCode Status { get; } = status;
    public string? Detail { get; } = detail;
}

/// <summary>Content's revision routes for one post, on the host's "WebApi" client (the gateway, with the user's token).</summary>
public sealed class ContentRevisions(HttpClient http)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static string Post(int postId) => string.Create(CultureInfo.InvariantCulture, $"api/content/posts/{postId}");

    public Task<ContentRevisionList> ListAsync(int postId, CancellationToken ct = default) =>
        GetAsync<ContentRevisionList>($"{Post(postId)}/revisions", ct);

    /// <summary>The diff between two sides (a revision number, <c>working</c> or <c>published</c>; null takes Content's default).</summary>
    public Task<ContentDiff> DiffAsync(int postId, string? from, string? to, CancellationToken ct = default) =>
        GetAsync<ContentDiff>($"{Post(postId)}/diff{Query(("from", from), ("to", to))}", ct);

    /// <summary>One side as the tree the diff compares, as JSON (<c>{ side, root }</c>), for the "Raw" tab.</summary>
    public Task<JsonElement> TreeAsync(int postId, string? side, CancellationToken ct = default) =>
        GetAsync<JsonElement>($"{Post(postId)}/tree{Query(("side", side))}", ct);

    /// <summary>
    /// Brings a whole post revision back as new revisions (Content checks the edit rights, the lock and the version: 409
    /// when <paramref name="version"/> is not the post's). Returns the post's new version.
    /// </summary>
    public async Task<int> RestoreAsync(int postId, int version, int revision, CancellationToken ct = default)
    {
        using var response = await http.PostAsJsonAsync($"{Post(postId)}/restore", new { version, revision }, Json, ct);
        await ThrowIfRefusedAsync(response, ct);
        var post = await response.Content.ReadFromJsonAsync<JsonElement>(Json, ct);
        return post.TryGetProperty("version", out var v) && v.TryGetInt32(out var n) ? n : version;
    }

    private async Task<T> GetAsync<T>(string url, CancellationToken ct)
    {
        using var response = await http.GetAsync(url, ct);
        await ThrowIfRefusedAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<T>(Json, ct))!;
    }

    private static string Query(params (string Name, string? Value)[] pairs)
    {
        var given = pairs.Where(p => !string.IsNullOrWhiteSpace(p.Value)).Select(p => $"{p.Name}={Uri.EscapeDataString(p.Value!)}").ToList();
        return given.Count == 0 ? "" : "?" + string.Join('&', given);
    }

    internal static async Task ThrowIfRefusedAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode) return;
        string? detail = null;
        try
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            if (body.TrimStart().StartsWith('{'))
            {
                using var problem = JsonDocument.Parse(body);
                foreach (var name in new[] { "detail", "title" })
                    if (problem.RootElement.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String)
                    {
                        detail = value.GetString();
                        break;
                    }
            }
        }
        catch (JsonException) { }
        throw new ContentRevisionsException(response.StatusCode, detail);
    }
}
