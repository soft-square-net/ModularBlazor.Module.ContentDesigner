using System.Net;
using System.Text;
using System.Text.Json;
using Shouldly;
using soft.square.net.Module.ContentDesigner.Studio;
using Xunit;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>"Story details": the post's own values, read from Content and saved there, never over somebody else's change.</summary>
public class PostDetailsTests
{
    private const string Held = """{"headline":"A","old":"kept"}""";

    private sealed class Fake : HttpMessageHandler
    {
        public string Content { get; set; } = Held;
        public int Version { get; set; } = 4;
        public HttpStatusCode SaveStatus { get; init; } = HttpStatusCode.OK;
        public JsonElement? Saved { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.Method == HttpMethod.Put)
            {
                request.RequestUri!.AbsolutePath.ShouldBe("/api/content/posts/7/root");
                Saved = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)).RootElement;
                return Answer(SaveStatus, """{"detail":"Not in this stage."}""");
            }
            return Answer(HttpStatusCode.OK, "{\"version\":" + Version + ",\"richText\":\"full\",\"actions\":{\"editValues\":true},\"document\":{\"schemaId\":\"post.news\",\"schemaVersion\":2,\"content\":"
                + Content + ",\"style\":{}}}");
        }

        private static HttpResponseMessage Answer(HttpStatusCode status, string body) => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }

    private static PostDetails Route(Fake fake) => new(new HttpClient(fake) { BaseAddress = new Uri("https://gateway.test/") });

    private static JsonElement Answered(string json) => JsonDocument.Parse(json).RootElement;

    private static async Task<string?> Save(Fake fake, PostRoot seen) => await Route(fake).SaveAsync(7, seen,
        new WriterValues("post.news", 2, Answered("""{"headline":"A","description":"Short"}"""), WriterValues.Nothing, 7), ["headline", "description", "image"], "changed", TestContext.Current.CancellationToken);

    [Fact]
    public async Task The_answer_is_saved_at_the_posts_version_now_and_keeps_a_value_the_field_dropped()
    {
        var fake = new Fake();
        var seen = (await Route(fake).ReadAsync(7, TestContext.Current.CancellationToken))!;
        seen.CanEdit.ShouldBeTrue();
        fake.Version = 6; // the page's text was saved meanwhile: not these values

        (await Save(fake, seen)).ShouldBeNull();

        fake.Saved!.Value.GetProperty("version").GetInt32().ShouldBe(6);
        fake.Saved.Value.GetProperty("fieldVersion").GetInt32().ShouldBe(2);
        fake.Saved.Value.GetProperty("content").GetRawText().ShouldBe("""{"headline":"A","description":"Short","old":"kept"}""");
    }

    [Fact]
    public async Task Details_somebody_changed_meanwhile_are_not_overwritten()
    {
        var fake = new Fake();
        var seen = (await Route(fake).ReadAsync(7, TestContext.Current.CancellationToken))!;
        fake.Content = """{"headline":"B"}""";

        (await Save(fake, seen)).ShouldBe("changed");
        fake.Saved.ShouldBeNull();
    }

    [Fact]
    public async Task A_refusal_is_Contents_own_reason()
    {
        var fake = new Fake { SaveStatus = HttpStatusCode.Forbidden };
        var seen = (await Route(fake).ReadAsync(7, TestContext.Current.CancellationToken))!;

        (await Save(fake, seen)).ShouldBe("Not in this stage.");
    }
}
