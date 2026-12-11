using System.Text;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>
/// Arabic-aware folding for the command search (the same idea as the lookups' <c>FoldArabic</c>, with the digits too): case, diacritics
/// (harakat, shadda, dagger alef), the tatweel, the forms of alef, yaa and taa marbuta, and the digits (Arabic-Indic and
/// Western are equal) are ignored, so «اضافة» finds «إضافة» and «٢» finds «2».
/// </summary>
public static class SearchFold
{
    private static bool _normalizationUnavailable;

    // Compatibility forms (fullwidth, presentation forms) fold through Unicode normalization where the runtime has it. The
    // browser's WebAssembly runtime (invariant globalization) throws PlatformNotSupportedException, which crashed the palette
    // on the first typed letter: there the text is used as typed, and the folding below still covers diacritics, alef/yaa/taa
    // marbuta and the digits.
    private static string Compatibility(string text)
    {
        if (_normalizationUnavailable) return text;
        try { return text.Normalize(NormalizationForm.FormKC); }
        catch (PlatformNotSupportedException) { _normalizationUnavailable = true; return text; }
    }

    public static string Fold(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var builder = new StringBuilder(text.Length);
        foreach (var raw in Compatibility(text))
        {
            var c = raw;
            if (c is (>= '\u064B' and <= '\u065F') or '\u0670' or '\u0640') continue; // diacritics, tatweel
            if (c is (>= '\u0660' and <= '\u0669')) c = (char)('0' + (c - '\u0660')); // Arabic-Indic digits
            else if (c is (>= '\u06F0' and <= '\u06F9')) c = (char)('0' + (c - '\u06F0')); // extended (Persian) digits
            else c = c switch
            {
                'أ' or 'إ' or 'آ' or 'ٱ' => 'ا',
                'ى' or 'ئ' or 'ی' => 'ي',
                'ة' => 'ه',
                'ؤ' => 'و',
                'ک' => 'ك',
                _ => char.ToLowerInvariant(c)
            };
            builder.Append(c);
        }
        return builder.ToString().Trim();
    }
}

/// <summary>One thing Ctrl+K can run or open: a toolbar command or a pane, with the words it can be found by.</summary>
public sealed record SearchItem(string Id, string Label, string Group, string? Icon = null, string? Shortcut = null, string? Keywords = null,
    string? Why = null)
{
    /// <summary>Why it cannot run now (shown dimmed, not run); null when it can.</summary>
    public bool Enabled => Why is null;
}

/// <summary>The Ctrl+K search: every word typed must be found (folded) in the item's label, group or keywords.</summary>
public static class CommandSearch
{
    /// <summary>The items that match, the ones whose label starts with the query first, then label hits, then the rest; stable otherwise.</summary>
    public static IReadOnlyList<SearchItem> Match(IEnumerable<SearchItem> items, string? query)
    {
        var words = SearchFold.Fold(query).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return [.. items];
        var scored = new List<(SearchItem Item, int Rank, int Order)>();
        var order = 0;
        foreach (var item in items)
        {
            var label = SearchFold.Fold(item.Label);
            var haystack = label + " " + SearchFold.Fold(item.Group) + " " + SearchFold.Fold(item.Keywords);
            order++;
            if (!words.All(haystack.Contains)) continue;
            var rank = label.StartsWith(words[0], StringComparison.Ordinal) ? 0 : words.All(label.Contains) ? 1 : 2;
            scored.Add((item, rank, order));
        }
        return [.. scored.OrderBy(s => s.Rank).ThenBy(s => s.Order).Select(s => s.Item)];
    }

    /// <summary>The index the arrow keys move to: wraps around the list; -1 (nothing chosen) starts at the first or last.</summary>
    public static int Move(int current, int delta, int count)
    {
        if (count <= 0) return -1;
        if (current < 0) return delta >= 0 ? 0 : count - 1;
        return ((current + delta) % count + count) % count;
    }
}
