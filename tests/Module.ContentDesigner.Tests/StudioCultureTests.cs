using System.Net;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>Studio opens the post in the user's UI language, so an Arabic UI does not read it in English, left to right.</summary>
public class StudioCultureTests
{
    private sealed class Recorder : HttpMessageHandler
    {
        public List<Uri> Calls { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls.Add(request.RequestUri!);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        }
    }

    private static (StudioSession Session, Recorder Api) Session()
    {
        var api = new Recorder();
        var client = new WebApi.Modules.ContentDesigner.Client.ContentDesignerClient(new HttpClient(api) { BaseAddress = new Uri("http://localhost/") });
        return (new StudioSession(7, () => client, e => e.Message, (_, _) => ValueTask.CompletedTask), api);
    }

    [Fact]
    public async Task The_post_is_read_in_the_ui_language()
    {
        var (session, api) = Session();

        session.StartIn("ar");
        await session.OpenAsync();

        session.Culture.ShouldBe("ar");
        api.Calls.ShouldNotBeEmpty();
        api.Calls[0].Query.ShouldContain("culture=ar");
    }

    [Fact]
    public async Task A_culture_chosen_in_the_studio_is_not_replaced()
    {
        var (session, _) = Session();
        await session.SetCultureAsync("fr");

        session.StartIn("ar");

        session.Culture.ShouldBe("fr");
    }

    [Fact]
    public void No_ui_language_leaves_the_server_default()
    {
        var (session, _) = Session();

        session.StartIn(" ");

        session.Culture.ShouldBeNull();
    }
}
