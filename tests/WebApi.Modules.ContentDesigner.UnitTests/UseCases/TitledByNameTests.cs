using Ardalis.Specification;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.UseCases;

/// <summary>
/// A kind that publishes its title as schema.org <c>name</c> (a Recipe) has no <c>headline</c> in its JSON-LD, and the
/// publish check takes the <c>name</c>. A video's <c>thumbnailUrl</c> and <c>uploadDate</c> stand for its image and date
/// the same way. Any other kind still needs the <c>headline</c>, the <c>image</c> and the <c>datePublished</c>.
/// </summary>
public class TitledByNameTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string Named = """
    {"@context":"https://schema.org","@type":"Recipe","name":"Lentil soup","image":"https://news.example/a.jpg",
     "datePublished":"2026-12-20T09:00:00Z","author":{"@type":"Person","name":"Mona"}}
    """;

    private static FieldVersionInfo Kind(string titleProperty) => Samples.Kind with
    {
        Values = [.. Samples.Kind.Values.Select(v => v.Key == "headline" ? v with { SchemaProperty = titleProperty } : v)]
    };

    private const string Video = """
    {"@context":"https://schema.org","@type":"VideoObject","name":"Final day","thumbnailUrl":"https://news.example/a.jpg",
     "uploadDate":"2026-12-20T09:00:00Z","author":{"@type":"Person","name":"Mona"}}
    """;

    /// <summary>The starter post.video's mapping of the values the check asks for.</summary>
    private static readonly FieldVersionInfo VideoKind = Samples.Kind with
    {
        Values = [.. Samples.Kind.Values.Select(v => v.Key switch
        {
            "headline" => v with { SchemaProperty = "name" },
            "image" => v with { SchemaProperty = "thumbnailUrl" },
            "datePublished" => v with { SchemaProperty = "uploadDate" },
            _ => v
        })]
    };

    private static Task<Ardalis.Result.Result<PostDesignDto>> PublishAsync(string titleProperty, string jsonLd) =>
        PublishAsync(Kind(titleProperty), jsonLd);

    private static async Task<Ardalis.Result.Result<PostDesignDto>> PublishAsync(FieldVersionInfo kind, string jsonLd)
    {
        var designs = Substitute.For<IRepository<PostDesign>>();
        var content = Substitute.For<IContentApi>();
        var access = Substitute.For<IAccessScopes>();
        access.UserId.Returns("editor-1");
        Bench.AllowEverything(access);
        content.GetPostAsync(7, Arg.Any<CancellationToken>()).Returns(Samples.Post());
        designs.FirstOrDefaultAsync(Arg.Any<ISpecification<PostDesign>>(), Arg.Any<CancellationToken>())
            .Returns(PostDesign.Create(7, "pub-7", "post.news", 2, Samples.Design(), null, "editor-1", TestClock.Start));
        var workbench = Bench.Workbench(Bench.Fields(jsonLd, kind: kind));
        return await new PublishDesignHandler(designs, content, workbench, access, Bench.Rights(access, content), Bench.Gate(), Bench.Events(), new TestClock())
            .Handle(new PublishDesignCommand(7, 0), Ct);
    }

    [Fact]
    public async Task AKindTitledByNamePublishes()
    {
        var result = await PublishAsync("name", Named);

        result.IsSuccess.ShouldBeTrue(string.Join("; ", result.Errors));
        result.Value.Published.ShouldNotBeNull();
    }

    [Fact]
    public async Task AKindTitledByHeadlineIsNotExcusedByAName() =>
        (await PublishAsync("headline", Named)).IsSuccess.ShouldBeFalse();

    [Fact]
    public async Task AKindTitledByNameStillNeedsTheName() =>
        (await PublishAsync("name", Named.Replace("\"name\":\"Lentil soup\",", ""))).IsSuccess.ShouldBeFalse();

    [Fact]
    public async Task AVideoPublishes()
    {
        var result = await PublishAsync(VideoKind, Video);

        result.IsSuccess.ShouldBeTrue(string.Join("; ", result.Errors));
        result.Value.Published.ShouldNotBeNull();
    }

    [Fact]
    public async Task AVideoStillNeedsItsUploadDate() =>
        (await PublishAsync(VideoKind, Video.Replace("\"uploadDate\":\"2026-12-20T09:00:00Z\",", ""))).IsSuccess.ShouldBeFalse();

    [Fact]
    public async Task AnotherKindIsNotExcusedByAVideosProperties() =>
        (await PublishAsync("headline", Video)).IsSuccess.ShouldBeFalse();

    [Fact]
    public void OnlyWhatTheKindPublishesItAsStandsForAnEssential()
    {
        var title = new Dictionary<string, string> { ["headline"] = "name" };

        DesignWorkbench.MissingEssentials(Named).ShouldBe(["headline"]);
        DesignWorkbench.MissingEssentials(Named, title).ShouldBeEmpty();
        DesignWorkbench.MissingEssentials(Video, title).ShouldBe(["image", "datePublished"]);
        DesignWorkbench.MissingEssentials("""{"name":"  "}""", title).ShouldBe(["headline", "image", "datePublished", "author"]);
    }
}
