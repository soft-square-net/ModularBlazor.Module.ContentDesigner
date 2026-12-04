namespace soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Formats;

/// <summary>Where a reader reads: the device class the suggestion is for.</summary>
public enum FormatDevice
{
    Mobile,
    Tablet,
    Desktop
}

/// <summary>Why a format got its score: a code the client translates, and its numbers (<c>{ "words": 1800 }</c>).</summary>
public sealed record FormatReason(string Code, IReadOnlyDictionary<string, int>? Args = null)
{
    public static FormatReason Of(string code, string? name = null, int value = 0) =>
        new(code, name is null ? null : new Dictionary<string, int> { [name] = value });
}

/// <summary>A format with its score (0 to 1, higher is a better fit) and the reasons behind it.</summary>
public sealed record FormatScore(string Key, double Score, IReadOnlyList<FormatReason> Reasons);

/// <summary>
/// The Personalized Formatter's first model: explainable rules over a post's features and the reader's device, one
/// score per format. Standard is the baseline every other format must beat. The trained ranker (phase F4) replaces these
/// weights per tenant once readers' results exist; the rules stay as its prior when a tenant has too little data.
/// Formats the rules don't know (a tenant's own <c>full-…</c>) score just under Standard: offered, never pushed.
/// </summary>
public static class FormatScorer
{
    /// <summary>Above this many words a post is a long read.</summary>
    public const int LongWords = 1200;

    /// <summary>Under this many words a post is short.</summary>
    public const int ShortWords = 250;

    public const double Baseline = 0.5;

    public static IReadOnlyList<FormatScore> Rank(PostFeatures post, IEnumerable<string> formats, FormatDevice device = FormatDevice.Mobile) =>
        [.. formats.Distinct(StringComparer.Ordinal)
            .Select(key => Score(post, key, device))
            .OrderByDescending(s => s.Score)
            .ThenBy(s => s.Key == PostFormats.Standard ? 0 : 1)
            .ThenBy(s => s.Key, StringComparer.Ordinal)];

    public static FormatScore Score(PostFeatures post, string key, FormatDevice device)
    {
        var reasons = new List<FormatReason>();
        double score;
        switch (key)
        {
            case PostFormats.Standard:
                score = Baseline;
                reasons.Add(FormatReason.Of("baseline"));
                break;

            case PostFormats.Visual:
                score = 0.2 + Math.Min(post.MediaWeight, 10) * 0.05;
                if (post.MediaWeight > 0) reasons.Add(FormatReason.Of("media", "count", post.Images + post.GalleryImages + post.Videos));
                else reasons.Add(FormatReason.Of("no-media"));
                if (post.Galleries > 0) reasons.Add(FormatReason.Of("galleries", "count", post.Galleries));
                if (post.KindName is "photo-story" or "video") { score += 0.15; reasons.Add(FormatReason.Of("visual-kind")); }
                if (post.HasLeadVideo) { score += 0.05; reasons.Add(FormatReason.Of("lead-video")); }
                if (post.Words > LongWords) { score -= 0.15; reasons.Add(FormatReason.Of("long", "words", post.Words)); }
                break;

            case PostFormats.Skim:
                score = 0.3;
                if (device == FormatDevice.Mobile) { score += 0.15; reasons.Add(FormatReason.Of("mobile")); }
                if (post.Words is >= ShortWords and <= LongWords) { score += 0.1; reasons.Add(FormatReason.Of("medium", "words", post.Words)); }
                if (post.KindName is "news" or "blog") { score += 0.1; reasons.Add(FormatReason.Of("news-kind")); }
                if (post.Words < ShortWords) { score -= 0.15; reasons.Add(FormatReason.Of("short", "words", post.Words)); }
                if (post.Words > 2 * LongWords) { score -= 0.1; reasons.Add(FormatReason.Of("long", "words", post.Words)); }
                break;

            case PostFormats.LongRead:
                score = 0.1 + Math.Min(post.Words, 3000) / 3000.0 * 0.55;
                if (post.Words > LongWords) reasons.Add(FormatReason.Of("long", "words", post.Words));
                else reasons.Add(FormatReason.Of("not-long", "words", post.Words));
                if (post.Sections > 0) { score += 0.1 * Math.Min(post.Sections, 4) / 4; reasons.Add(FormatReason.Of("sections", "count", post.Sections)); }
                if (post.KindName is "reportage" or "article" or "review") { score += 0.1; reasons.Add(FormatReason.Of("long-kind")); }
                if (device == FormatDevice.Mobile && post.Words < LongWords) { score -= 0.15; reasons.Add(FormatReason.Of("mobile")); }
                break;

            case PostFormats.Listen:
                if (post.Audios > 0)
                {
                    score = 0.6 + 0.1 * Math.Min(post.Audios, 3) / 3;
                    reasons.Add(FormatReason.Of("audio", "count", post.Audios));
                }
                else
                {
                    score = 0.05;
                    reasons.Add(FormatReason.Of("no-audio"));
                }
                break;

            default:
                score = Baseline - 0.05;
                reasons.Add(FormatReason.Of("custom"));
                break;
        }
        return new FormatScore(key, Math.Round(Math.Clamp(score, 0, 1), 3), reasons);
    }
}
