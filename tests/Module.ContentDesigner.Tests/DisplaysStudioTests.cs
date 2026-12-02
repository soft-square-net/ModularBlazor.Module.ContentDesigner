using soft.square.net.ModularBlazor.Abstractions.Shell;
using RenderBlock = soft.square.net.ContentDesigner.Rendering.Model.RenderBlock;
using RenderDocument = soft.square.net.ContentDesigner.Rendering.Model.RenderDocument;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>
/// The studio's side of Displays D2 (SEO rollout wave 6b): the Display of a placement, the body part (formerly items)
/// and its tree, and the SEO checks on the display drafts.
/// </summary>
public class DisplaysStudioTests
{
    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static readonly JsonElement Empty = Json("{}");

    private sealed class FakePageContext : IPageContext
    {
        private readonly Dictionary<string, string> _values = [];
        public IReadOnlyDictionary<string, string> Values => _values;
        public string? Get(string key) => _values.GetValueOrDefault(key);
        public void Set(string key, string value) { _values[key] = value; Changed?.Invoke(); }
        public void Clear(string key) { if (_values.Remove(key)) Changed?.Invoke(); }
        public event Action? Changed;
    }

    private static DViews Web(DView mobile) => new(mobile, DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile));

    // ───────────── the SEO checks use the drafts ─────────────

    [Fact]
    public void While_the_studio_hosts_the_panel_its_checks_use_the_display_drafts()
    {
        var context = new FakePageContext();
        var link = new PageContextSeoLink(12, context, () => true);

        link.Saved();
        context.Get(SeoKeys.Displays).ShouldBe("draft");
        SeoKeys.Displays.ShouldBe("contentdesigner.displays");

        link.Dispose();
        context.Get(SeoKeys.Displays).ShouldBeNull();
    }

    [Fact]
    public void The_drafts_are_asked_for_before_the_first_check_and_never_without_the_panel()
    {
        var shown = new FakePageContext();
        using (var link = new PageContextSeoLink(12, shown, () => true)) link.Show("ar", unsaved: false);
        var none = new FakePageContext();
        using (var link = new PageContextSeoLink(12, none, () => false)) { link.Show("ar", false); link.Saved(); }

        none.Get(SeoKeys.Displays).ShouldBeNull();
    }

    // ───────────── the body part ─────────────

    [Fact]
    public void A_design_saved_with_items_is_read_with_the_body()
    {
        var views = Web(new DView([new DRegion("main", "Section")], [new DPlacement("prop:headline", "main", 0), new DPlacement("items", "main", 1)]));

        var read = StudioJson.Normalized(views);

        read.Mobile.AllPlacements.Select(p => p.Part).ShouldBe(["prop:headline", "body"]);
        DesignEditor.FindPlacement(read.Mobile, DesignEditor.Body).ShouldNotBeNull();
        StudioJson.Normalized(read).Mobile.ShouldBeSameAs(read.Mobile); // nothing to change: the same view
    }

    [Fact]
    public void The_body_tree_is_what_the_body_shows_nested_as_Content_holds_it()
    {
        var section = new RenderBlock("n-s", "n-s", "block.section", 1, Json("""{ "heading": "<b>Background</b> of the story" }"""), Empty,
            [new RenderBlock("n-p", "n-p", "block.paragraph", 1, Json("""{ "text": "First words" }"""), Empty)]);
        var body = new RenderBlock("b1", "n-b", "block.body", 1, Empty, Empty, [section]);
        var placed = new RenderBlock("q1", "n-q", "block.quote", 1, Json("""{ "text": "Placed by name" }"""), Empty);
        var document = new RenderDocument("post.news", "en", "A post", Empty, [body, placed]);
        var view = new DView([new DRegion("main", "Section")], [new DPlacement("content:q1", "main", 0), new DPlacement("body", "main", 1)]);

        var tree = BodyTree.Of(view, document);

        var top = tree.ShouldHaveSingleItem();
        top.Select.ShouldBe("content:b1");
        top.FieldKey.ShouldBe("block.body");
        var nested = top.Children.ShouldHaveSingleItem();
        nested.Title.ShouldBe("Background of the story");
        nested.Select.ShouldBe("content:b1"); // a nested block selects its top-level content
        nested.Children.ShouldHaveSingleItem().Title.ShouldBe("First words");
    }

    // ───────────── a placement's display ─────────────

    [Fact]
    public void A_content_s_display_is_set_per_view_and_cleared_with_null()
    {
        var views = Web(new DView([new DRegion("main", "Section")], [new DPlacement("content:a", "main", 0), new DPlacement("prop:headline", "main", 1)]));

        var set = DesignEditor.SetDisplay(views, Views.Mobile, "content:a", "card");

        DesignEditor.FindPlacement(set.Mobile, "content:a")!.Display.ShouldBe("card");
        DesignEditor.FindPlacement(DesignEditor.SetDisplay(set, Views.Mobile, "content:a", null).Mobile, "content:a")!.Display.ShouldBeNull();
        Should.Throw<EditException>(() => DesignEditor.SetDisplay(views, Views.Mobile, "prop:headline", "card"));
        Should.Throw<EditException>(() => DesignEditor.SetDisplay(views, Views.Mobile, "content:a", "Not A Key"));
    }

    [Fact]
    public void The_page_carries_each_block_s_display_and_marks_the_body_s_blocks()
    {
        var document = new RenderDocument("post.news", "en", "A post", Empty,
        [
            new RenderBlock("q1", "n-q1", "block.quote", 1, Empty, Empty),
            new RenderBlock("p1", "n-p1", "block.paragraph", 1, Empty, Empty)
        ]);
        var views = Web(new DView([new DRegion("main", "Section")],
            [new DPlacement("content:q1", "main", 0, BlockTemplateId: 3, Display: "card"), new DPlacement("items", "main", 1)]));
        var templates = new Dictionary<int, soft.square.net.ContentDesigner.Rendering.Model.RenderBlockTemplate>
        {
            [3] = new(Tokens: new Dictionary<string, string> { ["tone"] = "accent" })
        };

        var page = RenderMapping.Page(document, RenderMapping.Design(views, templates), Views.Mobile);

        var blocks = ((soft.square.net.ContentDesigner.Rendering.RegionNode)page.Children.ShouldHaveSingleItem()).Children
            .Cast<soft.square.net.ContentDesigner.Rendering.BlockNode>().ToList();
        blocks.Select(b => (b.Block.Id, b.Display, b.InBody)).ShouldBe([("q1", "card", false), ("p1", (string?)null, true)]);
        blocks[0].Attributes.ContainsKey("data-mb-tone").ShouldBeFalse(); // with a display, its old template shapes nothing
    }
}
