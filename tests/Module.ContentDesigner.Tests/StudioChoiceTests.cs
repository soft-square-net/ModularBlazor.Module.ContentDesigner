using System.Net;
using soft.square.net.ModularBlazor.Abstractions.Preferences;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>
/// The switch between the classic and the new studio (new studio layout plan, S1): the tenant's setting (off / on /
/// new-users), the user's toggle in <see cref="IUserPreferences"/> (module <c>contentdesigner</c>, key <c>studio.mode</c>),
/// and the route the lists open. The classic route is not changed; the new one is next to it.
/// </summary>
public class StudioChoiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class Api(string? setting, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(request.RequestUri!.AbsolutePath == "/api/contentdesigner/studio-settings"
                ? new HttpResponseMessage(status) { Content = new StringContent($$"""{ "newStudio": "{{setting}}" }""", System.Text.Encoding.UTF8, "application/json") }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private static StudioChooser Chooser(string? setting, IUserPreferences? preferences, HttpStatusCode status = HttpStatusCode.OK) =>
        new(() => new ContentDesignerClient(new HttpClient(new Api(setting, status)) { BaseAddress = new Uri("http://localhost/") }), preferences);

    private static async Task<InMemoryUserPreferences> Chose(string? mode, bool classicSeen = false)
    {
        var preferences = new InMemoryUserPreferences();
        if (mode is not null) await preferences.SetAsync(StudioChoice.Module, StudioChoice.ModeKey, mode, Ct);
        if (classicSeen) await preferences.SetAsync(StudioChoice.Module, StudioChoice.ClassicSeenKey, true, Ct);
        return preferences;
    }

    // ───────────── the two routes ─────────────

    [Fact]
    public void The_classic_route_is_as_it_was_and_the_new_one_is_next_to_it()
    {
        StudioChoice.ClassicRoute(7).ShouldBe("contentdesigner/studio/7");
        StudioChoice.NewRoute(7).ShouldBe("contentdesigner/studio-new/7");
        var routes = typeof(ContentDesignerPageBase).Assembly.GetType("soft.square.net.Module.ContentDesigner.Pages.Studio")
            ?.GetCustomAttributes(typeof(Microsoft.AspNetCore.Components.RouteAttribute), false).Cast<Microsoft.AspNetCore.Components.RouteAttribute>()
            .Select(r => r.Template).ToList();
        routes.ShouldNotBeNull();
        routes.ShouldBe(["/contentdesigner/studio/{PostId:int}", "/contentdesigner/studio-new/{PostId:int}"], ignoreOrder: true);
    }

    // ───────────── which one opens ─────────────

    [Theory]
    // setting, the user's toggle, has used the classic studio → opens the new studio?
    [InlineData("off", null, false, false)]
    [InlineData("off", "new", false, false)]        // off: the new studio is not offered, whatever the toggle says
    [InlineData("on", null, false, true)]           // on: the default for everyone who has not chosen the classic one
    [InlineData("on", "new", false, true)]
    [InlineData("on", "classic", false, false)]
    [InlineData("on", null, true, true)]
    [InlineData("new-users", null, false, true)]    // new-users: the default for a user who never used the classic studio
    [InlineData("new-users", null, true, false)]    // ... and not for one who did
    [InlineData("new-users", "new", true, true)]    // ... unless they chose it
    [InlineData("new-users", "classic", false, false)]
    [InlineData(null, "new", false, false)]
    [InlineData("nonsense", null, false, false)]
    public void The_setting_and_the_toggle_decide(string? setting, string? mode, bool classicSeen, bool opensNew)
    {
        StudioChoice.UseNew(setting, mode, classicSeen).ShouldBe(opensNew);
        StudioChoice.RouteFor(7, setting, mode, classicSeen).ShouldBe(opensNew ? "contentdesigner/studio-new/7" : "contentdesigner/studio/7");
    }

    [Fact]
    public void The_new_studio_is_offered_for_on_and_new_users_only()
    {
        StudioChoice.Offered("on").ShouldBeTrue();
        StudioChoice.Offered("new-users").ShouldBeTrue();
        StudioChoice.Offered("off").ShouldBeFalse();
        StudioChoice.Offered(null).ShouldBeFalse();
    }

    [Fact]
    public async Task The_list_opens_the_studio_the_toggle_selects()
    {
        (await Chooser("on", await Chose(null)).RouteAsync(7, Ct)).ShouldBe("contentdesigner/studio-new/7");
        (await Chooser("on", await Chose("classic")).RouteAsync(7, Ct)).ShouldBe("contentdesigner/studio/7");
        (await Chooser("off", await Chose("new")).RouteAsync(7, Ct)).ShouldBe("contentdesigner/studio/7");
        (await Chooser("new-users", await Chose(null, classicSeen: true)).RouteAsync(7, Ct)).ShouldBe("contentdesigner/studio/7");
    }

    [Fact]
    public async Task Switching_keeps_the_toggle_in_the_users_preferences_and_the_list_follows()
    {
        var preferences = await Chose(null);
        var chooser = Chooser("new-users", preferences);

        (await chooser.SetModeAsync(StudioChoice.Classic, Ct)).ShouldBeTrue();
        (await preferences.GetAsync<string>("contentdesigner", "studio.mode", Ct)).ShouldBe("classic");
        (await chooser.RouteAsync(9, Ct)).ShouldBe("contentdesigner/studio/9");

        await chooser.SetModeAsync(StudioChoice.New, Ct);
        (await chooser.RouteAsync(9, Ct)).ShouldBe("contentdesigner/studio-new/9");
    }

    [Fact]
    public async Task Under_new_users_the_classic_studio_makes_the_user_no_longer_new()
    {
        var preferences = await Chose(null);
        var chooser = Chooser("new-users", preferences);
        (await chooser.RouteAsync(5, Ct)).ShouldBe("contentdesigner/studio-new/5");

        await chooser.MarkClassicSeenAsync(Ct);

        (await preferences.GetAsync<bool>("contentdesigner", "studio.classic-seen", Ct)).ShouldBeTrue();
        (await chooser.RouteAsync(5, Ct)).ShouldBe("contentdesigner/studio/5");
    }

    [Fact]
    public async Task Any_trouble_opens_the_classic_studio()
    {
        (await Chooser("on", null, HttpStatusCode.InternalServerError).RouteAsync(7, Ct)).ShouldBe("contentdesigner/studio/7"); // the setting could not be read
        (await Chooser("off", null).SettingAsync(Ct)).ShouldBe("off");
        (await Chooser("on", null).RouteAsync(7, Ct)).ShouldBe("contentdesigner/studio-new/7"); // no preferences service: the setting's default
        (await Chooser("on", null).SetModeAsync("new", Ct)).ShouldBeFalse();
    }

    [Fact]
    public void The_toggle_uses_a_valid_preference_module_and_keys()
    {
        UserPreferenceLimits.IsValidModule(StudioChoice.Module).ShouldBeTrue();
        UserPreferenceLimits.IsValidKey(StudioChoice.ModeKey).ShouldBeTrue();
        UserPreferenceLimits.IsValidKey(StudioChoice.ClassicSeenKey).ShouldBeTrue();
        UserPreferenceLimits.IsValidKey(StudioLayoutStore.Key("default")).ShouldBeTrue();
    }
}
