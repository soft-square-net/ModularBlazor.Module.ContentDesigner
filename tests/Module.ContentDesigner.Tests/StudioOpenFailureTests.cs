using System.Globalization;
using System.Net;
using Bunit;
using soft.square.net.Module.ContentDesigner.Panels;
using soft.square.net.Module.ContentDesigner.Studio;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>The new studio opening a post that does not exist (404), that the user may not open (403), or that fails otherwise: it says so, with a way back.</summary>
public sealed class StudioOpenFailureTests : BunitContext
{
    private sealed class Answer(HttpStatusCode status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent("{\"detail\":\"No such post.\"}", System.Text.Encoding.UTF8, "application/json")
            });
    }

    private sealed class NoDrafts : IDraftStore
    {
        public Task<bool> SaveAsync(string key, StoredDraft draft) => Task.FromResult(true);
        public Task<StoredDraft?> LoadAsync(string key) => Task.FromResult<StoredDraft?>(null);
        public Task RemoveAsync(string key) => Task.CompletedTask;
    }

    private static async Task<StudioSession> OpenedWith(HttpStatusCode status)
    {
        var client = new ContentDesignerClient(new HttpClient(new Answer(status)) { BaseAddress = new Uri("http://localhost/") });
        var session = new StudioSession(404, () => client, e => e.Message, (_, _) => ValueTask.CompletedTask, new NoDrafts(), "editor-1");
        (await session.OpenAsync()).ShouldBeFalse();
        return session;
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, StudioOpenFailure.NotFound)]
    [InlineData(HttpStatusCode.Forbidden, StudioOpenFailure.Forbidden)]
    [InlineData(HttpStatusCode.InternalServerError, StudioOpenFailure.Other)]
    public async Task A_post_that_fails_to_open_says_why(HttpStatusCode status, StudioOpenFailure expected)
    {
        var session = await OpenedWith(status);
        session.OpenFailure.ShouldBe(expected);
        session.Views.ShouldBeNull();
        session.RightsKnown.ShouldBeTrue(); // the page does not wait for rights that will never come
    }

    [Theory]
    [InlineData("en", StudioOpenFailure.NotFound, "This post was not found", "Post 404 does not exist")]
    [InlineData("en", StudioOpenFailure.Forbidden, "You may not open this post", "no right to open post 404")]
    [InlineData("ar", StudioOpenFailure.NotFound, "المنشور غير موجود", "المنشور ٤٠٤ غير موجود")]
    [InlineData("ar", StudioOpenFailure.Forbidden, "لا تملك صلاحية فتح هذا المنشور", "المنشور ٤٠٤")]
    public void The_message_is_clear_and_a_link_leads_back_to_the_posts_list(string culture, StudioOpenFailure failure, string title, string text)
    {
        var before = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = new CultureInfo(culture);
        try
        {
            var cut = Render<StudioOpenError>(p => p.Add(c => c.Failure, failure).Add(c => c.PostId, 404));
            cut.Find("[role=alert]").GetAttribute("data-failure").ShouldBe(failure.ToString().ToLowerInvariant());
            cut.Find(".cd-open-error__title").TextContent.ShouldBe(title);
            cut.Find(".cd-open-error__text").TextContent.ShouldContain(text);
            var back = cut.Find("a.cd-open-error__back");
            back.GetAttribute("href").ShouldBe("contentdesigner");
            back.TextContent.ShouldBe(culture == "ar" ? "العودة إلى قائمة المنشورات" : "Back to the posts list");
        }
        finally { CultureInfo.CurrentUICulture = before; }
    }

    [Fact]
    public void The_404_and_403_messages_differ()
    {
        var notFound = Render<StudioOpenError>(p => p.Add(c => c.Failure, StudioOpenFailure.NotFound).Add(c => c.PostId, 1));
        var forbidden = Render<StudioOpenError>(p => p.Add(c => c.Failure, StudioOpenFailure.Forbidden).Add(c => c.PostId, 1));
        notFound.Find(".cd-open-error__title").TextContent.ShouldNotBe(forbidden.Find(".cd-open-error__title").TextContent);
    }
}
