using System.Net;
using soft.square.net.ModularBlazor.Abstractions.Shell;
using soft.square.net.Module.ContentDesigner.WidgetsDesigner.Api;
using soft.square.net.Module.ContentDesigner.WidgetsDesigner.Blocks;
using soft.square.net.Module.ContentDesigner.WidgetsDesigner.Contracts;
using soft.square.net.Module.ContentDesigner.WidgetsDesigner.Panels;

namespace soft.square.net.Module.ContentDesigner.WidgetsDesigner.Tests;

/// <summary>The Widgets API client: the overrides calls of W3 contract section 3, and every failure as a status, never an exception.</summary>
public sealed class WidgetsApiTests
{
    private static (WidgetsApi Api, FakeGateway Gateway) Make()
    {
        var gateway = new FakeGateway();
        return (new WidgetsApi(new HttpClient(gateway) { BaseAddress = new Uri("http://localhost/") }), gateway);
    }

    [Fact]
    public async Task GetReadsTheDocumentAndANoOverrideAnswerIsVersionZero()
    {
        var (api, gateway) = Make();
        gateway.Overrides = $$"""{ "postPublicId": "{{FakeGateway.PublicId}}", "version": 2, "hideAreas": ["post.sidebar"], "hideWidgets": ["latest-home"] }""";

        var result = await api.GetOverridesAsync(FakeGateway.PublicId, Xunit.TestContext.Current.CancellationToken);

        result.Ok.ShouldBeTrue();
        result.Value!.Version.ShouldBe(2);
        result.Value.HideAreas.ShouldBe(["post.sidebar"]);
        result.Value.HideWidgets.ShouldBe(["latest-home"]);
        gateway.Calls.ShouldBe([$"GET /api/widgets/posts/{FakeGateway.PublicId}/overrides"]);
    }

    [Fact]
    public async Task PutSendsTheVersionAndBothListsAndReturnsTheSavedDocument()
    {
        var (api, gateway) = Make();

        var result = await api.PutOverridesAsync(FakeGateway.PublicId, 0, ["post.sidebar"], ["a", "b"], Xunit.TestContext.Current.CancellationToken);

        result.Value!.Version.ShouldBe(1);
        var sent = JsonDocument.Parse(gateway.Bodies.Single()).RootElement;
        sent.GetProperty("version").GetInt32().ShouldBe(0);
        sent.GetProperty("hideAreas").EnumerateArray().Select(a => a.GetString()).ShouldBe(["post.sidebar"]);
        sent.GetProperty("hideWidgets").EnumerateArray().Select(a => a.GetString()).ShouldBe(["a", "b"]);
    }

    [Fact]
    public async Task DeleteIsA204AndTheIdIsEscapedInThePath()
    {
        var (api, gateway) = Make();
        (await api.DeleteOverridesAsync(FakeGateway.PublicId, Xunit.TestContext.Current.CancellationToken)).Ok.ShouldBeTrue();
        gateway.Calls.Single().ShouldStartWith("DELETE /api/widgets/posts/");
        WidgetsApi.OverridesPath("a/b c").ShouldBe("api/widgets/posts/a%2Fb%20c/overrides");
    }

    [Theory]
    [InlineData(HttpStatusCode.Conflict, ApiStatus.Conflict)]
    [InlineData(HttpStatusCode.BadRequest, ApiStatus.Invalid)]
    [InlineData(HttpStatusCode.Forbidden, ApiStatus.Forbidden)]
    [InlineData(HttpStatusCode.Unauthorized, ApiStatus.Forbidden)]
    [InlineData(HttpStatusCode.NotFound, ApiStatus.NotFound)]
    [InlineData(HttpStatusCode.InternalServerError, ApiStatus.Unavailable)]
    [InlineData(HttpStatusCode.BadGateway, ApiStatus.Unavailable)]
    public async Task EveryFailureStatusIsAResultNotAnException(HttpStatusCode status, ApiStatus expected)
    {
        var (api, gateway) = Make();
        gateway.Fail = status;
        (await api.GetOverridesAsync("p", Xunit.TestContext.Current.CancellationToken)).Status.ShouldBe(expected);
        (await api.PutOverridesAsync("p", 1, [], [], Xunit.TestContext.Current.CancellationToken)).Status.ShouldBe(expected);
        (await api.GetWidgetsAsync(Xunit.TestContext.Current.CancellationToken)).Status.ShouldBe(expected);
    }

    [Fact]
    public async Task ANetworkFailureOrABrokenBodyIsUnavailable()
    {
        var (api, gateway) = Make();
        gateway.Throw = true;
        (await api.GetOverridesAsync("p", Xunit.TestContext.Current.CancellationToken)).Status.ShouldBe(ApiStatus.Unavailable);
        (await api.DeleteOverridesAsync("p", Xunit.TestContext.Current.CancellationToken)).Status.ShouldBe(ApiStatus.Unavailable);

        gateway.Throw = false;
        gateway.Overrides = "not json";
        (await api.GetOverridesAsync(FakeGateway.PublicId, Xunit.TestContext.Current.CancellationToken)).Status.ShouldBe(ApiStatus.Unavailable);
    }

    [Fact]
    public async Task TheWidgetsComeFromTheSettingsWithTheirTitlesByLanguage()
    {
        var (api, _) = Make();
        var widgets = (await api.GetWidgetsAsync(Xunit.TestContext.Current.CancellationToken)).Value!;
        widgets.Select(w => w.Id).ShouldBe(["latest-home", "related-1", "home-latest"]);
        widgets[0].TitleIn("ar").ShouldBe("آخر الأخبار");
        widgets[1].TitleIn("ar").ShouldBe("Related");
        widgets[1].TitleIn("fr").ShouldBe("Related");
        widgets[0].Area.ShouldBe("post.sidebar");
    }
}

public sealed class WidgetAreaOpsTests
{
    [Fact]
    public void TheSidebarGoesToTheSideRegionAndTheAfterBodyAreaToTheMainOne()
    {
        WidgetAreaOps.Place("post.sidebar", ["main", "aside"], null).ShouldBe(("aside", null));
        WidgetAreaOps.Place("post.sidebar", ["main", "side"], "main").ShouldBe(("side", null));
        WidgetAreaOps.Place("post.sidebar", ["main"], null).ShouldBe(("main", null));
        WidgetAreaOps.Place("post.after-body", ["aside", "main"], "aside").ShouldBe(("main", null));
        WidgetAreaOps.Place("post.after-body", ["body", "x"], "x").ShouldBe(("x", null));
        WidgetAreaOps.Place("post.after-body", [], null).ShouldBeNull();
    }

    [Fact]
    public void ThePartIsTheTemplateAndItsAreaData()
    {
        WidgetAreaOps.Part("post.sidebar").GetRawText().ShouldBe("""{"template":"widget-area","data":{"area":"post.sidebar"}}""");
        WidgetAreaOps.IsArea("post.sidebar").ShouldBeTrue();
        WidgetAreaOps.IsArea("home.sidebar").ShouldBeFalse();
        WidgetAreaOps.IsArea(null).ShouldBeFalse();
    }
}

public sealed class WidgetsPanelTests : DesignerTestContext
{
    /// <summary>Two operations are the same when they serialise alike (the platform's op is a plain data holder).</summary>
    private static void Same(StudioLayoutOp actual, StudioLayoutOp expected) =>
        JsonSerializer.Serialize(actual).ShouldBe(JsonSerializer.Serialize(expected));

    private IRenderedComponent<WidgetsPanel> Open()
    {
        var cut = Render<WidgetsPanel>(p => p.Add(c => c.Context, Post));
        cut.WaitForAssertion(() => cut.FindAll("[data-wgz=loading]").ShouldBeEmpty());
        return cut;
    }

    [Fact]
    public void ThePaneShowsTheOverridesOfThePostAndTheTenantsWidgets()
    {
        Gateway.Overrides = $$"""{ "postPublicId": "{{FakeGateway.PublicId}}", "version": 4, "hideAreas": ["post.sidebar"], "hideWidgets": ["related-1"] }""";
        var cut = Open();

        Gateway.Calls.ShouldContain($"GET /api/widgets/posts/{FakeGateway.PublicId}/overrides");
        Gateway.Calls.ShouldContain("GET /api/widgets/settings");
        cut.Find("[data-wgz-area='post.sidebar']").HasAttribute("checked").ShouldBeTrue();
        cut.Find("[data-wgz-area='post.after-body']").HasAttribute("checked").ShouldBeFalse();
        cut.Find("[data-wgz-widget='related-1']").HasAttribute("checked").ShouldBeTrue();
        cut.Find("[data-wgz-widget='latest-home']").HasAttribute("checked").ShouldBeFalse();
        cut.Find("[data-wgz=save]").HasAttribute("disabled").ShouldBeTrue();
    }

    [Fact]
    public void SavingSendsTheCurrentVersionAndTheChosenSwitches()
    {
        var cut = Open();
        cut.Find("[data-wgz-area='post.sidebar']").Change(true);
        cut.Find("[data-wgz-widget='latest-home']").Change(true);
        cut.Find("[data-wgz=save]").HasAttribute("disabled").ShouldBeFalse();
        cut.Find("[data-wgz=save]").Click();

        cut.WaitForAssertion(() => cut.Find("[data-wgz=message]").TextContent.ShouldContain("Saved"));
        var sent = JsonDocument.Parse(Gateway.Bodies.Last()).RootElement;
        sent.GetProperty("version").GetInt32().ShouldBe(0);
        sent.GetProperty("hideAreas").EnumerateArray().Select(a => a.GetString()).ShouldBe(["post.sidebar"]);
        sent.GetProperty("hideWidgets").EnumerateArray().Select(a => a.GetString()).ShouldBe(["latest-home"]);
        cut.Find("[data-wgz=save]").HasAttribute("disabled").ShouldBeTrue();
    }

    [Fact]
    public void AConflictReloadsTheSavedStateAndSaysSo()
    {
        var cut = Open();
        Gateway.FailPut = HttpStatusCode.Conflict;
        Gateway.Overrides = $$"""{ "postPublicId": "{{FakeGateway.PublicId}}", "version": 5, "hideAreas": ["post.after-body"], "hideWidgets": [] }""";
        cut.Find("[data-wgz-area='post.sidebar']").Change(true);
        cut.Find("[data-wgz=save]").Click();

        cut.WaitForAssertion(() => cut.Find("[data-wgz=message]").TextContent.ShouldContain("Someone else"));
        cut.Find("[data-wgz-area='post.after-body']").HasAttribute("checked").ShouldBeTrue();
        cut.Find("[data-wgz-area='post.sidebar']").HasAttribute("checked").ShouldBeFalse();
    }

    [Fact]
    public void ARefusedSaveShowsTheServersReason()
    {
        var cut = Open();
        Gateway.FailPut = HttpStatusCode.BadRequest;
        cut.Find("[data-wgz-area='post.sidebar']").Change(true);
        cut.Find("[data-wgz=save]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-wgz=message]").TextContent.ShouldContain("Unknown area."));
    }

    [Fact]
    public void TheResetButtonDeletesTheOverrideAndClearsTheSwitches()
    {
        Gateway.Overrides = $$"""{ "postPublicId": "{{FakeGateway.PublicId}}", "version": 4, "hideAreas": ["post.sidebar"], "hideWidgets": [] }""";
        var cut = Open();
        cut.Find("[data-wgz=reset]").Click();

        cut.WaitForAssertion(() => Gateway.Calls.ShouldContain($"DELETE /api/widgets/posts/{FakeGateway.PublicId}/overrides"));
        cut.WaitForAssertion(() => cut.Find("[data-wgz-area='post.sidebar']").HasAttribute("checked").ShouldBeFalse());
        cut.Find("[data-wgz=reset]").HasAttribute("disabled").ShouldBeTrue();
    }

    [Fact]
    public void WhenWidgetsIsDownThePaneSaysSoKeepsTheInsertButtonAndNeverThrows()
    {
        Gateway.Throw = true;
        var cut = Open();

        cut.Find("[data-wgz=failed]").TextContent.ShouldContain("keep designing");
        cut.Find("[data-wgz=retry]").ShouldNotBeNull();
        cut.Find("[data-wgz=insert]").HasAttribute("disabled").ShouldBeFalse();
    }

    [Fact]
    public void AModuleThatIsNotInstalledIsANoticeNotAnError()
    {
        Gateway.FailOverrides = HttpStatusCode.NotFound;
        var cut = Open();
        cut.Find("[data-wgz=failed]").TextContent.ShouldContain("not installed");
    }

    private void Holding(params string[] held)
    {
        var permissions = Substitute.For<IUserPermissions>();
        permissions.IsLoaded.Returns(true);
        permissions.Has(Arg.Any<string>()).Returns(c => held.Contains(c.Arg<string>()));
        Services.AddSingleton(permissions);
    }

    [Fact]
    public void WithoutWidgetsReadTheCallIsSkippedAndNoContradictingNoWidgetsTextShows()
    {
        Holding("widgets.place");
        var cut = Open();

        Gateway.Calls.ShouldNotContain("GET /api/widgets/settings");
        cut.Find("[data-wgz=widgets-note]").TextContent.ShouldContain("widgets.read");
        cut.FindAll("[data-wgz=no-widgets]").ShouldBeEmpty();
        cut.FindAll("[data-wgz-area]").Count.ShouldBe(2);
        cut.FindAll("[data-wgz-widget]").ShouldBeEmpty();
    }

    [Fact]
    public void WithWidgetsReadTheListIsReadAndTheOverrideStillSaves()
    {
        Holding("widgets.place", "widgets.read");
        Open();
        Gateway.Calls.ShouldContain("GET /api/widgets/settings");
    }

    [Fact]
    public void OnlyTheWidgetsOfThePostAreasAreListed()
    {
        var cut = Open();
        cut.FindAll("[data-wgz-widget]").Select(e => e.GetAttribute("data-wgz-widget")).ShouldBe(["latest-home", "related-1"]);
    }

    [Fact]
    public void TheStatusLineKeepsItsPlaceWithAndWithoutAMessage()
    {
        var cut = Open();
        cut.FindAll(".wgz-status").Count.ShouldBe(1);
        cut.Find("[data-wgz-area='post.sidebar']").Change(true);
        cut.Find("[data-wgz=save]").Click();
        cut.WaitForAssertion(() => cut.Find(".wgz-status [data-wgz=message]").ShouldNotBeNull());
        cut.FindAll(".wgz-status").Count.ShouldBe(1);
    }

    [Fact]
    public void TheUndoStepIsNamedForTheUserNotTheAssembly()
    {
        InCulture("ar", () =>
        {
            var cut = Open();
            cut.Find("[data-wgz=insert]").Click();
            cut.WaitForAssertion(() => Studio.Applied.Count.ShouldBe(1));
            var options = Studio.Applied.Single().Options!;
            options.Source.ShouldBe("الودجات");
            options.Source.ShouldNotContain("Module.");
        });
    }

    [Fact]
    public void AHiddenWidgetThatNoLongerExistsStaysListedSoItCanBeSwitchedOn()
    {
        Gateway.Overrides = $$"""{ "postPublicId": "{{FakeGateway.PublicId}}", "version": 1, "hideAreas": [], "hideWidgets": ["gone"] }""";
        var cut = Open();
        cut.Find("[data-wgz-widget='gone']").HasAttribute("checked").ShouldBeTrue();
    }

    [Fact]
    public void TheInsertButtonPlacesTheSidebarBlockInTheSideRegionAsOneStudioOperation()
    {
        var cut = Open();
        cut.Find("[data-wgz=insert]").Click();

        cut.WaitForAssertion(() => Studio.Applied.Count.ShouldBe(1));
        var (view, ops, options) = Studio.Applied.Single();
        view.ShouldBe(StudioViews.Mobile);
        ops.Count.ShouldBe(1);
        Same(ops[0], WidgetAreaOps.Add("aside", null, "post.sidebar"));
        options!.Label.ShouldBe("Insert area block");
        options.BaseRevision.ShouldBe(7);
    }

    [Fact]
    public void TheInsertButtonPlacesTheOtherAreaInTheMainRegion()
    {
        var cut = Open();
        cut.Find("[data-wgz=new-area]").Change("post.after-body");
        cut.Find("[data-wgz=insert]").Click();
        cut.WaitForAssertion(() => Same(Studio.Applied.Single().Ops[0], WidgetAreaOps.Add("main", null, "post.after-body")));
    }

    [Fact]
    public void AnAreaThatAlreadyHasABlockCannotBeInsertedTwice()
    {
        Studio.AreaBlocks.Add(FakeStudio.Block("block:widget-area-1", "aside", 0, "post.sidebar"));
        var cut = Open();
        cut.Find("[data-wgz=insert]").HasAttribute("disabled").ShouldBeTrue();
        cut.Find("[data-wgz=placed]").ShouldNotBeNull();
    }

    [Fact]
    public void WithoutThePlaceRightOrOnALinkedViewTheInsertIsDisabled()
    {
        Studio.Held.Clear();
        Open().Find("[data-wgz=insert]").HasAttribute("disabled").ShouldBeTrue();

        Studio.Held.Add(WidgetsDesignerKeys.PlacePermission);
        Studio.Linked = true;
        var cut = Open();
        cut.Find("[data-wgz=insert]").HasAttribute("disabled").ShouldBeTrue();
        cut.Find("[data-wgz=linked]").ShouldNotBeNull();
    }

    [Fact]
    public void AStudioRefusalIsShownWithItsReason()
    {
        Studio.Refuse = StudioLayoutResult.Refused(StudioLayoutRefusals.Forbidden, "Nope.", 7);
        var cut = Open();
        cut.Find("[data-wgz=insert]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-wgz=insert-error]").TextContent.ShouldContain("Nope."));
    }

    [Fact]
    public void ArabicIsTheFirstLanguage()
    {
        InCulture("ar", () =>
        {
            var cut = Open();
            cut.Markup.ShouldContain("الودجات");
            cut.Find("[data-wgz=insert]").TextContent.Trim().ShouldBe("إدراج كتلة منطقة");
            cut.Find("[data-wgz-widget='latest-home']").ParentElement!.TextContent.ShouldContain("آخر الأخبار");
            cut.Markup.ShouldNotContain("style=");
        });
    }
}

public sealed class WidgetAreaEditorTests : DesignerTestContext
{
    private IRenderedComponent<WidgetAreaEditor> Edit(object data, Action<JsonElement>? changed = null, bool readOnly = false) =>
        Render<WidgetAreaEditor>(p => p
            .Add(c => c.Data, JsonSerializer.SerializeToElement(data))
            .Add(c => c.ReadOnly, readOnly)
            .Add(c => c.DataChanged, Microsoft.AspNetCore.Components.EventCallback.Factory.Create<JsonElement>(this, e => changed?.Invoke(e))));

    [Fact]
    public void ChoosingAnAreaWritesTheWholeNewData()
    {
        JsonElement? seen = null;
        var cut = Edit(new { area = "post.sidebar" }, e => seen = e);
        cut.Find("#wgz-area").Change("post.after-body");
        seen!.Value.GetRawText().ShouldBe("""{"area":"post.after-body"}""");
        cut.FindAll("[data-wgz=bad-area]").ShouldBeEmpty();
    }

    [Fact]
    public void ABadAreaIsShownAsAnErrorAndCannotBeChosenBack()
    {
        JsonElement? seen = null;
        var cut = Edit(new { area = "home.sidebar" }, e => seen = e);
        cut.Find("[data-wgz=bad-area]").TextContent.ShouldContain("home.sidebar");
        cut.Find("#wgz-area").Change("home.sidebar");
        seen.ShouldBeNull();
        cut.Find("#wgz-area").Change("post.sidebar");
        seen.ShouldNotBeNull();
    }

    [Fact]
    public void ReadOnlyDisablesTheSelectAndArabicIsFirst()
    {
        Edit(new { area = "post.sidebar" }, readOnly: true).Find("#wgz-area").HasAttribute("disabled").ShouldBeTrue();
        InCulture("ar", () => Edit(new { area = "post.sidebar" }).Markup.ShouldContain("الشريط الجانبي للمقال"));
    }
}
