using soft.square.net.ContentDesigner.Rendering.Model;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.Rendering;

/// <summary>
/// A content can sit in another (a post's body holds its heading and paragraphs): the renderer's blocks name it by its
/// content id at any depth, so the studio finds its values.
/// </summary>
public class NestedContentTests
{
    private static JsonElement Document => JsonDocument.Parse("""
    {
      "schemaId": "post.news", "schemaVersion": 2, "content": {}, "style": {},
      "children": [
        { "nodeId": "body", "schemaId": "block.body", "schemaVersion": 1, "content": {}, "style": {}, "children": [
            { "nodeId": "n-section", "schemaId": "block.section", "schemaVersion": 1, "content": {}, "style": {}, "children": [
                { "nodeId": "n-paragraph", "schemaId": "block.paragraph", "schemaVersion": 1, "content": { "text": "Deep" }, "style": {},
                  "children": [] } ] },
            { "nodeId": "n-plain", "schemaId": "block.heading", "schemaVersion": 1, "content": { "text": "No content" }, "style": {}, "children": [] } ] }
      ]
    }
    """).RootElement.Clone();

    [Fact]
    public void ANestedContentIsNamedByItsContentIdAtAnyDepth()
    {
        var byNode = new Dictionary<string, string> { ["body"] = "c-body", ["n-section"] = "c-section", ["n-paragraph"] = "c-paragraph" };

        var body = PostDocuments.Blocks(Document, byNode).ShouldHaveSingleItem();

        body.Id.ShouldBe("c-body");
        var section = body.Children![0];
        section.Id.ShouldBe("c-section");
        var paragraph = section.Children!.ShouldHaveSingleItem();
        paragraph.Id.ShouldBe("c-paragraph");
        paragraph.NodeId.ShouldBe("n-paragraph");
        paragraph.Content.GetProperty("text").GetString().ShouldBe("Deep");
        // A node that is no content of its own keeps its node id.
        body.Children![1].Id.ShouldBe("n-plain");
    }
}
