using System.Text.Json;
using soft.square.net.ContentDesigner.Rendering.Model;
using soft.square.net.Module.ContentDesigner.Studio;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>A picture block drawn through a DynamicFields display shows only a file it is given: the canvas gives it Storage's links.</summary>
public class StudioSourcesTests
{
    private const string Picture = "0190b5a1-0000-7000-8000-0000000000f1";
    private const string Inner = "0190b5a1-0000-7000-8000-0000000000f2";

    private static RenderBlock Block(string json, params RenderBlock[] children) =>
        new("b", "n", "block.image", 1, JsonDocument.Parse(json).RootElement.Clone(), default, children.Length == 0 ? null : children);

    private static StudioAssetLinks Links() =>
        new((file, _) => Task.FromResult(new StudioLinkAnswer(null)));

    [Fact]
    public void A_file_the_block_or_a_block_inside_it_holds_is_given_an_address()
    {
        using var links = Links();
        var block = Block($$"""{ "image": "{{Picture}}", "caption": "a picture" }""", Block($$"""{ "items": ["{{Inner}}"] }"""));

        var sources = StudioSources.Of(block, links)!;

        sources.Files!.Keys.ShouldBe([Picture, Inner], ignoreOrder: true);
        sources.Files[Picture].Url.ShouldBe(StudioAssetLinks.Waiting); // until Storage answers; the canvas renders again then
    }

    [Fact]
    public void A_block_without_files_needs_no_sources()
    {
        using var links = Links();
        StudioSources.Of(Block("""{ "caption": "none" }"""), links).ShouldBeNull();
        StudioSources.Of(Block($$"""{ "image": "{{Picture}}" }"""), null).ShouldBeNull();
    }
}
