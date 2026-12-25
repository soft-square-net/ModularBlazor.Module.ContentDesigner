using Ardalis.Specification;
using Mediator;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using soft.square.net.ContentDesigner.Rendering;
using RenderSettings = soft.square.net.ContentDesigner.Rendering.Model.RenderSettings;
using Texts = soft.square.net.WebApi.Modules.ContentDesigner.Core.Texts;
using soft.square.net.DynamicFields.Rendering;
using soft.square.net.DynamicFields.Rendering.Model;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.TemplateAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Rendering;
using soft.square.net.WebApi.Modules.ContentDesigner.Web.Rendering;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.Rendering;

/// <summary>
/// Independent views, phase V2: one page per distinct web arrangement, the responsive page while the web views share one
/// tree (the same bytes as before), the same head on every page, node overrides on the published page, and the checks
/// of each page.
/// </summary>
public class IndependentViewsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The sample with a Desktop view of its own whose tree differs: the author moves into the body row.</summary>
    internal static DesignViews OwnDesktop()
    {
        var views = ViewsMigration.Migrate(Samples.Design());
        var desktop = views.Desktop with
        {
            Placements = [.. views.Desktop.AllPlacements.Select(p => p.Part == "prop:author" ? p with { RegionId = "body", Order = 9 } : p)]
        };
        return views with { Desktop = desktop };
    }

    private static string HeadOf(string html) => html[..(html.IndexOf("</head>", StringComparison.Ordinal) + "</head>".Length)];

    [Fact]
    public async Task A_design_whose_web_views_share_one_tree_renders_the_same_responsive_page_for_every_view()
    {
        // Tablet Linked to Mobile, Desktop with its own copy of the same tree (other order, span and tokens): one page.
        var views = ViewsMigration.Migrate(Samples.Design());
        // Without author links, which are newer than the golden file.
        var workbench = Bench.Workbench(options: new ContentDesignerOptions { SiteBaseUrl = Bench.Options.SiteBaseUrl, Studio = Bench.Options.Studio, AuthorUrlTemplate = "" });
        (await workbench.OutputsAsync(views, Ct)).ShouldBe([DesignOutputs.Responsive]);

        var none = (await workbench.RenderDraftAsync(views, Samples.Post(), amp: false, null, Ct)).Html;
        // Byte for byte the page the design rendered before V2 (its golden file was written by the renderer on main).
        DesignedBodyTests.Golden("views-responsive.web", none);
        foreach (var view in DesignOutputs.WebViews)
            (await workbench.RenderDraftAsync(views, Samples.Post(), amp: false, null, Ct, view)).Html.ShouldBe(none);
    }

    [Fact]
    public async Task A_design_with_every_web_view_linked_is_one_responsive_page()
    {
        var views = DesignViews.Starter;
        (await Bench.Workbench().OutputsAsync(views, Ct)).ShouldBe([DesignOutputs.Responsive]);
        var renderer = Bench.Renderer();
        var design = await Bench.Workbench().RenderDesignAsync(views, Ct);
        var document = Bench.Workbench().Document(Samples.Post(), new PostFields(null, new Dictionary<string, FieldVersionInfo>()), "ar", "{\"@type\":\"NewsArticle\"}");
        var canonical = (await renderer.CanonicalAsync(document, design, new RenderSettings())).Html;
        (await renderer.RenderViewAsync(document, design, null, new RenderSettings())).Html.ShouldBe(canonical);
        (await renderer.RenderViewAsync(document, design, "desktop", new RenderSettings())).Html.ShouldBe(canonical);
    }

    [Fact]
    public async Task An_own_desktop_view_renders_its_own_page_with_the_same_head()
    {
        var views = OwnDesktop();
        var workbench = Bench.Workbench();
        (await workbench.OutputsAsync(views, Ct)).ShouldBe([DesignOutputs.Mobile, DesignOutputs.Desktop]);

        var mobile = (await workbench.RenderDraftAsync(views, Samples.Post(), amp: false, null, Ct, "mobile")).Html;
        var tablet = (await workbench.RenderDraftAsync(views, Samples.Post(), amp: false, null, Ct, "tablet")).Html;
        var desktop = (await workbench.RenderDraftAsync(views, Samples.Post(), amp: false, null, Ct, "desktop")).Html;
        var none = (await workbench.RenderDraftAsync(views, Samples.Post(), amp: false, null, Ct)).Html;

        desktop.ShouldNotBe(mobile);
        tablet.ShouldBe(mobile); // Tablet is Linked to Mobile
        none.ShouldBe(mobile); // no view: Mobile, the base
        // The same head, JSON-LD and canonical on every page; only the body differs.
        HeadOf(desktop).ShouldBe(HeadOf(mobile));
        HeadOf(mobile).ShouldContain("<script type=\"application/ld+json\">");
        HeadOf(mobile).ShouldContain("rel=\"canonical\"");
        // The desktop page shows the author in the body row; the mobile page in the head row.
        var desktopBody = desktop[desktop.IndexOf("data-mb-region-id=\"body\"", StringComparison.Ordinal)..];
        desktopBody.ShouldContain("data-mb-prop=\"author\"");
        var mobileBody = mobile[mobile.IndexOf("data-mb-region-id=\"body\"", StringComparison.Ordinal)..];
        mobileBody.ShouldNotContain("data-mb-prop=\"author\"");
        // A page of one view has no breakpoint attributes of the others.
        desktop.ShouldNotContain("data-mb-order-md");
    }

    [Fact]
    public async Task The_published_page_keeps_the_design_head_for_each_view()
    {
        var views = OwnDesktop();
        var post = new PublishedPost(7, "pub-7", Samples.Permalink, "Final day at the venue", TestClock.Start, "post.news", 2, Samples.Document, ["en"],
            CanonicalPath: Samples.SitePath);
        var design = PostDesign.Create(7, "pub-7", "post.news", 2, views, null, "editor-1", TestClock.Start);
        var sample = Samples.Post();
        design.Publish(sample.Contents.ToDictionary(c => c.ContentId, c => c.Revision), sample.Contents.ToDictionary(c => c.ContentId, c => c.NodeId),
            "desk", TestClock.Start);
        var workbench = Bench.Workbench();
        var mobile = (await workbench.RenderPublishedAsync(design.Published!, post, false, "en", Ct, new Dictionary<string, soft.square.net.ContentDesigner.Rendering.Model.RenderPostList>(), "mobile")).Html;
        var desktop = (await workbench.RenderPublishedAsync(design.Published!, post, false, "en", Ct, new Dictionary<string, soft.square.net.ContentDesigner.Rendering.Model.RenderPostList>(), "desktop")).Html;
        desktop.ShouldNotBe(mobile);
        HeadOf(desktop).ShouldBe(HeadOf(mobile));
        HeadOf(mobile).ShouldContain("application/ld+json");
        HeadOf(mobile).ShouldContain("https://news.example/news/final-day");
    }

    [Fact]
    public void A_view_with_the_same_arrangement_shares_its_page()
    {
        var mobile = new soft.square.net.ContentDesigner.Rendering.Model.RenderView(
            [new("a", "Section")], [new("prop:headline", "a")]);
        var other = new soft.square.net.ContentDesigner.Rendering.Model.RenderView(
            [new("b", "Section")], [new("prop:headline", "b")]);
        var design = new soft.square.net.ContentDesigner.Rendering.Model.RenderDesign(mobile, other, other, mobile);
        DesignOutputs.Of(design).ShouldBe([DesignOutputs.Mobile, DesignOutputs.Tablet]);
        DesignOutputs.OutputOf(design, "desktop").ShouldBe(DesignOutputs.Tablet);
        DesignOutputs.Header(DesignOutputs.Of(design)).ShouldBe("mobile,tablet");
    }

    // ---- RenderPlacement.Nodes: node overrides reach the published page ----

    private sealed class Displays(ResolvedDisplay? image) : IDisplaysApi
    {
        public List<DisplayRef> Asked { get; } = [];
        public Task<int?> VersionAsync(string field, string key, CancellationToken ct) => Task.FromResult<int?>(null);
        public Task SaveDraftAsync(string field, string key, int version, DisplayDraftSpec draft, CancellationToken ct) => Task.CompletedTask;
        public Task<IReadOnlyList<DisplayInfo>> ListAsync(string field, CancellationToken ct) => Task.FromResult<IReadOnlyList<DisplayInfo>>([]);
        public Task<DisplayExportAnswer> ExportAsync(IReadOnlyList<DisplayName> displays, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<DisplayImportAnswer>> ImportAsync(JsonElement bundle, bool dryRun, IReadOnlyList<DisplayName> replace,
            IReadOnlyList<DisplayVersion> expected, CancellationToken ct) => throw new NotSupportedException();
        public Task DeleteAsync(string field, string key, int version, CancellationToken ct) => Task.CompletedTask;

        public Task<IReadOnlyDictionary<DisplayRef, ResolvedDisplay?>> ResolveAsync(IReadOnlyCollection<DisplayRef> displays, CancellationToken ct)
        {
            Asked.AddRange(displays);
            return Task.FromResult<IReadOnlyDictionary<DisplayRef, ResolvedDisplay?>>(
                displays.ToDictionary(d => d, d => d.Field == "block.image" ? image : null));
        }
    }

    /// <summary>block.image's display: a figure with the image, the caption (node "cap") and the credit (node "cr").</summary>
    private static ResolvedDisplay ImageDisplay() => new("default", 1, null, null, new DisplayTrees(new DisplayNode
    {
        Kind = NodeKinds.Stack, Id = "root", Nodes =
        [
            new DisplayNode { Kind = NodeKinds.Value, Id = "img", Property = "image", As = "image" },
            new DisplayNode { Kind = NodeKinds.Value, Id = "cap", Property = "caption", As = "text" },
            new DisplayNode { Kind = NodeKinds.Value, Id = "cr", Property = "credit", As = "text" }
        ]
    }));

    private static DesignWorkbench Workbench(IDisplaysApi displays)
    {
        var templates = Substitute.For<IReadRepository<BlockTemplate>>();
        templates.ListAsync(Arg.Any<ISpecification<BlockTemplate>>(), Arg.Any<CancellationToken>()).Returns([]);
        return new DesignWorkbench(Bench.Fields(), templates, Options.Create(Bench.Options), Bench.Renderer(), Bench.Tenant(), Bench.Terms(), displays: displays);
    }

    /// <summary>The sample with node overrides on the image: Mobile tones the caption, Desktop also hides the credit.</summary>
    private static DesignViews WithNodeOverrides()
    {
        var views = ViewsMigration.Migrate(Samples.Design());
        Placement Override(Placement p, params NodeOverride[] nodes) => p.Part == "content:" + Samples.Image ? p with { Nodes = nodes } : p;
        return views with
        {
            Mobile = views.Mobile with { Placements = [.. views.Mobile.AllPlacements.Select(p => Override(p, new NodeOverride("cap", Samples.Tokens(("tone", "accent")))))] },
            Desktop = views.Desktop with
            {
                Placements = [.. views.Desktop.AllPlacements.Select(p => Override(p,
                    new NodeOverride("cap", Samples.Tokens(("tone", "accent"))), new NodeOverride("cr", Hidden: true)))]
            }
        };
    }

    [Fact]
    public async Task Node_overrides_reach_the_published_page()
    {
        var displays = new Displays(ImageDisplay());
        var html = (await Workbench(displays).RenderDraftAsync(WithNodeOverrides(), Samples.Post(), amp: false, "en", Ct)).Html;

        // The caption is toned in every view; the credit is hidden from the desktop breakpoint on (the responsive page).
        html.ShouldContain("<span data-mb-tone=\"accent\">The main stage</span>");
        html.ShouldContain("<small data-mb-hidden-lg=\"true\">Photo: Ali</small>");
        // The image's field was asked for the display its placement shows through (none named: default).
        displays.Asked.ShouldContain(new DisplayRef("block.image", 1, "default"));
    }

    [Fact]
    public async Task Node_overrides_reach_the_amp_page_and_a_view_of_its_own()
    {
        var views = WithNodeOverrides();
        views = views with
        {
            Desktop = views.Desktop with { Placements = [.. views.Desktop.AllPlacements.Select(p => p.Part == "prop:author" ? p with { RegionId = "body" } : p)] },
            Amp = views.Desktop with { Placements = [.. views.Desktop.AllPlacements] }
        };
        var workbench = Workbench(new Displays(ImageDisplay()));
        var desktop = (await workbench.RenderDraftAsync(views, Samples.Post(), amp: false, "en", Ct, "desktop")).Html;
        var mobile = (await workbench.RenderDraftAsync(views, Samples.Post(), amp: false, "en", Ct, "mobile")).Html;
        var amp = (await workbench.RenderDraftAsync(views, Samples.Post(), amp: true, "en", Ct)).Html;

        // A page of its own: hidden in the view everywhere, so the credit is left out.
        desktop.ShouldContain("<span data-mb-tone=\"accent\">The main stage</span>");
        desktop.ShouldNotContain("Photo: Ali");
        mobile.ShouldContain("<small>Photo: Ali</small>");
        amp.ShouldContain("data-mb-tone=\"accent\"");
        amp.ShouldNotContain("Photo: Ali");
    }

    [Fact]
    public async Task Without_a_display_a_node_is_found_in_the_starter_layout_and_otherwise_left_out()
    {
        // DynamicFields gives no display and no field: the override names no value, and the page is as without it.
        var plain = (await Bench.Workbench().RenderDraftAsync(ViewsMigration.Migrate(Samples.Design()), Samples.Post(), amp: false, "en", Ct)).Html;
        var html = (await Workbench(new Displays(null)).RenderDraftAsync(WithNodeOverrides(), Samples.Post(), amp: false, "en", Ct)).Html;
        html.ShouldBe(plain);
    }

    [Fact]
    public void A_heading_takes_the_override_of_the_value_it_is()
    {
        var map = new soft.square.net.ContentDesigner.Rendering.Model.RenderView([new("a", "Section")],
            [new("content:h", "a", Nodes: [new("t", "text", Samples.Tokens(("tone", "accent")))])]);
        var document = new soft.square.net.ContentDesigner.Rendering.Model.RenderDocument("post.news", "ar", "عنوان", default,
            [new("h", "n-h", "block.heading", 1, JsonDocument.Parse("""{"text":"الصباح"}""").RootElement.Clone(), JsonDocument.Parse("""{"level":"h2"}""").RootElement.Clone())],
            "rtl");
        var html = Bench.Renderer().RenderBodyAsync(ResponsiveMerge.Single(document, map), new RenderSettings()).GetAwaiter().GetResult();
        html.ShouldContain("data-mb-tone=\"accent\"");
        System.Net.WebUtility.HtmlDecode(html).ShouldContain("الصباح</h2>");
    }

    // ---- Publish: every distinct page is checked, and its problems name the view ----

    [Fact]
    public async Task Each_page_is_checked_and_a_problem_names_its_view()
    {
        var workbench = Bench.Workbench();
        var post = Samples.Post();
        var document = workbench.Document(post, new PostFields(null, new Dictionary<string, FieldVersionInfo>()), "en", jsonLd: null);

        // DynamicFields built JSON-LD but the pages carry none: each distinct page is a problem of its view.
        var own = await workbench.OutputProblemsAsync(OwnDesktop(), document, expectJsonLd: true, null, Ct);
        own.Select(p => p.View).ShouldBe([ViewKind.Mobile, ViewKind.Desktop], ignoreOrder: true);
        own.ShouldAllBe(p => p.Code == DesignWorkbench.Codes.JsonLd && p.Severity == ProblemSeverity.Error);
        own.Single(p => p.View == ViewKind.Desktop).Path.ShouldBe("/desktop");

        // Asking for the tablet view checks the page it is served: Mobile's.
        (await workbench.OutputProblemsAsync(OwnDesktop(), document, true, [ViewKind.Tablet], Ct)).ShouldHaveSingleItem().View.ShouldBe(ViewKind.Mobile);
        // The responsive page is one page of no single view.
        (await workbench.OutputProblemsAsync(ViewsMigration.Migrate(Samples.Design()), document, true, null, Ct)).ShouldHaveSingleItem().View.ShouldBeNull();
        // With the JSON-LD in every head there is nothing to say.
        var withJsonLd = document with { JsonLd = "{\"@type\":\"NewsArticle\"}" };
        (await workbench.OutputProblemsAsync(OwnDesktop(), withJsonLd, true, null, Ct)).ShouldBeEmpty();
    }

    [Fact]
    public async Task The_full_check_renders_each_page_and_passes_an_own_desktop_view()
    {
        var problems = await Bench.Workbench().CheckAsync(OwnDesktop(), 2, Samples.Post(), null, "en", Ct);
        problems.ShouldNotContain(p => p.Code == DesignRules.Codes.Reparented);
        problems.ShouldNotContain(p => p.Code == DesignWorkbench.Codes.JsonLd && p.Severity == ProblemSeverity.Error);
        problems.ShouldNotContain(p => p.Code == DesignWorkbench.OutputCode);
    }

    [Fact]
    public void The_new_texts_are_in_arabic()
    {
        using (new CultureScope("ar"))
        {
            Texts.T("The {0} page has no JSON-LD in its head; every page of the post needs the same JSON-LD.", Texts.T("desktop"))
                .ShouldBe("صفحة سطح المكتب ليس في رأسها JSON-LD، وكل صفحات المنشور تحتاج إلى JSON-LD نفسه.");
        }
    }

    private sealed class CultureScope : IDisposable
    {
        private readonly System.Globalization.CultureInfo _ui = System.Globalization.CultureInfo.CurrentUICulture;
        public CultureScope(string culture) => System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(culture);
        public void Dispose() => System.Globalization.CultureInfo.CurrentUICulture = _ui;
    }

    // ---- The render route: ?view= and X-Design-Outputs ----

    public class Route
    {
        private readonly IReadRepository<PostDesign> _designs = Substitute.For<IReadRepository<PostDesign>>();
        private readonly IContentApi _content = Substitute.For<IContentApi>();
        private readonly MemoryCache _cache = new(new MemoryCacheOptions());
        private readonly ITenantContext _tenant = Substitute.For<ITenantContext>();

        private void Published(DesignViews views)
        {
            var design = PostDesign.Create(7, "pub-7", "post.news", 2, views, null, "editor-1", TestClock.Start);
            var post = Samples.Post();
            design.Publish(post.Contents.ToDictionary(c => c.ContentId, c => c.Revision), post.Contents.ToDictionary(c => c.ContentId, c => c.NodeId),
                "desk", TestClock.Start);
            _designs.FirstOrDefaultAsync(Arg.Any<ISpecification<PostDesign>>(), Arg.Any<CancellationToken>()).Returns(design);
            _content.GetPublishedAsync("pub-7", Arg.Any<string?>(), Arg.Any<CancellationToken>())
                .Returns(_ => new PublishedPost(7, "pub-7", "/news/final-day", "Final day at the venue", TestClock.Start, "post.news", 2, Samples.Document, ["en"]));
            _tenant.TenantId.Returns("acme");
        }

        private RenderPublishedHandler Handler() => new(_designs, _content, Bench.Workbench(), _cache, _tenant, Options.Create(Bench.Options));

        private async Task<(string Html, string? Outputs, int Status)> Get(string? view, bool amp = false)
        {
            var sender = Substitute.For<ISender>();
            sender.Send(Arg.Any<IQuery<Result<RenderedHtml>>>(), Arg.Any<CancellationToken>())
                .Returns(call => Handler().Handle((RenderPublishedQuery)call[0], Ct));
            var http = new DefaultHttpContext();
            var result = await RenderPage.HandleAsync("pub-7", null, amp, view, http, sender, Ct);
            return result.Result switch
            {
                Microsoft.AspNetCore.Http.HttpResults.ContentHttpResult content => (content.ResponseContent ?? "", http.Response.Headers[RenderPage.OutputsHeader].ToString(), 200),
                Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult problem => ("", null, problem.StatusCode),
                _ => throw new InvalidOperationException()
            };
        }

        [Fact]
        public async Task A_responsive_design_says_so_and_serves_one_page()
        {
            Published(ViewsMigration.Migrate(Samples.Design()));
            var none = await Get(null);
            none.Outputs.ShouldBe("responsive");
            (await Get("desktop")).Html.ShouldBe(none.Html);
            (await Get(null, amp: true)).Outputs.ShouldBe("responsive");
        }

        [Fact]
        public async Task An_own_desktop_view_lists_its_pages_and_serves_each()
        {
            Published(OwnDesktop());
            var none = await Get(null);
            none.Outputs.ShouldBe("mobile,desktop");
            (await Get("mobile")).Html.ShouldBe(none.Html);
            (await Get("TABLET")).Html.ShouldBe(none.Html);
            (await Get("desktop")).Html.ShouldNotBe(none.Html);
            (await Get("desktop")).Html.ShouldNotBe(none.Html); // and from the cache, per view
        }

        [Fact]
        public async Task An_unknown_view_is_a_bad_request()
        {
            Published(OwnDesktop());
            (await Get("amp")).Status.ShouldBe(StatusCodes.Status400BadRequest);
            (await Get("watch")).Status.ShouldBe(StatusCodes.Status400BadRequest);
        }
    }
}
