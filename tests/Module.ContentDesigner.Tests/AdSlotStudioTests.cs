using System.Net;
using System.Text.Json;
using soft.square.net.ContentDesigner.Rendering.Model;
using soft.square.net.Module.ContentDesigner.Studio.Handles;
using soft.square.net.ModularBlazor.Abstractions.Shell;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>
/// The studio side of the ad slot block (ads slots plan, A2-1): the layout operations refuse a block whose template asks
/// for a permission (<c>ads.place</c>) the caller lacks, in Arabic first; they work with it; and everything else is as before.
/// </summary>
public class AdSlotStudioTests
{
    private sealed class Api : HttpMessageHandler
    {
        public string Rights { get; set; } = """{ "postId": 7, "canArrange": true, "canPublish": true, "blockPermissions": ["ads.place"] }""";

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(request.RequestUri!.AbsolutePath == "/api/contentdesigner/posts/7/rights"
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Rights, System.Text.Encoding.UTF8, "application/json") }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    private static DViews Sample(bool withAd) => new(
        new DView(
            [new DRegion("head", "Section", Order: 0), new DRegion("main", "Section", Order: 1), new DRegion("side", "Section", Order: 2)],
            [new DPlacement("prop:headline", "head", 0), new DPlacement("content:a", "main", 0),
             .. withAd ? [new DPlacement("block:ad-slot-1", "side", 0, Block: new DBlock("ad-slot", AdData()))] : Array.Empty<DPlacement>()]),
        DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile));

    private static JsonElement AdData(string kind = "top-banner") =>
        JsonSerializer.SerializeToElement(new { slot = kind, kind, reserve = new { mobile = 100, desktop = 250 } });

    private static JsonElement InsertAd() => JsonSerializer.SerializeToElement(new { template = "ad-slot", data = AdData() });

    private static async Task<(StudioSession Session, StudioHandle Handle)> Open(bool withAd, string? rights = null)
    {
        var api = new Api();
        if (rights is not null) api.Rights = rights;
        var client = new ContentDesignerClient(new HttpClient(api) { BaseAddress = new Uri("http://localhost/") });
        var session = new StudioSession(7, () => client, e => e.Message, (_, _) => ValueTask.CompletedTask);
        session.TakeDesign(new PostDesignDto { PostId = 7, Version = 1, Draft = StudioJson.ToApi(Sample(withAd)) }, clearHistory: true);
        await session.VerifyRightsAsync(TestContext.Current.CancellationToken);
        return (session, session.Handle);
    }

    private const string NoAds = """{ "postId": 7, "canArrange": true, "canPublish": true, "blockPermissions": [] }""";

    [Fact]
    public async Task A_designer_with_ads_place_inserts_moves_and_removes_an_ad_slot()
    {
        var (session, handle) = await Open(withAd: false);

        var inserted = await handle.ApplyLayoutAsync(StudioViews.Mobile, [StudioLayoutOp.Insert("region:side", null, InsertAd())]);
        inserted.Applied.ShouldBeTrue(inserted.Reason);
        DesignEditor.FindPlacement(session.Views!.Mobile, "block:ad-slot-1")!.Block!.Template.ShouldBe("ad-slot");

        (await handle.ApplyLayoutAsync(StudioViews.Mobile, [StudioLayoutOp.Move("block:ad-slot-1", "region:head", 1)])).Applied.ShouldBeTrue();
        (await handle.ApplyLayoutAsync(StudioViews.Mobile, [StudioLayoutOp.Remove("block:ad-slot-1")])).Applied.ShouldBeTrue();
    }

    [Fact]
    public async Task Without_ads_place_an_insert_is_forbidden_with_the_right_named_and_nothing_changes()
    {
        var (session, handle) = await Open(withAd: false, NoAds);
        var before = session.Views;

        var result = await handle.ApplyLayoutAsync(StudioViews.Mobile, [StudioLayoutOp.Insert("region:side", null, InsertAd())]);

        result.Applied.ShouldBeFalse();
        result.Code.ShouldBe(StudioLayoutRefusals.Forbidden);
        result.Reason.ShouldContain("ads.place");
        session.Views.ShouldBeSameAs(before);
    }

    [Fact]
    public async Task Without_ads_place_the_refusal_is_in_arabic_for_an_arabic_studio()
    {
        var (_, handle) = await Open(withAd: false, NoAds);
        using var _ = new Culture("ar");

        var result = await handle.ApplyLayoutAsync(StudioViews.Mobile, [StudioLayoutOp.Insert("region:side", null, InsertAd())]);

        result.Reason.ShouldContain("صلاحية وضع الإعلانات");
    }

    [Theory]
    [InlineData("move")]
    [InlineData("hide")]
    [InlineData("show")]
    [InlineData("span")]
    [InlineData("remove")]
    [InlineData("remove-region")]
    public async Task Without_ads_place_an_existing_ad_slot_and_its_region_cannot_be_touched(string operation)
    {
        var (session, handle) = await Open(withAd: true, NoAds);
        var before = session.Views;
        StudioLayoutOp op = operation switch
        {
            "move" => StudioLayoutOp.Move("block:ad-slot-1", "region:head", 0),
            "hide" => StudioLayoutOp.Hide("block:ad-slot-1"),
            "show" => StudioLayoutOp.Show("block:ad-slot-1"),
            "span" => new StudioLayoutOp(StudioLayoutOps.Span, "block:ad-slot-1", Value: JsonSerializer.SerializeToElement(2)),
            "remove" => StudioLayoutOp.Remove("block:ad-slot-1"),
            _ => StudioLayoutOp.Remove("region:side") // deleting the section must not delete the ads
        };

        var result = await handle.ApplyLayoutAsync(StudioViews.Mobile, [op]);

        result.Applied.ShouldBeFalse();
        result.Code.ShouldBe(StudioLayoutRefusals.Forbidden);
        result.Reason.ShouldContain("ads.place");
        session.Views.ShouldBeSameAs(before);
    }

    [Fact]
    public async Task Without_ads_place_every_other_edit_still_works_even_next_to_an_ad_slot()
    {
        var (session, handle) = await Open(withAd: true, NoAds);

        (await handle.ApplyLayoutAsync(StudioViews.Mobile, [StudioLayoutOp.Hide("prop:headline")])).Applied.ShouldBeTrue();
        (await handle.ApplyLayoutAsync(StudioViews.Mobile, [StudioLayoutOp.Move("content:a", "region:head", 1)])).Applied.ShouldBeTrue();
        // A region's own look and place are not the ads' (the region still holds them).
        (await handle.ApplyLayoutAsync(StudioViews.Mobile, [StudioLayoutOp.Hide("region:side")])).Applied.ShouldBeTrue();
        DesignEditor.FindPlacement(session.Views!.Mobile, "block:ad-slot-1").ShouldNotBeNull();
    }

    [Fact]
    public async Task An_older_server_that_names_no_block_permissions_leaves_the_command_on()
    {
        var (_, handle) = await Open(withAd: false, """{ "postId": 7, "canArrange": true, "canPublish": true }""");

        (await handle.ApplyLayoutAsync(StudioViews.Mobile, [StudioLayoutOp.Insert("region:side", null, InsertAd())])).Applied.ShouldBeTrue();
    }

    [Fact]
    public async Task A_bad_ad_slot_is_refused_as_invalid_not_forbidden()
    {
        var (_, handle) = await Open(withAd: false);
        var bad = JsonSerializer.SerializeToElement(new { template = "ad-slot", data = new { slot = "Top Banner", kind = "top-banner" } });

        var result = await handle.ApplyLayoutAsync(StudioViews.Mobile, [StudioLayoutOp.Insert("region:side", null, bad)]);

        result.Applied.ShouldBeFalse();
        result.Code.ShouldBe(StudioLayoutRefusals.Invalid);
    }

    [Fact]
    public async Task The_canvas_marks_an_ad_slot_with_its_type_and_label_and_the_writer_lock_selects_it()
    {
        var (session, _) = await Open(withAd: true);
        var document = new soft.square.net.ContentDesigner.Rendering.Model.RenderDocument("post.news", "ar", "Front", JsonSerializer.SerializeToElement(new { }), [],
            "rtl", CanonicalUrl: "https://news.example/front");

        var page = RenderMapping.Page(document, RenderMapping.Design(session.Views!), Views.Mobile);
        var node = Find(page.Children).ShouldNotBeNull();

        node.Attributes["data-block-id"].ShouldBe("block:ad-slot-1");
        node.Attributes["data-block-type"].ShouldBe("ad-slot");
        node.Attributes["data-block-label"].ShouldBe(StudioText.BlockLabel("ad-slot"));
        StudioText.BlockLabel("ad-slot").ShouldBe("Ad slot");
        WriterLock.AdSlots.ShouldContain("[data-block-type=\"ad-slot\"]");
        WriterLock.AdSlots.ShouldContain("[data-ad-slot]");
    }

    [Fact]
    public void An_own_desktop_view_draws_its_own_ad_slot_and_the_other_views_do_not()
    {
        var document = new soft.square.net.ContentDesigner.Rendering.Model.RenderDocument("post.news", "ar", "Front", JsonSerializer.SerializeToElement(new { }), [], "rtl", CanonicalUrl: "https://news.example/front");
        var mobile = new DView([new DRegion("main", "Section")], [new DPlacement("prop:headline", "main", 0)]);
        // Desktop forked: its own part (an ad slot) that Mobile does not have, so the tree differs.
        var desktop = new DView([new DRegion("main", "Section")],
            [new DPlacement("prop:headline", "main", 0), new DPlacement("block:ad-slot-1", "main", 1, Block: new DBlock("ad-slot", AdData()))]);
        var design = RenderMapping.Design(new DViews(mobile, DView.Inherit(Views.Mobile), desktop, DView.Inherit(Views.Mobile)));

        Find(RenderMapping.Page(document, design, Views.Desktop).Children).ShouldNotBeNull().Attributes["data-block-id"].ShouldBe("block:ad-slot-1");
        Find(RenderMapping.Page(document, design, Views.Mobile).Children).ShouldBeNull();
    }

    [Fact]
    public void Views_that_share_one_tree_still_draw_the_one_responsive_page()
    {
        var document = new soft.square.net.ContentDesigner.Rendering.Model.RenderDocument("post.news", "ar", "Front", JsonSerializer.SerializeToElement(new { }), [], "rtl", CanonicalUrl: "https://news.example/front");
        var design = RenderMapping.Design(Sample(withAd: true));

        // Tablet and Desktop are Linked: the ad is on every web view's page.
        foreach (var view in new[] { Views.Mobile, Views.Tablet, Views.Desktop })
            Find(RenderMapping.Page(document, design, view).Children).ShouldNotBeNull();
    }

    [Fact]
    public void The_ad_slot_label_is_in_arabic()
    {
        using var _ = new Culture("ar");

        StudioText.BlockLabel("ad-slot").ShouldBe("مساحة إعلان");
    }

    private static soft.square.net.ContentDesigner.Rendering.TemplateNode? Find(IReadOnlyList<soft.square.net.ContentDesigner.Rendering.PageNode> nodes)
    {
        foreach (var node in nodes)
        {
            if (node is soft.square.net.ContentDesigner.Rendering.TemplateNode template) return template;
            if (node is soft.square.net.ContentDesigner.Rendering.RegionNode region && Find(region.Children) is { } inner) return inner;
        }
        return null;
    }

    private sealed class Culture : IDisposable
    {
        private readonly System.Globalization.CultureInfo _was = System.Globalization.CultureInfo.CurrentUICulture;
        public Culture(string name) => System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(name);
        public void Dispose() => System.Globalization.CultureInfo.CurrentUICulture = _was;
    }
}
