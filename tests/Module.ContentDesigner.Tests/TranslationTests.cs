using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.ModularBlazor.Abstractions.Shell;
using soft.square.net.Module.ContentDesigner.Studio;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>
/// Arabic and English: every text the module shows has an Arabic entry (the keys are the English texts, so English needs
/// no file), the file ships inside the module, and a saved dock layout takes today's tab titles.
/// </summary>
public partial class TranslationTests
{
    private static readonly Assembly Module = typeof(ContentDesignerPageBase).Assembly;

    private static string ModuleDir()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var module = Path.Combine(dir.FullName, "src", "Module.ContentDesigner");
            if (Directory.Exists(module)) return module;
        }
        throw new InvalidOperationException("src/Module.ContentDesigner was not found above the test binaries.");
    }

    private static Dictionary<string, string> Arabic()
    {
        using var stream = Module.GetManifestResourceStream("i18n/ar.json")
            ?? throw new InvalidOperationException("i18n/ar.json is not embedded in the module.");
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
    }

    /// <summary>The texts looked up by a variable, so no L["..."] names them.</summary>
    private static IEnumerable<string> LookedUpByVariable()
    {
        foreach (var view in Views.All.Where(v => v != Views.Amp)) yield return view;
        foreach (var kind in new[] { "Section", "Row", "Column" }) yield return kind; // regions
        foreach (var part in new[] { "prop", "content", "body" }) yield return part;
        foreach (var field in new[] { "Audio", "Gallery", "Heading", "Image", "Paragraph", "Posts", "Quote", "Text", "Video" }) yield return field;
        foreach (var what in new[] { "updated", "changed", "state changed", "deleted", "detached", "attached", "created" }) yield return what; // feed events
        foreach (var stage in StudioText.Stages) yield return stage.Replace('-', ' ');
        foreach (var stage in new[] { "review", "published", "approved", "rejected", "draft" }) yield return stage;
        foreach (var state in new[] { "In production", "Needs moderation", "Ready for desk", "Scheduled", "Published", "Approved", "Killed" }) yield return state;
        foreach (var kind in StudioText.ValueKinds.Values) yield return kind;
        foreach (var kind in WorkflowText.StepTypes.Values) yield return kind;
        foreach (var status in WorkflowText.Statuses.Values) yield return status;
        foreach (var (token, values) in Tokens.Values)
        {
            yield return token;
            // Sizes, heading levels, ratios and numbers read the same in both languages.
            foreach (var value in values.Where(v => !LanguageNeutral().IsMatch(v))) yield return value;
        }
    }

    /// <summary>Every L[...] of the sources: its first literal, or every literal of a choice or switch inside it.</summary>
    private static IEnumerable<string> InTheSources()
    {
        var files = Directory.EnumerateFiles(ModuleDir(), "*.*", SearchOption.AllDirectories)
            .Where(f => (f.EndsWith(".razor", StringComparison.Ordinal) || f.EndsWith(".cs", StringComparison.Ordinal))
                        && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));
        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            foreach (Match match in LocalizedText().Matches(text)) yield return Regex.Unescape(match.Groups[1].Value);
            foreach (Match choice in LocalizedSwitch().Matches(text))
                foreach (Match literal in SwitchArm().Matches(choice.Value)) yield return Regex.Unescape(literal.Groups[1].Value);
        }
    }

    private static HashSet<string> Keys()
    {
        var keys = InTheSources().Concat(LookedUpByVariable()).ToHashSet(StringComparer.Ordinal);
        foreach (var panel in Module.GetCustomAttributes<DockPanelAttribute>()) keys.Add(panel.Title);
        foreach (var link in Module.GetCustomAttributes<MenuLinkAttribute>()) keys.Add(link.Title); // the menu entries, read at upload
        return keys;
    }

    [GeneratedRegex(@"\bL\[""((?:[^""\\]|\\.)*)""")]
    private static partial Regex LocalizedText();

    [GeneratedRegex(@"\bL\[\([^\]]*?\)\s*switch\s*\{.*?\}\]", RegexOptions.Singleline)]
    private static partial Regex LocalizedSwitch();

    [GeneratedRegex(@"=>\s*""((?:[^""\\]|\\.)*)""")]
    private static partial Regex SwitchArm();

    [GeneratedRegex(@"^(h[1-6]|\d+(-\d+)?)$")]
    private static partial Regex LanguageNeutral();

    [GeneratedRegex(@"\{\d+")]
    private static partial Regex Placeholder();

    [Fact]
    public void Every_text_has_an_arabic_translation()
    {
        var arabic = Arabic();
        var keys = Keys();

        keys.Count.ShouldBeGreaterThan(300);
        keys.Where(k => !arabic.ContainsKey(k)).ShouldBeEmpty();
    }

    [Fact]
    public void No_translation_is_left_over()
    {
        var keys = Keys();

        Arabic().Keys.Where(k => !keys.Contains(k)).ShouldBeEmpty();
    }

    [Fact]
    public void Translations_keep_their_placeholders()
    {
        foreach (var (key, text) in Arabic())
        {
            text.ShouldNotBeNullOrWhiteSpace(key);
            Placeholder().Matches(text).Select(m => m.Value).Distinct().Order().ToList()
                .ShouldBe(Placeholder().Matches(key).Select(m => m.Value).Distinct().Order().ToList(), $"\"{key}\"");
        }
    }

    [Fact]
    public void The_names_the_studio_gives_follow_the_ui_language()
    {
        var before = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = new CultureInfo("ar");
            Views.Label(Views.Mobile).ShouldBe("الجوال");
            Views.Label(Views.Amp).ShouldBe("AMP");
            StudioText.RegionKind("Row").ShouldBe("صف");
            StudioText.Stage("in-progress").ShouldBe("قيد العمل");
            StudioText.ProjectState("ReadyForDesk").ShouldBe("جاهز لمكتب التحرير");
            StudioText.Field("block.video").ShouldBe("فيديو");
            StudioText.Field("block.price-table").ShouldBe("Price table"); // another module's field has no translation here
            StudioText.Token("16-9").ShouldBe("16-9");

            CultureInfo.CurrentUICulture = new CultureInfo("en");
            Views.Label(Views.Mobile).ShouldBe("Mobile");
            StudioText.Stage("in-progress").ShouldBe("in progress");
            StudioText.ProjectState("ReadyForDesk").ShouldBe("Ready for desk");
        }
        finally { CultureInfo.CurrentUICulture = before; }
    }

    [Fact]
    public void A_saved_layout_takes_todays_tab_titles()
    {
        const string saved = """
            {"version":1,"root":{"type":"split","id":"s1","direction":"row","children":[
              {"type":"group","id":"g1","activeId":"p2","panels":[
                {"id":"p1","key":"designer","title":"Designer","state":{"title":"kept","key":"output"}},
                {"id":"p2","key":"output","title":"Output"},
                {"id":"p3","key":"elsa.workflow","title":"Another module's pane"}]}]},
             "left":{"type":"group","id":"g2","panels":[{"id":"p4","key":"contents"}]}}
            """;
        var titles = new Dictionary<string, string> { ["designer"] = "المصمم", ["output"] = "المخرجات", ["contents"] = "المحتويات" };

        var layout = JsonNode.Parse(DockLayouts.Retitle(saved, titles)!)!;

        var panels = layout["root"]!["children"]![0]!["panels"]!.AsArray();
        panels.Select(p => (string)p!["title"]!).ShouldBe(["المصمم", "المخرجات", "Another module's pane"]);
        ((string)layout["left"]!["panels"]![0]!["title"]!).ShouldBe("المحتويات");
        panels[0]!["state"]!.ToJsonString().ShouldBe("""{"title":"kept","key":"output"}""");
        ((string)layout["root"]!["children"]![0]!["activeId"]!).ShouldBe("p2");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("""{"root":{"type":"group","panels":[{"key":"designer","title":"Designer"}]}}""")]
    public void A_layout_with_nothing_to_retitle_is_left_alone(string? saved) =>
        DockLayouts.Retitle(saved, new Dictionary<string, string> { ["designer"] = "Designer" }).ShouldBeNull();

    /// <summary>
    /// S7 T1. A key twice in an i18n file made the client-module inspector throw (S6 D1: "Link" in ar.json) and abort every local
    /// install, while <see cref="JsonSerializer"/> into a dictionary keeps the last one silently, so only a scan of the tokens sees it.
    /// </summary>
    [Fact]
    public void No_i18n_file_has_a_key_twice()
    {
        var files = Directory.EnumerateFiles(Path.Combine(ModuleDir(), "i18n"), "*.json").ToList();
        files.ShouldNotBeEmpty();
        foreach (var file in files)
        {
            var reader = new Utf8JsonReader(File.ReadAllBytes(file), new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip });
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var duplicates = new List<string>();
            while (reader.Read())
                if (reader.TokenType == JsonTokenType.PropertyName && reader.CurrentDepth == 1 && !seen.Add(reader.GetString()!))
                    duplicates.Add(reader.GetString()!);
            duplicates.ShouldBeEmpty($"{Path.GetFileName(file)} has these keys more than once");
        }
    }
}
