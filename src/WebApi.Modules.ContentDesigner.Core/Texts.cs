using System.Globalization;
using System.Text.Json;

namespace soft.square.net.WebApi.Modules.ContentDesigner.Core;

/// <summary>
/// The server's texts a studio user reads (publish and rights refusals, the checks' findings), in the request's
/// language: the platform sets the UI culture from Accept-Language. As everywhere on the platform, the English text is the
/// key and the Arabic is in <c>i18n/ar.json</c>, embedded in this assembly, which every server layer references. A text
/// with no translation shows in English.
/// </summary>
public static class Texts
{
    private static readonly Lazy<IReadOnlyDictionary<string, string>> Catalog = new(Load);

    public static string T(string text) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar" && Catalog.Value.TryGetValue(text, out var translated)
            ? translated
            : text;

    public static string T(string text, params object?[] args) => string.Format(CultureInfo.CurrentCulture, T(text), args);

    /// <summary>A number for a text a studio user reads: Arabic-Indic digits (٠١٢٣٤٥٦٧٨٩) while the request's UI language is Arabic.</summary>
    public static string N(int number)
    {
        var text = number.ToString(CultureInfo.InvariantCulture);
        return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar"
            ? string.Create(text.Length, text, static (span, source) =>
            {
                for (var i = 0; i < source.Length; i++) span[i] = source[i] is >= '0' and <= '9' ? (char)('٠' + (source[i] - '0')) : source[i];
            })
            : text;
    }

    private static IReadOnlyDictionary<string, string> Load()
    {
        using var stream = typeof(Texts).Assembly.GetManifestResourceStream("i18n/ar.json")
            ?? throw new InvalidOperationException("i18n/ar.json is not embedded in the Core assembly.");
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
    }
}
