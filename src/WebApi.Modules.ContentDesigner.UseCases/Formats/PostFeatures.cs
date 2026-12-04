using System.Text.RegularExpressions;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Formats;

/// <summary>
/// What a post holds, as the format rules (and later the trained ranker) read it: its kind and categories, how much text
/// it has, and its media. Counted from the post's document tree (inline blocks and the shared contents placed in it);
/// no text leaves this record, only counts.
/// </summary>
public sealed partial record PostFeatures(
    string Kind,
    IReadOnlyList<string> Categories,
    int Words,
    int Images,
    int Galleries,
    int GalleryImages,
    int Videos,
    int Audios,
    int Quotes,
    int Sections,
    int Headings,
    bool HasLeadVideo)
{
    /// <summary>The media a reader sees, weighted: a gallery counts three, a video two.</summary>
    public int MediaWeight => Images + 3 * Galleries + 2 * Videos;

    /// <summary>The kind without its <c>post.</c> prefix: <c>news</c>, <c>photo-story</c>.</summary>
    public string KindName => Kind.StartsWith("post.", StringComparison.Ordinal) ? Kind[5..] : Kind;

    private static readonly HashSet<string> TextProperties = new(StringComparer.Ordinal) { "text", "heading", "caption", "description", "transcript" };

    /// <summary>Counts a post document (<c>{ schemaId, content, children: [{ schemaId, content, children }] }</c>).</summary>
    public static PostFeatures From(string kind, JsonElement document, IReadOnlyList<string>? categories = null)
    {
        var counter = new Counter();
        if (document.ValueKind == JsonValueKind.Object)
        {
            if (document.TryGetProperty("content", out var root) && root.ValueKind == JsonValueKind.Object)
            {
                if (root.TryGetProperty("video", out var video) && video.ValueKind is JsonValueKind.String or JsonValueKind.Object) counter.LeadVideo = true;
                if (root.TryGetProperty("embedUrl", out var embed) && embed.ValueKind == JsonValueKind.String && embed.GetString() is { Length: > 0 }) counter.LeadVideo = true;
            }
            Walk(document, counter, insideGallery: false, depth: 0);
        }
        return new PostFeatures(kind, categories ?? [], counter.Words, counter.Images, counter.Galleries, counter.GalleryImages,
            counter.Videos, counter.Audios, counter.Quotes, counter.Sections, counter.Headings, counter.LeadVideo);
    }

    private sealed class Counter
    {
        public int Words, Images, Galleries, GalleryImages, Videos, Audios, Quotes, Sections, Headings;
        public bool LeadVideo;
    }

    private static void Walk(JsonElement node, Counter counter, bool insideGallery, int depth)
    {
        if (depth > 16 || !node.TryGetProperty("children", out var children) || children.ValueKind != JsonValueKind.Array) return;
        foreach (var child in children.EnumerateArray())
        {
            if (child.ValueKind != JsonValueKind.Object) continue;
            var schema = child.TryGetProperty("schemaId", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() ?? "" : "";
            var gallery = false;
            switch (schema)
            {
                case "block.image": if (insideGallery) counter.GalleryImages++; else counter.Images++; break;
                case "block.gallery": counter.Galleries++; gallery = true; break;
                case "block.video": counter.Videos++; break;
                case "block.audio": counter.Audios++; break;
                case "block.quote": counter.Quotes++; break;
                case "block.section": counter.Sections++; break;
                case "block.heading": counter.Headings++; break;
            }
            if (child.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Object && schema != "block.image")
                foreach (var value in content.EnumerateObject())
                    if (TextProperties.Contains(value.Name) && value.Value.ValueKind == JsonValueKind.String)
                        counter.Words += CountWords(value.Value.GetString());
            Walk(child, counter, insideGallery || gallery, depth + 1);
        }
    }

    /// <summary>Words of a text or rich text (tags left out): runs of letters or digits, Arabic included.</summary>
    public static int CountWords(string? text) =>
        string.IsNullOrWhiteSpace(text) ? 0 : WordPattern().Matches(TagPattern().Replace(text, " ")).Count;

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex TagPattern();

    [GeneratedRegex(@"[\p{L}\p{N}]+(?:['’\-][\p{L}\p{N}]+)*")]
    private static partial Regex WordPattern();
}
