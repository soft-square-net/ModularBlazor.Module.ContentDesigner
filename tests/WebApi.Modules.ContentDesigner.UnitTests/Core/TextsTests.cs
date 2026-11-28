using System.Globalization;
using soft.square.net.WebApi.Modules.ContentDesigner.Core;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.Core;

/// <summary>The server's texts a studio user reads follow the request's language.</summary>
public partial class TextsTests
{
    private static Dictionary<string, string> Arabic()
    {
        using var stream = typeof(Texts).Assembly.GetManifestResourceStream("i18n/ar.json")
            ?? throw new InvalidOperationException("i18n/ar.json is not embedded in the Core assembly.");
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
    }

    private static IEnumerable<string> InTheSources()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, "src", "WebApi.Modules.ContentDesigner.Core")))
            root = root.Parent;
        root.ShouldNotBeNull();
        var files = new[] { "Core", "UseCases", "Web" }
            .SelectMany(layer => Directory.EnumerateFiles(Path.Combine(root.FullName, "src", "WebApi.Modules.ContentDesigner." + layer), "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"));
        foreach (var file in files)
            foreach (Match call in TranslatedCall().Matches(File.ReadAllText(file)))
                yield return string.Concat(Literal().Matches(call.Groups[1].Value).Select(m => Regex.Unescape(m.Groups[1].Value)));
    }

    /// <summary>Texts.T("..." + "..."): the literal, or the literals a long text is joined from.</summary>
    [GeneratedRegex(@"\bTexts\.T\(\s*((?:""(?:[^""\\]|\\.)*""\s*\+?\s*)+)")]
    private static partial Regex TranslatedCall();

    [GeneratedRegex(@"""((?:[^""\\]|\\.)*)""")]
    private static partial Regex Literal();

    [GeneratedRegex(@"\{\d+")]
    private static partial Regex Placeholder();

    [Fact]
    public void Every_text_has_an_arabic_translation()
    {
        var arabic = Arabic();
        // Looked up by a variable: the views, the words for a part that does not show, the newsroom states and the two
        // texts a condition chooses between.
        var byVariable = ViewKinds.All.Select(v => v.Key())
            .Concat(["not placed", "hidden", "not placed (and the view has no items)"])
            .Concat(["InProduction", "ReadyForDesk", "Published", "Approved", "NeedsModeration", "Scheduled", "Killed"])
            .Concat([
                "'{0}' is in another region than in the mobile view; web views share one tree.",
                "'{0}' is not placed in the mobile view; web views share one tree."
            ]);
        var keys = InTheSources().Concat(byVariable).Distinct().ToList();

        keys.Count.ShouldBeGreaterThan(50);
        keys.Where(k => !arabic.ContainsKey(k)).ShouldBeEmpty();
        arabic.Keys.Where(k => !keys.Contains(k)).ShouldBeEmpty();
        foreach (var (key, text) in arabic)
            Placeholder().Matches(text).Select(m => m.Value).Distinct().Order().ToList()
                .ShouldBe(Placeholder().Matches(key).Select(m => m.Value).Distinct().Order().ToList(), $"\"{key}\"");
    }

    [Fact]
    public void A_text_follows_the_requests_language_and_falls_back_to_english()
    {
        var before = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = new CultureInfo("ar-EG");
            Texts.T("That content is archived.").ShouldBe("هذا المحتوى مؤرشف.");
            Texts.T("Post {0} has a design already.", 7).ShouldBe("للمنشور 7 تصميم أصلاً.");
            Texts.T("A text nobody translated.").ShouldBe("A text nobody translated.");

            CultureInfo.CurrentUICulture = new CultureInfo("en-US");
            Texts.T("Post {0} has a design already.", 7).ShouldBe("Post 7 has a design already.");
        }
        finally { CultureInfo.CurrentUICulture = before; }
    }
}
