using System.Net;
using System.Text;
using System.Text.Json;
using Shouldly;
using soft.square.net.Module.ContentDesigner.Studio;
using Xunit;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>The Writer's own blocks: what the story's place takes, made in the post by Content, which decides who may.</summary>
public class StoryBlocksTests
{
    private const string InBody = """{"contentId":"b","fieldKey":"block.body","fieldVersion":1,"parent":null},{"contentId":"p1","fieldKey":"block.paragraph","fieldVersion":1,"parent":"b"},{"contentId":"p2","fieldKey":"block.paragraph","fieldVersion":1,"parent":"b"}""";

    private sealed class Fake(string contents = InBody, bool may = true, HttpStatusCode created = HttpStatusCode.Created) : HttpMessageHandler
    {
        public JsonElement? Made { get; private set; }
        public string? Read { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (request.Method == HttpMethod.Post)
            {
                path.ShouldBe("/api/content/contents");
                Made = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)).RootElement;
                return Answer(created, created == HttpStatusCode.Created ? """{"id":"new"}""" : """{"detail":"Not now."}""");
            }
            if (path == "/api/content/posts/7")
                return Answer(HttpStatusCode.OK, "{\"version\":5,\"actions\":{\"addContent\":" + (may ? "true" : "false")
                    + "},\"document\":{\"schemaId\":\"post.news\",\"schemaVersion\":3},\"contents\":[" + contents + "]}");
            Read = path;
            return Answer(HttpStatusCode.OK, """
                {"field":{"children":[{"fieldKey":"block.heading","version":1,"min":0,"max":1},{"fieldKey":"block.text","version":1,"min":0},
                {"fieldKey":"block.paragraph","version":2,"min":0},{"fieldKey":"block.video","version":1,"min":0},{"fieldKey":"block.image","version":4,"min":0}]}}
                """);
        }

        private static HttpResponseMessage Answer(HttpStatusCode status, string body) => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }

    private static StoryBlocks Route(Fake fake) => new(new HttpClient(fake) { BaseAddress = new Uri("https://gateway.test/") });
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_body_says_which_blocks_and_versions_are_offered()
    {
        var fake = new Fake();

        var place = (await Route(fake).PlaceAsync(7, Ct))!;

        fake.Read.ShouldBe("/api/dynamicfields/fields/block.body/versions/1");
        place.Parent.ShouldBe("b");
        place.Blocks.ShouldBe([new("block.paragraph", 2), new("block.heading", 1), new("block.image", 4)]);
    }

    [Fact]
    public async Task A_kind_without_a_body_takes_them_at_its_top_and_a_full_one_is_left_out()
    {
        var fake = new Fake("""{"contentId":"h","fieldKey":"block.heading","fieldVersion":1,"parent":null}""");

        var place = (await Route(fake).PlaceAsync(7, Ct))!;

        fake.Read.ShouldBe("/api/dynamicfields/fields/post.news/versions/3");
        place.Parent.ShouldBeNull();
        place.Blocks.Select(b => b.Field).ShouldBe(["block.paragraph", "block.image"]);
    }

    [Fact]
    public async Task Without_the_right_nothing_is_offered() => (await Route(new Fake(may: false)).PlaceAsync(7, Ct)).ShouldBeNull();

    [Theory]
    [InlineData("p1", 1)]
    [InlineData("b", null)] // the body itself is selected: at its end
    [InlineData(null, null)]
    public async Task A_block_is_made_in_the_body_after_the_selected_one(string? after, int? index)
    {
        var fake = new Fake();
        var values = JsonSerializer.SerializeToElement(new { text = "<p>x</p>" });

        var (id, refused) = await Route(fake).AddAsync(7, new("post.news", "b", []), "block.paragraph", 2, values, WriterValues.Nothing, after, Ct);

        (id, refused).ShouldBe(("new", null));
        var made = fake.Made!.Value;
        made.GetProperty("postVersion").GetInt32().ShouldBe(5);
        made.GetProperty("parent").GetString().ShouldBe("b");
        (made.GetProperty("index").ValueKind == JsonValueKind.Null ? (int?)null : made.GetProperty("index").GetInt32()).ShouldBe(index);
        made.GetProperty("values").GetProperty("schemaId").GetString().ShouldBe("block.paragraph");
        made.GetProperty("values").GetProperty("content").GetProperty("text").GetString().ShouldBe("<p>x</p>");
    }

    [Fact]
    public async Task A_refusal_is_Contents_own_reason() =>
        (await Route(new Fake(created: HttpStatusCode.Conflict)).AddAsync(7, new("post.news", "b", []), "block.paragraph", 2, WriterValues.Nothing, WriterValues.Nothing, null, Ct))
            .ShouldBe((null, "Not now."));
}
