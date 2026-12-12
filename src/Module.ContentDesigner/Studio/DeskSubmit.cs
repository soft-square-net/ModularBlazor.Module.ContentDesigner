using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>Where the post stands with the desk, as Content answers it to this user.</summary>
/// <param name="State">Content's post state ("Draft", "Returned", "Submitted", ...).</param>
/// <param name="CanSubmit">Content's own answer (its <c>actions.submit</c>): the user may send it now.</param>
public sealed record DeskPost(int Version, string State, bool CanSubmit)
{
    /// <summary>Still being written: not sent yet, or sent back.</summary>
    public bool Writing => State is "Draft" or "Returned";
}

/// <summary>
/// "Send to desk" (studio design v1): Content's post submit (POST /posts/{id}/submit), on the host's "WebApi" client. Content
/// decides who may send and when; a post a workflow run owns is refused there, with its reason.
/// </summary>
public sealed class DeskSubmit(HttpClient http)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static string Post(int postId) => string.Create(CultureInfo.InvariantCulture, $"api/content/posts/{postId}");

    /// <summary>Null when Content does not show the user the post, or did not answer: then nothing is offered.</summary>
    public async Task<DeskPost?> ReadAsync(int postId, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.GetAsync(Post(postId), ct);
            if (!response.IsSuccessStatusCode) return null;
            var post = await response.Content.ReadFromJsonAsync<JsonElement>(Json, ct);
            if (!post.TryGetProperty("version", out var version) || !version.TryGetInt32(out var number)) return null;
            var state = post.TryGetProperty("state", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString()! : "";
            var can = post.TryGetProperty("actions", out var actions) && actions.TryGetProperty("submit", out var submit) && submit.ValueKind == JsonValueKind.True;
            return new(number, state, can);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException) { return null; }
    }

    /// <summary>Sends the post. Null when Content took it; else its reason, in the user's language where Content has it.</summary>
    public async Task<string?> SubmitAsync(int postId, int version, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.PostAsJsonAsync($"{Post(postId)}/submit", new { version }, Json, ct);
            await ContentRevisions.ThrowIfRefusedAsync(response, ct);
            return null;
        }
        catch (ContentRevisionsException e) { return e.Detail ?? e.Message; }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return e.Message; }
    }
}
