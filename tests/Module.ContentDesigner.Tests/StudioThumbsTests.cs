using soft.square.net.ContentDesigner.Rendering;
using soft.square.net.ContentDesigner.Rendering.Model;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;
using RenderDocument = soft.square.net.ContentDesigner.Rendering.Model.RenderDocument;
using RenderBlock = soft.square.net.ContentDesigner.Rendering.Model.RenderBlock;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>The pictures of the Contents and Toolbox tiles: a content, or a block template applied to one, rendered alone.</summary>
public class StudioThumbsTests
{
    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static RenderDocument Document() => new("post.news", "en", "A post", Json("""{ "headline": "A post" }"""),
    [
        new RenderBlock("h1", "n-h1", "block.heading", 1, Json("""{ "text": "Hello" }"""), Json("{}")),
        new RenderBlock("g1", "n-g1", "block.gallery", 1, Json("""{ "title": "More" }"""), Json("{}"),
            [new RenderBlock("i2", "n-i2", "block.image", 1, Json("""{ "alt": "Two" }"""), Json("{}"))]),
        new RenderBlock("h2", "n-h2", "block.heading", 1, Json("""{ "text": "Second" }"""), Json("{}"))
    ]);

    private static BlockTemplateDto Template(string field = "block.heading", JsonElement? content = null) => new()
    {
        Id = 4,
        Name = "Big title",
        FieldKey = field,
        PartOrder = ["text"],
        HiddenParts = ["subtitle"],
        Tokens = new Dictionary<string, string> { ["size"] = "xl" },
        Content = content
    };

    private static BlockNode Only(PageModel? page) =>
        page.ShouldNotBeNull().Children.OfType<RegionNode>().Single().Children.OfType<BlockNode>().Single();

    [Fact]
    public void A_content_shows_alone_even_inside_another_block()
    {
        Only(StudioThumbs.Content(Document(), "h2")).Block.Id.ShouldBe("h2");
        Only(StudioThumbs.Content(Document(), "i2")).Block.FieldKey.ShouldBe("block.image");
        StudioThumbs.Content(Document(), "nope").ShouldBeNull();
        StudioThumbs.Content(null, "h1").ShouldBeNull();
    }

    [Fact]
    public void A_template_shows_on_the_selected_block_of_its_field_else_the_first()
    {
        Only(StudioThumbs.Template(Document(), Template(), "h2")).Block.Id.ShouldBe("h2");
        Only(StudioThumbs.Template(Document(), Template(), "g1")).Block.Id.ShouldBe("h1"); // another field: the first heading
        Only(StudioThumbs.Template(Document(), Template(), null)).Block.Id.ShouldBe("h1");
    }

    [Fact]
    public void The_template_is_applied()
    {
        var node = Only(StudioThumbs.Template(Document(), Template()));

        node.HiddenEverywhere.ShouldContain("subtitle");
        node.PartOrder.ShouldContain("text");
    }

    [Fact]
    public void A_template_with_values_of_its_own_shows_them()
    {
        var own = Json("""{ "text": "Kept" }""");

        Only(StudioThumbs.Template(Document(), Template(content: own))).Block.Content.GetProperty("text").GetString().ShouldBe("Kept");
        // No block of its field in the post: its own values still make a picture.
        var alone = Only(StudioThumbs.Template(Document(), Template("block.quote", own)));
        alone.Block.FieldKey.ShouldBe("block.quote");
        alone.Block.Content.GetProperty("text").GetString().ShouldBe("Kept");
    }

    [Fact]
    public void A_template_of_a_field_the_post_lacks_without_values_has_no_picture() =>
        StudioThumbs.Template(Document(), Template("block.quote")).ShouldBeNull();
}
