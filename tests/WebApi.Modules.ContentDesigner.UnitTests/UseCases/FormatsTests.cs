using Ardalis.Specification;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Formats;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Rendering;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.UseCases;

/// <summary>The Personalized Formatter's first phase: features, the rule scorer, suggestions, and a design shown in a format.</summary>
public class FormatsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static PostFeatures Features(string kind = "post.news", int words = 500, int images = 0, int galleries = 0, int galleryImages = 0,
        int videos = 0, int audios = 0, int sections = 0, bool leadVideo = false) =>
        new(kind, [], words, images, galleries, galleryImages, videos, audios, 0, sections, 0, leadVideo);

    private static string Best(PostFeatures post, FormatDevice device = FormatDevice.Mobile) =>
        FormatScorer.Rank(post, PostFormats.Starters, device)[0].Key;

    // ---- features ----

    [Fact]
    public void FeaturesCountTheBlocksAndTheWordsOfThePostsTree()
    {
        var features = PostFeatures.From("post.news", Samples.Document, ["press-1-term-3"]);

        features.Images.ShouldBe(1);
        features.Galleries.ShouldBe(1);
        features.GalleryImages.ShouldBe(2);
        features.Videos.ShouldBe(1);
        features.Headings.ShouldBe(1);
        features.Audios.ShouldBe(0);
        // "The morning" (2) + "Doors opened at nine. The crowd was large." (8, tags left out) + "Two minutes" (2).
        features.Words.ShouldBe(12);
        features.Categories.ShouldBe(["press-1-term-3"]);
        features.KindName.ShouldBe("news");
    }

    [Theory]
    [InlineData("", 0)]
    [InlineData("<p>One <b>two</b></p> three", 3)]
    [InlineData("وصلت القافلة إلى المدينة صباح اليوم", 6)]
    [InlineData("It's a well-known fact", 4)]
    public void WordsAreCountedInArabicAndEnglishWithoutTags(string text, int words) =>
        PostFeatures.CountWords(text).ShouldBe(words);

    [Fact]
    public void FeaturesOfAnEmptyOrStrangeDocumentAreZero()
    {
        PostFeatures.From("post.news", default).Words.ShouldBe(0);
        PostFeatures.From("post.news", JsonDocument.Parse("""{ "children": [ 1, null, { "schemaId": 3 } ] }""").RootElement).Images.ShouldBe(0);
    }

    // ---- the rules ----

    [Fact]
    public void AMediaRichPhotoStoryIsBestShownVisual() =>
        Best(Features("post.photo-story", words: 300, images: 4, galleries: 2, galleryImages: 12)).ShouldBe(PostFormats.Visual);

    [Fact]
    public void ALongReportageIsALongReadOnADesktop() =>
        Best(Features("post.reportage", words: 2600, images: 2, sections: 4), FormatDevice.Desktop).ShouldBe(PostFormats.LongRead);

    [Fact]
    public void AMediumNewsPostOnAPhoneIsSkimmed() =>
        Best(Features("post.news", words: 600, images: 1)).ShouldBe(PostFormats.Skim);

    [Fact]
    public void APostWithAudioIsListenedTo() =>
        Best(Features("post.article", words: 400, audios: 2)).ShouldBe(PostFormats.Listen);

    [Fact]
    public void AShortPlainPostStaysStandard() =>
        Best(Features("post.other", words: 120), FormatDevice.Desktop).ShouldBe(PostFormats.Standard);

    [Fact]
    public void ListenIsNeverSuggestedWithoutAudio()
    {
        var listen = FormatScorer.Score(Features(audios: 0), PostFormats.Listen, FormatDevice.Mobile);
        listen.Score.ShouldBeLessThan(FormatScorer.Baseline);
        listen.Reasons.ShouldContain(r => r.Code == "no-audio");
    }

    [Fact]
    public void ATenantsOwnFormatIsOfferedJustUnderStandard()
    {
        var ranked = FormatScorer.Rank(Features("post.other", words: 120), [PostFormats.Standard, "full-breaking"], FormatDevice.Desktop);
        ranked.Select(r => r.Key).ShouldBe([PostFormats.Standard, "full-breaking"]);
        ranked[1].Reasons.ShouldHaveSingleItem().Code.ShouldBe("custom");
    }

    [Fact]
    public void ScoresStayBetweenZeroAndOneAndGiveReasons()
    {
        foreach (var post in new[] { Features(words: 0), Features(words: 50_000, images: 500, galleries: 50, videos: 50, audios: 50, sections: 50) })
            foreach (var score in FormatScorer.Rank(post, PostFormats.Starters))
            {
                score.Score.ShouldBeInRange(0, 1);
                score.Reasons.ShouldNotBeEmpty();
            }
    }

    // ---- format keys on a design ----

    [Theory]
    [InlineData("full", true)]
    [InlineData("full-visual", true)]
    [InlineData("full-", false)]
    [InlineData("fullscreen", false)]
    [InlineData("card", false)]
    [InlineData("Full-Visual", false)]
    [InlineData("full.visual", false)]
    public void AFormatIsFullOrFullDash(string key, bool format) => PostFormats.IsFormat(key).ShouldBe(format);

    [Fact]
    public void ADesignKeepsItsFormatThroughTheChecksAndRefusesOtherKeys()
    {
        (Samples.Design() with { Format = "full-skim" }).Checked().Format.ShouldBe("full-skim");
        (Samples.Design() with { Format = "  " }).Checked().Format.ShouldBeNull();
        Should.Throw<DomainException>(() => (Samples.Design() with { Format = "card" }).Checked());
    }

    [Fact]
    public void AFormatSurvivesTheDraftsJson()
    {
        var views = Samples.Design() with { Format = "full-visual" };
        var copy = JsonSerializer.Deserialize<DesignViews>(JsonSerializer.Serialize(views, JsonSerializerOptions.Web), JsonSerializerOptions.Web)!;
        copy.Format.ShouldBe("full-visual");
    }

    // ---- suggestions ----

    [Fact]
    public async Task SuggestionsRankTheStarterFormatsAndTheTenantsOwn()
    {
        var content = Substitute.For<IContentApi>();
        var displays = Substitute.For<IDisplaysApi>();
        var designs = Substitute.For<IReadRepository<PostDesign>>();
        content.GetPostAsync(7, Arg.Any<CancellationToken>()).Returns(Samples.Post());
        displays.ListAsync("post.news", Arg.Any<CancellationToken>()).Returns(
        [
            new DisplayInfo("card", new Dictionary<string, string> { ["en"] = "Card" }, true),
            new DisplayInfo("full-breaking", new Dictionary<string, string> { ["en"] = "Breaking", ["ar"] = "عاجل" }, true),
            new DisplayInfo("full-visual", new Dictionary<string, string> { ["en"] = "Our visual" }, false)
        ]);
        var design = PostDesign.Create(7, "pub-7", "post.news", 2, Samples.Design() with { Format = "full-skim" }, null, "editor-1", TestClock.Start);
        designs.FirstOrDefaultAsync(Arg.Any<ISpecification<PostDesign>>(), Arg.Any<CancellationToken>()).Returns(design);

        var result = await new SuggestFormatsHandler(content, displays, designs, Bench.Rights(Bench.AllowEverything(Substitute.For<IAccessScopes>()), content)).Handle(new SuggestFormatsQuery(7, "Desktop"), Ct);

        result.IsSuccess.ShouldBeTrue();
        var value = result.Value;
        value.Device.ShouldBe("desktop");
        value.Current.ShouldBe("full-skim");
        value.Items.Select(i => i.Key).ShouldBe([.. PostFormats.Starters, "full-breaking"], ignoreOrder: true);
        value.Items.ShouldNotContain(i => i.Key == "card");
        value.Items.Select(i => i.Score).ShouldBeInOrder(SortDirection.Descending);
        value.Items.Single(i => i.Key == "full-breaking").Starter.ShouldBeFalse();
        value.Items.Single(i => i.Key == "full-visual").Title!["en"].ShouldBe("Our visual");
        value.Features.Images.ShouldBe(1);
    }

    [Fact]
    public async Task SuggestionsRefuseAnUnknownDeviceAndAMissingPost()
    {
        var content = Substitute.For<IContentApi>();
        var handler = new SuggestFormatsHandler(content, Substitute.For<IDisplaysApi>(), Substitute.For<IReadRepository<PostDesign>>(), Bench.Rights(Bench.AllowEverything(Substitute.For<IAccessScopes>()), content));

        (await handler.Handle(new SuggestFormatsQuery(7, "watch"), Ct)).Status.ShouldBe(ResultStatus.Invalid);
        (await handler.Handle(new SuggestFormatsQuery(8), Ct)).Status.ShouldBe(ResultStatus.NotFound);
    }

    // ---- a design shown in a format ----

    [Fact]
    public async Task APublishedDesignWithAFormatIsThePostThroughThatDisplay()
    {
        var designs = Substitute.For<IReadRepository<PostDesign>>();
        var content = Substitute.For<IContentApi>();
        var tenant = Substitute.For<ITenantContext>();
        tenant.TenantId.Returns("acme");
        var post = Samples.Post();
        var design = PostDesign.Create(7, "pub-7", "post.news", 2, Samples.Design() with { Format = "full-visual" }, null, "editor-1", TestClock.Start);
        design.Publish(post.Contents.ToDictionary(c => c.ContentId, c => c.Revision), post.Contents.ToDictionary(c => c.ContentId, c => c.NodeId),
            "desk", TestClock.Start);
        designs.FirstOrDefaultAsync(Arg.Any<ISpecification<PostDesign>>(), Arg.Any<CancellationToken>()).Returns(design);
        content.GetPublishedAsync("pub-7", Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(new PublishedPost(7, "pub-7", "/news/final-day", "Final day at the venue", TestClock.Start, "post.news", 2, Samples.Document, ["en"]));
        content.RenderPublishedAsync("pub-7", "full-visual", false, "en", Arg.Any<CancellationToken>()).Returns("<html>visual</html>");

        var handler = new RenderPublishedHandler(designs, content, Bench.Workbench(), new MemoryCache(new MemoryCacheOptions()), tenant,
            Options.Create(Bench.Options));
        var result = await handler.Handle(new RenderPublishedQuery("pub-7"), Ct);

        result.Value.Html.ShouldBe("<html>visual</html>");
    }

    [Fact]
    public async Task APreviewWithAFormatRendersTheWorkingCopyThroughThatDisplay()
    {
        var content = Substitute.For<IContentApi>();
        content.GetPostAsync(7, Arg.Any<CancellationToken>()).Returns(Samples.Post());
        content.RenderPostAsync(7, "full-long-read", true, "ar", Arg.Any<CancellationToken>()).Returns("<html amp>long</html>");

        var result = await new PreviewDesignHandler(Substitute.For<IReadRepository<PostDesign>>(), content, Bench.Workbench(), Bench.Rights(Bench.AllowEverything(Substitute.For<IAccessScopes>()), content))
            .Handle(new PreviewDesignQuery(7, Amp: true, Culture: "ar", Views: Samples.Design() with { Format = "full-long-read" }), Ct);

        result.Value.Html.ShouldBe("<html amp>long</html>");
        result.Value.Amp.ShouldBeTrue();
    }
}
