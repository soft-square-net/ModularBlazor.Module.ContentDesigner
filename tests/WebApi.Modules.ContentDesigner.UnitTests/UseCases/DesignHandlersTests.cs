using System.Text.Json;
using Ardalis.Specification;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.TemplateAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Templates;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Rendering;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.UseCases;

/// <summary>The design use cases over substituted repositories and APIs.</summary>
public class DesignHandlersTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly IRepository<PostDesign> _designs = Substitute.For<IRepository<PostDesign>>();
    private readonly IReadRepository<PostDesign> _reads = Substitute.For<IReadRepository<PostDesign>>();
    private readonly IReadRepository<DocumentTemplate> _templates = Substitute.For<IReadRepository<DocumentTemplate>>();
    private readonly IContentApi _content = Substitute.For<IContentApi>();
    private readonly IFieldsApi _fields = Bench.Fields();
    private readonly IAccessScopes _access = Substitute.For<IAccessScopes>();
    private readonly TestClock _clock = new();
    private DesignRights Rights => Bench.Rights(_access, _content);

    public DesignHandlersTests()
    {
        _access.UserId.Returns("editor-1");
        Bench.AllowEverything(_access);
        _content.GetPostAsync(7, Arg.Any<CancellationToken>()).Returns(Samples.Post());
        _designs.AddAsync(Arg.Any<PostDesign>(), Arg.Any<CancellationToken>()).Returns(call => call.Arg<PostDesign>());
        _templates.ListAsync(Arg.Any<ISpecification<DocumentTemplate>>(), Arg.Any<CancellationToken>()).Returns([]);
    }

    private void Existing(PostDesign design)
    {
        _designs.FirstOrDefaultAsync(Arg.Any<ISpecification<PostDesign>>(), Arg.Any<CancellationToken>()).Returns(design);
        _reads.FirstOrDefaultAsync(Arg.Any<ISpecification<PostDesign>>(), Arg.Any<CancellationToken>()).Returns(design);
    }

    private static PostDesign Design(DesignViews? views = null) =>
        PostDesign.Create(7, "pub-7", "post.news", 2, views ?? Samples.Design(), null, "editor-1", TestClock.Start);

    [Theory]
    [InlineData("""{"version":1}""")]
    [InlineData("""{"version":1,"views":null}""")]
    [InlineData("""{"version":1,"views":{}}""")]
    [InlineData("""{"version":1,"views":{"mobile":{}}}""")]
    [InlineData("""{"version":1,"views":{"mobile":{"regions":[null]},"tablet":{},"desktop":{},"amp":{}}}""")]
    [InlineData("""{"version":1,"views":{"mobile":{"placements":[null]},"tablet":{},"desktop":{},"amp":{}}}""")]
    public async Task SavingWithoutAllFourViewsIsInvalidAndChangesNothing(string body)
    {
        // As the endpoint reads the request body.
        var request = JsonSerializer.Deserialize<SaveBody>(body, JsonSerializerOptions.Web)!;
        var design = Design();
        Existing(design);

        var result = await new SaveDesignHandler(_designs, _access, Rights, _clock)
            .Handle(new SaveDesignCommand(7, request.Version, request.Views!), Ct);

        result.Status.ShouldBe(ResultStatus.Invalid);
        result.ValidationErrors.ShouldNotBeEmpty();
        design.Version.ShouldBe(0);
        await _designs.DidNotReceive().UpdateAsync(Arg.Any<PostDesign>(), Arg.Any<CancellationToken>());
    }

    private sealed record SaveBody(int Version, DesignViews? Views);

    [Fact]
    public async Task TheOtherRoutesThatTakeViewsRefuseMissingOnesToo()
    {
        Existing(Design());
        var partial = new DesignViews(ViewDesign.Starter, null!, null!, null!);
        var templates = Substitute.For<IRepository<DocumentTemplate>>();

        (await new ArrangeViewHandler(_designs, _access, Rights, _clock).Handle(new ArrangeViewCommand(7, ViewKind.Mobile, 1, null!), Ct))
            .Status.ShouldBe(ResultStatus.Invalid);
        (await new CreateDocumentTemplateHandler(templates, _access, _clock).Handle(new CreateDocumentTemplateCommand("n", null, "post.news", 2, null!), Ct))
            .Status.ShouldBe(ResultStatus.Invalid);
        (await new EditDocumentTemplateHandler(templates, _clock).Handle(new EditDocumentTemplateCommand(1, 1, "n", null, partial), Ct))
            .Status.ShouldBe(ResultStatus.Invalid);
        (await new CheckDesignHandler(_reads, _content, Bench.Workbench()).Handle(new CheckDesignQuery(7, Design: partial), Ct))
            .Status.ShouldBe(ResultStatus.Invalid);
        (await new PreviewDesignHandler(_reads, _content, Bench.Workbench(), Rights).Handle(new PreviewDesignQuery(7, Views: partial), Ct))
            .Status.ShouldBe(ResultStatus.Invalid);
    }

    [Fact]
    public async Task ANewDesignStartsFromTheKindsDefaultTemplate()
    {
        var template = DocumentTemplate.Create("News", null, "post.news", 2, Samples.Design(), "desk", TestClock.Start);
        _templates.ListAsync(Arg.Any<ISpecification<DocumentTemplate>>(), Arg.Any<CancellationToken>()).Returns([template]);

        var result = await new OpenDesignHandler(_designs, _templates, _content, _fields, _access, Rights, _clock).Handle(new OpenDesignCommand(7), Ct);

        result.IsSuccess.ShouldBeTrue();
        result.Value.Draft.Desktop.ShouldMatch(Samples.Design().Desktop);
        result.Value.Kind.ShouldBe("post.news");
        result.Value.CreatedBy.ShouldBe("editor-1");
    }

    [Fact]
    public async Task WithoutADefaultANewDesignIsTheStarterOfItsKind()
    {
        var result = await new OpenDesignHandler(_designs, _templates, _content, _fields, _access, Rights, _clock).Handle(new OpenDesignCommand(7), Ct);
        result.Value.Draft.Mobile.ShouldMatch(ViewDesign.StarterFor([.. Samples.Kind.Values.Select(v => new KindValue(v.Key, v.Required, v.SchemaProperty))]));
        result.Value.Draft.Mobile.AllPlacements.Select(p => p.Part)
            .ShouldBe(["prop:headline", "prop:description", "prop:image", "prop:author", "prop:datePublished", "body"]);
    }

    [Fact]
    public async Task WithoutDynamicFieldsANewDesignIsThePlainStarter()
    {
        var fields = Substitute.For<IFieldsApi>();
        fields.GetFieldVersionAsync(default!, default, default).ReturnsForAnyArgs<FieldVersionInfo?>(_ => throw new ExternalApiException("DynamicFields", 503, "Down."));
        var result = await new OpenDesignHandler(_designs, _templates, _content, fields, _access, Rights, _clock).Handle(new OpenDesignCommand(7), Ct);

        result.IsSuccess.ShouldBeTrue();
        result.Value.Draft.Mobile.ShouldMatch(ViewDesign.Starter);
    }

    [Fact]
    public async Task TheStarterOfANewsPostPassesThePublishChecks()
    {
        // Bug C of the 2026-12-08 browser check: Studio's default canvas for a new post.news placed only the headline and
        // the body, so publishing refused it (description, author and datePublished not placed, no JSON-LD image). The
        // post is of DynamicFields' post.news v2, whose main image is optional, and it has none.
        var fields = Bench.Fields(jsonLd: Bench.JsonLdWithoutImage, kind: Samples.NewsKind);
        var opened = await new OpenDesignHandler(_designs, _templates, _content, fields, _access, Rights, _clock).Handle(new OpenDesignCommand(7), Ct);
        opened.IsSuccess.ShouldBeTrue();
        Existing(PostDesign.Create(7, "pub-7", "post.news", 2, opened.Value.Draft, null, "editor-1", TestClock.Start));
        var workbench = Bench.Workbench(fields);

        var check = await new CheckDesignHandler(_reads, _content, workbench).Handle(new CheckDesignQuery(7), Ct);
        check.Value.Problems.Where(p => p.Severity == ProblemSeverity.Error).ShouldBeEmpty();
        check.Value.Problems.ShouldContain(p => p.Code == DesignWorkbench.Codes.JsonLd && p.Path == "/image" && p.Severity == ProblemSeverity.Warning);

        var published = await new PublishDesignHandler(_designs, _content, workbench, _access, Rights, Bench.Gate(), Bench.Events(), _clock)
            .Handle(new PublishDesignCommand(7, 0), Ct);
        published.IsSuccess.ShouldBeTrue(string.Join("; ", published.Errors));
        published.Value.Published.ShouldNotBeNull();
    }

    [Fact]
    public async Task APostHasOneDesign()
    {
        _designs.AnyAsync(Arg.Any<ISpecification<PostDesign>>(), Arg.Any<CancellationToken>()).Returns(true);
        var result = await new OpenDesignHandler(_designs, _templates, _content, _fields, _access, Rights, _clock).Handle(new OpenDesignCommand(7), Ct);
        result.Status.ShouldBe(ResultStatus.Conflict);
    }

    [Fact]
    public async Task ContentRefusingTheCallerIsForbidden()
    {
        _content.GetPostAsync(7, Arg.Any<CancellationToken>()).Returns<ContentPost?>(_ => throw new ExternalApiException("Content", 403, "No."));
        var result = await new OpenDesignHandler(_designs, _templates, _content, _fields, _access, Rights, _clock).Handle(new OpenDesignCommand(7), Ct);
        result.Status.ShouldBe(ResultStatus.Forbidden);
    }

    [Fact]
    public async Task AStaleVersionIsAConflict()
    {
        Existing(Design());
        var result = await new SaveDesignHandler(_designs, _access, Rights, _clock).Handle(new SaveDesignCommand(7, 5, Samples.Design()), Ct);
        result.Status.ShouldBe(ResultStatus.Conflict);
        await _designs.DidNotReceiveWithAnyArgs().UpdateAsync(default!, Ct);
    }

    [Fact]
    public async Task PublishingPinsTheContentsRevisions()
    {
        Existing(Design());
        var result = await new PublishDesignHandler(_designs, _content, Bench.Workbench(), _access, Rights, Bench.Gate(), Bench.Events(), _clock).Handle(new PublishDesignCommand(7, 0), Ct);

        result.IsSuccess.ShouldBeTrue(string.Join("; ", result.Errors));
        result.Value.Published.ShouldNotBeNull();
        result.Value.Published.Pins[Samples.Paragraph].ShouldBe(2);
        await _designs.Received(1).UpdateAsync(Arg.Any<PostDesign>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ADesignWithErrorsIsNotPublished()
    {
        // The starter design is fine, but DynamicFields finds the post's document invalid.
        Existing(Design(DesignViews.Starter));
        var workbench = Bench.Workbench(Bench.Fields(issues: [new("/content/headline", "The headline is required.")]));
        var result = await new PublishDesignHandler(_designs, _content, workbench, _access, Rights, Bench.Gate(), Bench.Events(), _clock).Handle(new PublishDesignCommand(7, 0), Ct);

        result.Status.ShouldBe(ResultStatus.Conflict);
        result.Errors.ShouldContain("The headline is required.");
        await _designs.DidNotReceiveWithAnyArgs().UpdateAsync(default!, Ct);
    }

    [Fact]
    public async Task JsonLdMissingAnEssentialIsAnError()
    {
        Existing(Design());
        var workbench = Bench.Workbench(Bench.Fields(jsonLd: """{"@type":"NewsArticle","headline":"x","image":"y","author":"z"}"""));
        var result = await new CheckDesignHandler(_reads, _content, workbench).Handle(new CheckDesignQuery(7), Ct);

        result.IsSuccess.ShouldBeTrue();
        result.Value.Problems.ShouldContain(p => p.Code == DesignWorkbench.Codes.JsonLd && p.Path == "/datePublished" && p.Severity == ProblemSeverity.Error);
    }

    [Fact]
    public async Task JsonLdWithoutAnImageOnlyWarns()
    {
        Existing(Design());
        var workbench = Bench.Workbench(Bench.Fields(jsonLd: Bench.JsonLdWithoutImage));
        var result = await new CheckDesignHandler(_reads, _content, workbench).Handle(new CheckDesignQuery(7), Ct);

        result.Value.Problems.ShouldContain(p => p.Code == DesignWorkbench.Codes.JsonLd && p.Path == "/image" && p.Severity == ProblemSeverity.Warning);
        result.Value.Problems.ShouldNotContain(p => p.Code == DesignWorkbench.Codes.JsonLd && p.Severity == ProblemSeverity.Error);
    }

    [Fact]
    public async Task APreviewOfUnsavedViewsIsChecked()
    {
        Existing(Design());
        var broken = Samples.Design() with { Mobile = new ViewDesign([new("a", RegionKind.Section)], [new("items", "missing")]) };
        // A malformed design is a DomainException, which the module's endpoint filter answers with 409.
        await Should.ThrowAsync<DomainException>(async () =>
            await new PreviewDesignHandler(_reads, _content, Bench.Workbench(), Rights).Handle(new PreviewDesignQuery(7, Views: broken), Ct));
    }

    public class Rendering
    {
        private readonly IReadRepository<PostDesign> _designs = Substitute.For<IReadRepository<PostDesign>>();
        private readonly IContentApi _content = Substitute.For<IContentApi>();
        private IFieldsApi _fields = Bench.Fields();
        private readonly MemoryCache _cache = new(new MemoryCacheOptions());
        private readonly ITenantContext _tenant = Substitute.For<ITenantContext>();
        private DateTimeOffset _publishedAt = TestClock.Start;

        public Rendering()
        {
            var design = Design();
            var post = Samples.Post();
            design.Publish(post.Contents.ToDictionary(c => c.ContentId, c => c.Revision), post.Contents.ToDictionary(c => c.ContentId, c => c.NodeId),
                "desk", TestClock.Start);
            _designs.FirstOrDefaultAsync(Arg.Any<ISpecification<PostDesign>>(), Arg.Any<CancellationToken>()).Returns(design);
            _content.GetPublishedAsync("pub-7", Arg.Any<string?>(), Arg.Any<CancellationToken>())
                .Returns(_ => new PublishedPost(7, "pub-7", "/news/final-day", "Final day at the venue", _publishedAt, "post.news", 2, Samples.Document, ["en"]));
            _tenant.TenantId.Returns("acme");
        }

        private RenderPublishedHandler Handler() =>
            new(_designs, _content, Bench.Workbench(_fields), _cache, _tenant, Options.Create(Bench.Options));

        [Fact]
        public async Task ThePublishedPageRendersTheDesignedContents()
        {
            var result = await Handler().Handle(new RenderPublishedQuery("pub-7"), Ct);
            result.IsSuccess.ShouldBeTrue();
            result.Value.Html.ShouldContain("data-mb-block=\"block.image\"");
            result.Value.Html.ShouldContain("<h1 data-mb-prop=\"headline\">Final day at the venue</h1>");
        }

        [Theory]
        [InlineData("\"headline\": \"اليوم الأخير\"", "اليوم الأخير")]
        [InlineData("\"headline\": \" \"", "Final day at the venue")]
        [InlineData("\"kicker\": \"x\"", "Final day at the venue")]
        public async Task ThePageTitleIsInTheLanguageOfThePage(string headline, string expected)
        {
            // As Content serves a translation: translated values in the document, the post's title in its own language.
            var translated = JsonDocument.Parse(Samples.Document.GetRawText()
                .Replace("\"headline\": \"Final day at the venue\"", headline)).RootElement.Clone();
            _content.GetPublishedAsync("pub-7", Arg.Any<string?>(), Arg.Any<CancellationToken>())
                .Returns(_ => new PublishedPost(7, "pub-7", "/news/final-day", "Final day at the venue", TestClock.Start, "post.news", 2, translated, ["en", "ar"]));

            var result = await Handler().Handle(new RenderPublishedQuery("pub-7", Culture: "ar"), Ct);

            System.Net.WebUtility.HtmlDecode(result.Value.Html).ShouldContain($"<title>{expected}</title>");
        }

        [Fact]
        public async Task ANewAddressOrTitleShowsWithoutWaitingForTheCache()
        {
            var post = new PublishedPost(7, "pub-7", Samples.Permalink, "Final day at the venue", TestClock.Start, "post.news", 2, Samples.Document, ["en"],
                CanonicalPath: Samples.SitePath);
            _content.GetPublishedAsync("pub-7", Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(_ => post);
            (await Handler().Handle(new RenderPublishedQuery("pub-7"), Ct)).Value.Html.ShouldContain("https://news.example/news/final-day");

            post = post with { CanonicalPath = "/news/the-final" }; // a new slug, publishedAt as before
            (await Handler().Handle(new RenderPublishedQuery("pub-7"), Ct)).Value.Html.ShouldContain("https://news.example/amp/pub-7/the-final");

            post = post with { Title = "The last day" };
            (await Handler().Handle(new RenderPublishedQuery("pub-7"), Ct)).Value.Html.ShouldContain("The last day");
        }

        [Fact]
        public async Task APageIsCachedUntilThePostIsPublishedAgain()
        {
            await Handler().Handle(new RenderPublishedQuery("pub-7"), Ct);
            await Handler().Handle(new RenderPublishedQuery("pub-7"), Ct);
            await _fields.ReceivedWithAnyArgs(1).BuildJsonLdAsync(default!, default, default, default, default, Ct);

            _publishedAt = _publishedAt.AddMinutes(5);
            await Handler().Handle(new RenderPublishedQuery("pub-7"), Ct);
            await _fields.ReceivedWithAnyArgs(2).BuildJsonLdAsync(default!, default, default, default, default, Ct);
        }

        [Fact]
        public async Task TheAmpPageIsCachedApart()
        {
            var web = await Handler().Handle(new RenderPublishedQuery("pub-7"), Ct);
            var amp = await Handler().Handle(new RenderPublishedQuery("pub-7", Amp: true), Ct);
            amp.Value.Html.ShouldStartWith("<!doctype html><html amp ");
            web.Value.Html.ShouldNotBe(amp.Value.Html);
        }

        [Fact]
        public async Task AnUnpublishedDesignIsNotFound()
        {
            _designs.FirstOrDefaultAsync(Arg.Any<ISpecification<PostDesign>>(), Arg.Any<CancellationToken>()).Returns(Design());
            (await Handler().Handle(new RenderPublishedQuery("pub-7"), Ct)).Status.ShouldBe(ResultStatus.NotFound);
        }

        [Fact]
        public async Task WithoutDynamicFieldsThePageStillRenders()
        {
            _fields = Substitute.For<IFieldsApi>();
            _fields.GetFieldVersionAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
                .Returns<FieldVersionInfo?>(_ => throw new ExternalApiException("DynamicFields", 401, "Sign in."));
            var result = await Handler().Handle(new RenderPublishedQuery("pub-7"), Ct);
            result.IsSuccess.ShouldBeTrue();
            result.Value.Html.ShouldNotContain("application/ld+json");
            result.Value.Html.ShouldContain("The morning");
        }
    }
}
