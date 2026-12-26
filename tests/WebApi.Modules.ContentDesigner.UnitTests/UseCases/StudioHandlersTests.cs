using Ardalis.Specification;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.UseCases;

/// <summary>What the studio adds: the workspace, the change feed proxy, and checks of unsaved views with their JSON-LD.</summary>
public class StudioHandlersTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly IReadRepository<PostDesign> _designs = Substitute.For<IReadRepository<PostDesign>>();
    private readonly IContentApi _content = Substitute.For<IContentApi>();

    private DesignRights Rights() => Bench.Rights(Bench.AllowEverything(Substitute.For<IAccessScopes>()), _content);

    private GetWorkspaceHandler Workspaces() => new(_designs, _content, Bench.Workbench(), Bench.Organization(), Rights(), Bench.Gate());

    public StudioHandlersTests() => _content.GetPostAsync(7, Arg.Any<CancellationToken>()).Returns(Samples.Post());

    private PostDesign Existing()
    {
        var design = PostDesign.Create(7, "pub-7", "post.news", 2, Samples.Design(), null, "editor-1", TestClock.Start);
        _designs.FirstOrDefaultAsync(Arg.Any<ISpecification<PostDesign>>(), Arg.Any<CancellationToken>()).Returns(design);
        return design;
    }

    [Fact]
    public async Task TheWorkspaceHasThePostItsContentsTheDocumentAndTheDesign()
    {
        Existing();
        var result = await Workspaces().Handle(new GetWorkspaceQuery(7, "ar"), Ct);

        result.IsSuccess.ShouldBeTrue();
        var workspace = result.Value;
        workspace.Post.Categories.ShouldNotBeNull().ShouldBeEmpty();
        (workspace.Post with { Categories = null }).ShouldBe(new WorkspacePost(7, "pub-7", "Final day at the venue", "post.news", 2, 3, Samples.Permalink, UrlPrefix: "news"));
        workspace.Contents.Select(c => c.ContentId).ShouldBe([Samples.Heading, Samples.Paragraph, Samples.Image, Samples.Gallery, Samples.Video]);
        workspace.Contents[4].FieldLabel.ShouldBe("Video clip"); // the field's title
        workspace.Contents[0].FieldLabel.ShouldBe("Heading"); // no title in the snapshot: a label made from the key
        workspace.Contents[0].Stage.ShouldBe("accepted");
        workspace.Contents[4].EditorDialog.ShouldBe("Module.Media/edit-video"); // P28: the field's own editor dialog
        workspace.Contents[0].EditorDialog.ShouldBeNull(); // none: DynamicFields' editor

        // The renderer's document names the top-level blocks by content id, in the post's language and direction.
        workspace.Document.Contents.Select(b => b.Id).ShouldBe([Samples.Heading, Samples.Paragraph, Samples.Image, Samples.Gallery, Samples.Video]);
        workspace.Document.Direction.ShouldBe("rtl");
        workspace.Document.JsonLd.ShouldBeNull();

        workspace.KindValues.Select(v => v.Key).ShouldContain("headline");
        workspace.FieldStyles["block.image"]["aspect"].ShouldContain("16-9");
        workspace.Design.ShouldNotBeNull().PostId.ShouldBe(7);
    }

    /// <summary>
    /// A Reference value on the canvas is the public card (image, linked headline, summary): the workspace's document
    /// carries the posts it names, as readers get them now, from Content.
    /// </summary>
    [Fact]
    public async Task TheWorkspaceDocumentHasThePostsItsReferencesName()
    {
        var kind = Samples.Kind with { Values = [.. Samples.Kind.Values, new FieldValueInfo("relatedStory", "Related", "Reference", false, false, null)] };
        var document = System.Text.Json.Nodes.JsonNode.Parse(Samples.DocumentJson)!;
        document["content"]!["relatedStory"] = System.Text.Json.Nodes.JsonNode.Parse("""{ "key": "35", "text": "Picked headline" }""");
        _content.GetPostAsync(7, Arg.Any<CancellationToken>())
            .Returns(Samples.Post() with { Document = JsonSerializer.SerializeToElement(document) });
        _content.ReferencedPostsAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyDictionary<string, ReferencedPost>>(new Dictionary<string, ReferencedPost>
            {
                ["35"] = new("Live headline", "/news/other", "What happened next.", new ReferencedImage("/media/35.jpg", 800, 450))
            }));
        var handler = new GetWorkspaceHandler(_designs, _content, Bench.Workbench(Bench.Fields(kind: kind), content: _content), Bench.Organization(),
            Rights(), Bench.Gate());

        var workspace = (await handler.Handle(new GetWorkspaceQuery(7, "ar"), Ct)).Value;

        var post = workspace.Document.Posts.ShouldNotBeNull()["35"];
        post.Title.ShouldBe("Live headline");
        post.Url.ShouldBe("https://news.example/news/other");
        post.Summary.ShouldBe("What happened next.");
        post.Image.ShouldNotBeNull().Url.ShouldBe("https://news.example/media/35.jpg");
        await _content.Received(1).ReferencedPostsAsync(Arg.Is<IReadOnlyCollection<string>>(ids => ids.SequenceEqual(new[] { "35" })),
            Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// The texts the canvas does not offer to edit in place: the Text values their fields' rules calculate, lock or hide
    /// now, each by the part that shows it.
    /// </summary>
    [Fact]
    public async Task TheWorkspaceNamesTheTextsTheFieldsRulesKeepFromBeingTyped()
    {
        static FieldValueRules While(string breaking) => new(EnabledWhen: new([new("breaking", "Is", [breaking])]));
        var kind = Samples.Kind with
        {
            Values =
            [
                .. Samples.Kind.Values,
                new FieldValueInfo("byline", "Byline", "Text", false, false, null, Rules: new("concat(\"By \", author)")),
                new FieldValueInfo("breaking", "Breaking", "Boolean", false, false, null),
                new FieldValueInfo("kicker", "Kicker", "Text", false, false, null, Rules: While("true")),
                new FieldValueInfo("dateline", "Dateline", "Text", false, false, null, Rules: new(VisibleWhen: new([new("breaking", "Is", ["true"])]))),
                new FieldValueInfo("subtitle", "Subtitle", "Text", false, false, null, Rules: While("false")),
                new FieldValueInfo("places", "Places", "Text", false, true, null, Rules: While("true"))
            ]
        };
        var fields = Bench.Fields(kind: kind);
        fields.GetFieldVersionAsync("block.heading", 1, Arg.Any<CancellationToken>()).Returns(Task.FromResult<FieldVersionInfo?>(
            new FieldVersionInfo("block.heading", 1, "WebPageElement", [new FieldValueInfo("text", "Heading", "Text", true, false, "headline", Rules: new("upper(name)"))], [])));
        var handler = new GetWorkspaceHandler(_designs, _content, Bench.Workbench(fields, content: _content), Bench.Organization(), Rights(), Bench.Gate());

        var workspace = (await handler.Handle(new GetWorkspaceQuery(7, "ar"), Ct)).Value;

        workspace.RuleLocks.ShouldBe(
        [
            new("prop:byline", "byline", "Byline", "calculated"),
            new("prop:kicker", "kicker", "Kicker", "locked"),
            new("prop:dateline", "dateline", "Dateline", "hidden"),
            new("content:" + Samples.Heading, "text", "Heading", "calculated")
        ]);
    }

    /// <summary>A post without Reference values asks Content for nothing and has no posts.</summary>
    [Fact]
    public async Task AWorkspaceWithoutReferencesHasNoPosts()
    {
        var handler = new GetWorkspaceHandler(_designs, _content, Bench.Workbench(content: _content), Bench.Organization(), Rights(), Bench.Gate());

        var workspace = (await handler.Handle(new GetWorkspaceQuery(7, "ar"), Ct)).Value;

        workspace.Document.Posts.ShouldBeNull();
        await _content.DidNotReceiveWithAnyArgs().ReferencedPostsAsync(default!, default!, default);
    }

    /// <summary>
    /// A post Content's UI made before posts got their kind's root: the check still blocks it, with one error that says what
    /// to do, instead of "legacy.basic is not published" and an unknown "headline".
    /// </summary>
    [Fact]
    public async Task ALegacyRootIsOneErrorThatSaysWhatToDo()
    {
        var fields = Bench.Fields(issues: [new ContentIssue("/field", "Field 'legacy.basic' version 1 is not published.")]);
        fields.GetFieldVersionAsync("legacy.basic", 1, Arg.Any<CancellationToken>()).Returns(Task.FromResult<FieldVersionInfo?>(null));
        var post = Samples.Post() with { KindVersion = 1, DocumentSchemaId = "legacy.basic" };

        var problems = await Bench.Workbench(fields).CheckAsync(Samples.Design(), 1, post, null, null, Ct);

        var error = problems.Where(p => p.Path == "/field").ShouldHaveSingleItem();
        error.Severity.ShouldBe(ProblemSeverity.Error);
        error.Message.ShouldContain("'post.news'");
        error.Message.ShouldContain("Contents Management");
        problems.ShouldNotContain(p => p.Message.Contains("legacy.basic"));
        problems.ShouldNotContain(p => p.Message.Contains("has no value 'headline'"));
        problems.HasErrors().ShouldBeTrue();
    }

    /// <summary>DynamicFields' warnings show as warnings: they never make the design invalid.</summary>
    [Fact]
    public async Task AFieldsWarningIsAWarning()
    {
        var fields = Bench.Fields(issues: [new ContentIssue("/content/headline", "Consider a shorter headline.", Warning: true)]);

        var problems = await Bench.Workbench(fields).CheckAsync(Samples.Design(), 1, Samples.Post(), null, null, Ct);

        var found = problems.Where(p => p.Message == "Consider a shorter headline.").ShouldHaveSingleItem();
        found.Severity.ShouldBe(ProblemSeverity.Warning);
    }

    /// <summary>
    /// The style tokens, written out: they come from the soft.square.net.DesignTokens package (MudTail's
    /// design-tokens.json, which DynamicFields uses too), so a package version with another table shows up here.
    /// </summary>
    [Fact]
    public void TheStyleTokensAreTheSharedTable() =>
        string.Join("; ", StyleTokens.Values.OrderBy(v => v.Key, StringComparer.Ordinal).Select(v => $"{v.Key}={string.Join(",", v.Value)}"))
            .ShouldBe("align=start,center,end; aspect=auto,1-1,4-3,3-2,16-9,21-9,3-4,9-16; "
                + "background=primary,secondary,surface,text,muted,accent,inverse,brand-1,brand-2; columns=1,2,3,4,5,6,7,8,9,10,11,12; "
                + "font=body,heading,serif,sans,mono; fontSize=xs,sm,md,lg,xl,2xl,3xl,4xl; "
                + "foreground=primary,secondary,surface,text,muted,accent,inverse,brand-1,brand-2; "
                + "layout=standard,wide,full; level=h1,h2,h3,h4,h5,h6; radius=none,xs,sm,md,lg,xl,2xl,3xl,4xl,full; rows=1,2,3,4,5,6,7,8,9,10,11,12; "
                + "shadow=none,2xs,xs,sm,md,lg,xl,2xl; size=sm,md,lg,xl; spacing=none,sm,md,lg,xl; textShadow=none,2xs,xs,sm,md,lg; "
                + "tone=default,muted,accent,inverse; weight=normal,bold; width=content,wide,full,half,third");

    [Fact]
    public void TheTypedTokensHaveTheStylesheetsAttributes()
    {
        StyleTokens.AttributeOf("foreground").ShouldBe("fg");
        StyleTokens.AttributeOf("background").ShouldBe("bg");
        StyleTokens.AttributeOf("fontSize").ShouldBe("font-size");
        StyleTokens.AttributeOf("textShadow").ShouldBe("text-shadow");
        StyleTokens.AttributeOf("width").ShouldBe("width");
        soft.square.net.ContentDesigner.Rendering.TokenMap.AttributeOf("fontSize").ShouldBe("font-size");
    }

    [Fact]
    public async Task APostWithoutADesignOpensWithNone()
    {
        var result = await Workspaces().Handle(new GetWorkspaceQuery(7), Ct);
        result.IsSuccess.ShouldBeTrue();
        result.Value.Design.ShouldBeNull();
    }

    [Fact]
    public async Task AWorkspaceOfAPostContentDoesNotShowIsNotFound()
    {
        var result = await Workspaces().Handle(new GetWorkspaceQuery(8), Ct);
        result.Status.ShouldBe(ResultStatus.NotFound);
    }

    [Fact]
    public async Task ContentBeingDownMakesTheWorkspaceUnavailable()
    {
        _content.GetPostAsync(7, Arg.Any<CancellationToken>()).Returns<ContentPost?>(_ => throw new ExternalApiException("Content", null, "refused"));
        var result = await Workspaces().Handle(new GetWorkspaceQuery(7), Ct);
        result.Status.ShouldBe(ResultStatus.Unavailable);
    }

    [Fact]
    public async Task TheEventsComeFromContentsFeed()
    {
        var page = new FeedPage([new FeedEvent(12, "content.updated", 7, Samples.Image, 4, 2, "submitted", "desk", TestClock.Start)], 12, false);
        _content.GetPostEventsAsync(7, 10, Arg.Any<CancellationToken>()).Returns(page);

        var result = await new GetPostEventsHandler(_content).Handle(new GetPostEventsQuery(7, 10), Ct);

        result.Value.ShouldBe(page);
    }

    [Fact]
    public async Task ANegativeEventIdIsInvalid()
    {
        var result = await new GetPostEventsHandler(_content).Handle(new GetPostEventsQuery(7, -1), Ct);
        result.Status.ShouldBe(ResultStatus.Invalid);
    }

    [Fact]
    public async Task TheCheckReportCarriesTheJsonLd()
    {
        Existing();
        var result = await new CheckDesignHandler(_designs, _content, Bench.Workbench()).Handle(new CheckDesignQuery(7), Ct);
        result.Value.JsonLd.ShouldBe(Bench.JsonLd);
    }

    [Fact]
    public async Task WithoutASiteBaseUrlTheJsonLdGetsNoUrlRatherThanARelativeOne()
    {
        // DynamicFields refuses a relative url ("The post's url is an http or https address."), which made every check 503.
        Existing();
        var fields = Bench.Fields();
        var workbench = new DesignWorkbench(fields, Substitute.For<IReadRepository<soft.square.net.WebApi.Modules.ContentDesigner.Core.TemplateAggregate.BlockTemplate>>(),
            Microsoft.Extensions.Options.Options.Create(new soft.square.net.WebApi.Modules.ContentDesigner.UseCases.ContentDesignerOptions { SiteBaseUrl = "" }), Bench.Renderer(),
            Bench.Tenant(), Bench.Terms());

        var result = await new CheckDesignHandler(_designs, _content, workbench).Handle(new CheckDesignQuery(7), Ct);

        result.IsSuccess.ShouldBeTrue();
        await fields.Received().BuildJsonLdAsync(Arg.Any<System.Text.Json.Nodes.JsonNode>(), Arg.Is<string?>(u => u == null), Arg.Any<string?>(),
            Arg.Any<IReadOnlyDictionary<string, soft.square.net.ContentDesigner.Rendering.Model.RenderAsset>?>(),
            Arg.Any<IReadOnlyDictionary<string, string>?>(), Arg.Any<CancellationToken>());
        DesignWorkbench.JsonLdUrl(new PageAddresses("https://news.example/a", "")).ShouldBe("https://news.example/a");
    }

    [Fact]
    public async Task UnsavedViewsAreCheckedInsteadOfTheDraft()
    {
        Existing();
        // The unsaved Mobile view hides the required headline; the stored draft shows it.
        var unsaved = Samples.Design() with
        {
            Mobile = Samples.Design().Mobile with
            {
                Placements = [.. Samples.Design().Mobile.AllPlacements.Select(p => p.Part == "prop:headline" ? p with { Hidden = true } : p)]
            }
        };

        var draft = await new CheckDesignHandler(_designs, _content, Bench.Workbench()).Handle(new CheckDesignQuery(7), Ct);
        var edited = await new CheckDesignHandler(_designs, _content, Bench.Workbench()).Handle(new CheckDesignQuery(7, Design: unsaved), Ct);

        draft.Value.Problems.ShouldNotContain(p => p.Code == DesignRules.Codes.RequiredHidden);
        edited.Value.Problems.ShouldContain(p => p.Code == DesignRules.Codes.RequiredHidden && p.View == ViewKind.Mobile);
    }
}
