using System.Net;
using System.Text;
using Shouldly;
using soft.square.net.Module.ContentDesigner.Studio;
using Xunit;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>"Send to desk" is Content's own submit: Content says who may send, and its refusal is what the user reads.</summary>
public class DeskSubmitTests
{
    private sealed class Fake(Func<HttpRequestMessage, (HttpStatusCode, string)> answer) : HttpMessageHandler
    {
        public List<string> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls.Add($"{request.Method} {request.RequestUri!.AbsolutePath} {(request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct))}".Trim());
            var (status, body) = answer(request);
            return new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private static DeskSubmit Route(Fake fake) => new(new HttpClient(fake) { BaseAddress = new Uri("https://gateway.test/") });

    [Theory]
    [InlineData("Draft", true, true)]
    [InlineData("Returned", true, true)]
    [InlineData("Submitted", false, false)]
    public async Task Content_says_where_the_post_stands_and_whether_it_may_be_sent(string state, bool can, bool writing)
    {
        var fake = new Fake(_ => (HttpStatusCode.OK, "{\"version\":4,\"state\":\"" + state + "\",\"actions\":{\"submit\":" + (can ? "true" : "false") + "}}"));

        var desk = await Route(fake).ReadAsync(7, TestContext.Current.CancellationToken);

        desk.ShouldBe(new DeskPost(4, state, can));
        desk!.Writing.ShouldBe(writing);
    }

    [Fact]
    public async Task A_post_Content_does_not_show_offers_nothing() =>
        (await Route(new Fake(_ => (HttpStatusCode.NotFound, "{}"))).ReadAsync(7, TestContext.Current.CancellationToken)).ShouldBeNull();

    [Fact]
    public async Task Sending_submits_the_post_at_its_version()
    {
        var fake = new Fake(_ => (HttpStatusCode.OK, "{}"));

        (await Route(fake).SubmitAsync(7, 4, TestContext.Current.CancellationToken)).ShouldBeNull();

        fake.Calls.ShouldBe(["POST /api/content/posts/7/submit {\"version\":4}"]);
    }

    [Fact]
    public async Task A_refusal_is_Contents_own_reason()
    {
        var fake = new Fake(_ => (HttpStatusCode.Conflict, """{"detail":"Post 7 belongs to a workflow run."}"""));

        (await Route(fake).SubmitAsync(7, 4, TestContext.Current.CancellationToken)).ShouldBe("Post 7 belongs to a workflow run.");
    }
}
