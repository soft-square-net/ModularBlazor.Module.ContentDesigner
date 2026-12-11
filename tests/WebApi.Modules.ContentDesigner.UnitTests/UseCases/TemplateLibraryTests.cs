using System.Text.Json;
using Ardalis.Specification;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.TemplateAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Templates;
using soft.square.net.WebApi.Modules.ContentDesigner.Web;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.UseCases;

/// <summary>
/// Template library L2: a template's library texts and tags, the dry run of applying a template (the same change as the
/// apply, nothing saved), and who may do what.
/// </summary>
public sealed class TemplateLibraryTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly IRepository<PostDesign> _designs = Substitute.For<IRepository<PostDesign>>();
    private readonly IReadRepository<PostDesign> _reads = Substitute.For<IReadRepository<PostDesign>>();
    private readonly IReadRepository<DocumentTemplate> _templates = Substitute.For<IReadRepository<DocumentTemplate>>();
    private readonly IContentApi _content = Substitute.For<IContentApi>();
    private readonly IDisplaysApi _displays = Substitute.For<IDisplaysApi>();
    private readonly IAccessScopes _access = Substitute.For<IAccessScopes>();
    private readonly TestClock _clock = new();

    private static readonly string ImagePart = "content:" + Samples.Image;

    public TemplateLibraryTests()
    {
        _access.UserId.Returns("editor-1");
        Bench.AllowEverything(_access);
        _content.GetPostAsync(7, Arg.Any<CancellationToken>()).Returns(Samples.Post());
        _displays.ListAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns([]);
        _displays.ListAsync("block.image", Arg.Any<CancellationToken>()).Returns(
        [
            new DisplayInfo("default", new Dictionary<string, string> { ["ar"] = "افتراضي", ["en"] = "Default" }, true),
            new DisplayInfo("side-by-side", new Dictionary<string, string> { ["ar"] = "جنبًا إلى جنب", ["en"] = "Side by side" }, true)
        ]);
    }

    /// <summary>The post's design: the image placed in the body through its "side-by-side" display on every view.</summary>
    private PostDesign Existing()
    {
        var views = Samples.Design();
        static ViewDesign WithDisplay(ViewDesign view) => view.InheritsFrom is not null ? view
            : view with { Placements = [.. view.AllPlacements.Select(p => p.Part == ImagePart ? p with { Display = "side-by-side" } : p)] };
        views = new DesignViews(WithDisplay(views.Mobile), views.Tablet, WithDisplay(views.Desktop), views.Amp);
        var design = PostDesign.Create(7, "pub-7", "post.news", 2, views, null, "editor-1", TestClock.Start);
        _designs.FirstOrDefaultAsync(Arg.Any<ISpecification<PostDesign>>(), Arg.Any<CancellationToken>()).Returns(design);
        _reads.FirstOrDefaultAsync(Arg.Any<ISpecification<PostDesign>>(), Arg.Any<CancellationToken>()).Returns(design);
        return design;
    }

    /// <summary>A template of the kind: the starter (no content placed: the post's contents fall into the body).</summary>
    private DocumentTemplate Template(string kind = "post.news")
    {
        var template = DocumentTemplate.Create("Long read", "A quiet page", kind, 2, DesignViews.Starter, "desk", TestClock.Start);
        template.Describe("قراءة طويلة", "صفحة هادئة", ["Long Read", "تحقيق"], null, TestClock.Start);
        _templates.FirstOrDefaultAsync(Arg.Any<ISpecification<DocumentTemplate>>(), Arg.Any<CancellationToken>()).Returns(template);
        return template;
    }

    private PreviewTemplateHandler Preview(IAccessScopes? access = null) =>
        new(_reads, _templates, access ?? _access, Bench.Rights(access ?? _access, _content), _displays);

    private ApplyTemplateHandler Apply(IAccessScopes? access = null) =>
        new(_designs, _templates, access ?? _access, Bench.Rights(access ?? _access, _content), _clock);

    private static string Json(DesignViews views) => JsonSerializer.Serialize(views, JsonSerializerOptions.Web);

    [Fact]
    public async Task TheDryRunAnswersWhatTheApplySavesAndSavesNothing()
    {
        var design = Existing();
        var template = Template();
        var before = Json(design.Draft);

        var dry = await Preview().Handle(new PreviewTemplateQuery(7, design.Version, template.Id), Ct);

        dry.IsSuccess.ShouldBeTrue(string.Join(" ", dry.Errors));
        Json(design.Draft).ShouldBe(before); // nothing changed on the aggregate
        dry.Value.Version.ShouldBe(design.Version); // the version to apply with
        dry.Value.Preview.ShouldNotBeNull();

        var applied = await Apply().Handle(new ApplyTemplateCommand(7, design.Version, template.Id), Ct);

        applied.IsSuccess.ShouldBeTrue(string.Join(" ", applied.Errors));
        Json(dry.Value.Draft).ShouldBe(Json(applied.Value.Draft));
        dry.Value.BasedOnTemplateId.ShouldBe(applied.Value.BasedOnTemplateId);
        applied.Value.Preview.ShouldBeNull();
        await _designs.Received(1).UpdateAsync(design, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TheDryRunListsTheViewsThatChangeAndTheDisplayEachContentGets()
    {
        var design = Existing();
        var template = Template();

        var preview = (await Preview().Handle(new PreviewTemplateQuery(7, design.Version, template.Id), Ct)).Value.Preview!;

        preview.TemplateId.ShouldBe(template.Id);
        preview.TemplateTitles["ar"].ShouldBe("قراءة طويلة");
        preview.Views.Select(v => v.View).ShouldBe(["mobile", "tablet", "desktop", "amp"]);
        preview.Views.ShouldAllBe(v => v.Applied);
        var mobile = preview.Views[0];
        mobile.Changed.ShouldBeTrue();
        mobile.Changes.ShouldBeGreaterThan(0);
        // Desktop had a design of its own; the starter makes it inherit Mobile.
        var desktop = preview.Views[2];
        desktop.InheritsFromBefore.ShouldBeNull();
        desktop.InheritsFrom.ShouldBe("mobile");
        desktop.Changed.ShouldBeTrue();

        // The image was placed through "side-by-side"; the template places no content: it falls into the body (default).
        var image = preview.Fields.Single(f => f.View == "mobile" && f.Part == ImagePart);
        image.Field.ShouldBe("block.image");
        image.DisplayBefore.ShouldBe("side-by-side");
        image.Display.ShouldBe("default");
        image.Placed.ShouldBeFalse();
        image.Changed.ShouldBeTrue();
        image.Title!["ar"].ShouldBe("افتراضي");
        image.Published.ShouldBe(true);
        image.Exists.ShouldBe(true);
        // One entry per content of the post per applied view.
        preview.Fields.Count.ShouldBe(Samples.Post().Contents.Count * 4);
        // DynamicFields read once per field, through the port.
        await _displays.Received(1).ListAsync("block.image", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TheDryRunOfSomeViewsMarksOnlyThem()
    {
        var design = Existing();
        var template = Template();

        var dry = await Preview().Handle(new PreviewTemplateQuery(7, design.Version, template.Id, [ViewKind.Amp]), Ct);
        var applied = await Apply().Handle(new ApplyTemplateCommand(7, design.Version, template.Id, [ViewKind.Amp]), Ct);

        dry.Value.Preview!.Views.Where(v => v.Applied).Select(v => v.View).ShouldBe(["amp"]);
        dry.Value.Preview.Fields.ShouldAllBe(f => f.View == "amp");
        Json(dry.Value.Draft).ShouldBe(Json(applied.Value.Draft));
    }

    [Fact]
    public async Task WhenDynamicFieldsDoesNotAnswerTheDryRunStillAnswersWithoutTitles()
    {
        var design = Existing();
        var template = Template();
        _displays.ListAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns<IReadOnlyList<DisplayInfo>>(_ => throw new HttpRequestException("down"));

        var preview = (await Preview().Handle(new PreviewTemplateQuery(7, design.Version, template.Id), Ct)).Value.Preview!;

        preview.DisplaysKnown.ShouldBeFalse();
        preview.Fields.ShouldNotBeEmpty();
        preview.Fields.ShouldAllBe(f => f.Title == null && f.Exists == null);
    }

    [Fact]
    public async Task AStaleVersionIsAConflictForBoth()
    {
        var design = Existing();
        var template = Template();

        (await Preview().Handle(new PreviewTemplateQuery(7, design.Version + 5, template.Id), Ct)).Status.ShouldBe(ResultStatus.Conflict);
        (await Apply().Handle(new ApplyTemplateCommand(7, design.Version + 5, template.Id), Ct)).Status.ShouldBe(ResultStatus.Conflict);
    }

    [Fact]
    public async Task ATemplateOfAnotherKindIsRefusedByBoth()
    {
        var design = Existing();
        var template = Template("post.opinion");

        await Should.ThrowAsync<DomainException>(async () => await Preview().Handle(new PreviewTemplateQuery(7, design.Version, template.Id), Ct));
        await Should.ThrowAsync<DomainException>(async () => await Apply().Handle(new ApplyTemplateCommand(7, design.Version, template.Id), Ct));
    }

    [Fact]
    public async Task AReaderMayNeitherApplyNorDryRun()
    {
        var design = Existing();
        var template = Template();
        var reader = Bench.Grants((ContentDesignerPermissions.Read, "tenant"));

        (await Preview(reader).Handle(new PreviewTemplateQuery(7, design.Version, template.Id), Ct)).Status.ShouldBe(ResultStatus.Forbidden);
        (await Apply(reader).Handle(new ApplyTemplateCommand(7, design.Version, template.Id), Ct)).Status.ShouldBe(ResultStatus.Forbidden);
        await _designs.DidNotReceive().UpdateAsync(Arg.Any<PostDesign>(), Arg.Any<CancellationToken>());
        await _displays.DidNotReceive().ListAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SavingAPostsDesignAsATemplateKeepsItsLibraryTexts()
    {
        Existing();
        var templates = Substitute.For<IRepository<DocumentTemplate>>();
        templates.AddAsync(Arg.Any<DocumentTemplate>(), Arg.Any<CancellationToken>()).Returns(call => call.Arg<DocumentTemplate>());
        templates.ListAsync(Arg.Any<ISpecification<DocumentTemplate>>(), Arg.Any<CancellationToken>()).Returns([]);
        var preview = Guid.NewGuid().ToString();

        var saved = await new SaveDesignAsTemplateHandler(_reads, templates, _access, _clock).Handle(new SaveDesignAsTemplateCommand(7,
            "Long read", "A quiet page", Library: new TemplateLibraryInfo("قراءة طويلة", "صفحة هادئة", ["Long Read", "  تحقيق  ", "long read"], preview)), Ct);

        saved.IsSuccess.ShouldBeTrue(string.Join(" ", saved.Errors));
        saved.Value.Titles.ShouldBe(new Dictionary<string, string> { ["ar"] = "قراءة طويلة", ["en"] = "Long read" });
        saved.Value.Descriptions!["ar"].ShouldBe("صفحة هادئة");
        saved.Value.Tags.ShouldBe(["long-read", "تحقيق"]);
        saved.Value.PreviewAssetId.ShouldBe(preview);
    }

    [Fact]
    public void AnEditKeepsTheLibraryTextsItIsNotGiven()
    {
        var template = DocumentTemplate.Create("Long read", null, "post.news", 2, DesignViews.Starter, "desk", TestClock.Start);
        template.Describe("قراءة طويلة", null, ["news"], null, TestClock.Start);

        new TemplateLibraryInfo(Tags: ["opinion"]).ApplyTo(template, TestClock.Start);

        template.NameAr.ShouldBe("قراءة طويلة");
        template.Tags.ShouldBe(["opinion"]);
        template.TagRows.Select(r => r.Tag).ShouldBe(["opinion"]);
        template.TagList.ShouldBe("|opinion|");

        new TemplateLibraryInfo(NameAr: "", Tags: []).ApplyTo(template, TestClock.Start);

        template.NameAr.ShouldBeNull();
        template.Tags.ShouldBeEmpty();
        template.TagList.ShouldBeNull();
        template.TagRows.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("a|b")]
    [InlineData("a,b")]
    [InlineData("   ")]
    public void ATagHoldsNoSeparator(string tag)
    {
        var template = DocumentTemplate.Create("Long read", null, "post.news", 2, DesignViews.Starter, "desk", TestClock.Start);

        Should.Throw<DomainException>(() => template.Describe(null, null, [tag], null, TestClock.Start));
    }

    [Fact]
    public void TagsAreLimitedAndAPreviewIsAFileId()
    {
        var template = DocumentTemplate.Create("Long read", null, "post.news", 2, DesignViews.Starter, "desk", TestClock.Start);

        Should.Throw<DomainException>(() => template.Describe(null, null, [.. Enumerable.Range(0, DocumentTemplate.MaxTags + 1).Select(i => "t" + i)], null, TestClock.Start));
        Should.Throw<DomainException>(() => template.Describe(null, null, [new string('x', DocumentTemplate.TagMaxLength + 1)], null, TestClock.Start));
        Should.Throw<DomainException>(() => template.Describe(null, null, null, "not-a-file", TestClock.Start));
        DocumentTemplate.TagFilterValue(" Long Read ").ShouldBe("|long-read|");
        // The longest tag list fits its column.
        template.Describe(null, null, [.. Enumerable.Range(0, DocumentTemplate.MaxTags).Select(i => i.ToString("D2") + new string('x', DocumentTemplate.TagMaxLength - 2))], null, TestClock.Start);
        template.TagList!.Length.ShouldBeLessThanOrEqualTo(DocumentTemplate.TagListMaxLength);
    }

    /// <summary>The routes the library uses, and the one permission each needs (no new permission).</summary>
    [Theory]
    [InlineData("POST", "/posts/{postId:int}/design/apply-template", ContentDesignerPermissions.Arrange)]
    [InlineData("POST", "/posts/{postId:int}/design/save-as-template", ContentDesignerPermissions.Templates)]
    [InlineData("POST", "/document-templates", ContentDesignerPermissions.Templates)]
    [InlineData("PUT", "/document-templates/{id:int}", ContentDesignerPermissions.Templates)]
    [InlineData("GET", "/document-templates", ContentDesignerPermissions.Read)]
    public void TheRoutesNeedTheirPermission(string method, string pattern, string permission)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Services.AddSingleton(Substitute.For<Mediator.ISender>());
        var app = builder.Build();
        new ContentDesignerRoutes().AddRoutes(app);

        var endpoint = ((IEndpointRouteBuilder)app).DataSources.SelectMany(d => d.Endpoints).OfType<RouteEndpoint>()
            .Single(e => e.RoutePattern.RawText == pattern && e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.Contains(method) == true);
        var required = endpoint.Metadata.GetOrderedMetadata<AuthorizationPolicy>().SelectMany(p => p.Requirements)
            .OfType<PermissionRequirement>().SelectMany(r => r.AnyOf);
        required.ShouldBe([permission]);
    }
}
