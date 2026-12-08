using System.Globalization;
using System.Net;
using soft.square.net.WebApi.Contracts.Publishing;
using soft.square.net.WebApi.Modules.ContentDesigner.Infrastructure.Http;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.UseCases;

/// <summary>
/// A file in a private Storage folder is a broken picture for readers: the studio's Check shows it as an error and the
/// publish check Content asks stops publishing, from one rule (<see cref="PublicAssetCheck"/>).
/// </summary>
public class PublicAssetCheckTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string Hero = "aaaaaaaa-0000-0000-0000-000000000001";
    private const string Stage = "aaaaaaaa-0000-0000-0000-000000000002";

    private static readonly ContentDesignerOptions PublicTemplate = new()
    {
        SiteBaseUrl = "https://news.example", AssetUrlTemplate = "/api/storage/public/{tenant}/{id}"
    };

    private readonly IPublicAssetsApi _api = Substitute.For<IPublicAssetsApi>();
    private readonly List<string> _asked = [];

    public PublicAssetCheckTests() => Answer(_ => AssetReach.Public);

    private void Answer(Func<string, AssetReach> reach)
    {
        _api.ReachAsync(default!, default).ReturnsForAnyArgs(call =>
        {
            var path = call.ArgAt<string>(0);
            lock (_asked) _asked.Add(path);
            return Task.FromResult(reach(path));
        });
        _asked.Clear(); // setting up again calls the previous answer
    }

    /// <summary>The sample post with Storage ids: the main image and the stage picture (block n-image).</summary>
    private static ContentPost Post()
    {
        var json = Samples.DocumentJson.Replace("\"asset-hero\"", $"\"{Hero}\"", StringComparison.Ordinal)
            .Replace("\"asset-1\"", $"\"{Stage}\"", StringComparison.Ordinal);
        return Samples.Post() with { Document = JsonDocument.Parse(json).RootElement.Clone() };
    }

    private PublicAssetCheck Check(ContentDesignerOptions? options = null) =>
        new(_api, Microsoft.Extensions.Options.Options.Create(options ?? PublicTemplate), Bench.Tenant());

    private static async Task<PostFields> FieldsAsync(ContentPost post) =>
        await Bench.Workbench().FieldsAsync(post.DocumentField, post.KindVersion, DesignWorkbench.BlockFields(post.Document), CancellationToken.None);

    [Fact]
    public async Task TheFileValuesOfThePostAndOfEveryBlockAreFoundWithWhereTheyAre()
    {
        var post = Post();
        var uses = PublicAssetCheck.Uses(post.Document, await FieldsAsync(post));

        uses.ShouldContain(new AssetUse(Hero, null, "image", "/content/image"));
        uses.ShouldContain(new AssetUse(Stage, "n-image", "image", "/children/2/content/image"));
        uses.ShouldContain(new AssetUse("asset-2", "g1", "image", "/children/3/children/0/content/image")); // nested in the gallery
        uses.ShouldContain(new AssetUse("asset-4", "n-video", "thumbnail", "/children/4/content/thumbnail"));
    }

    [Fact]
    public async Task AFileInAPrivateFolderIsAnErrorOnItsNodeWithAHint()
    {
        Answer(path => path.Contains(Stage, StringComparison.Ordinal) ? AssetReach.NotPublic : AssetReach.Public);
        var post = Post();

        var problems = await Check().ProblemsAsync(post, await FieldsAsync(post), Ct);

        var problem = problems.ShouldHaveSingleItem();
        problem.Severity.ShouldBe(ProblemSeverity.Error);
        problem.Code.ShouldBe(PublicAssetCheck.Rule);
        problem.NodeId.ShouldBe("n-image");
        problem.Path.ShouldBe("/children/2/content/image");
        problem.Message.ShouldContain("private folder");
        problem.Message.ShouldContain("Move the file to a public folder");
        // Asked at the page's own address, as a reader; ids that are not Storage's are never asked.
        _asked.ShouldBe([$"/api/storage/public/acme/{Hero}", $"/api/storage/public/acme/{Stage}"], ignoreOrder: true);
    }

    [Fact]
    public async Task TheFindingIsInArabicForAnArabicRequest()
    {
        Answer(_ => AssetReach.NotPublic);
        var post = Post();
        var before = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = new CultureInfo("ar");
        try
        {
            var problems = await Check().ProblemsAsync(post, await FieldsAsync(post), Ct);
            problems.Count.ShouldBe(2);
            problems[0].Message.ShouldContain("مجلد خاص");
            problems[0].Message.ShouldContain("انقل الملف إلى مجلد عام");
        }
        finally { CultureInfo.CurrentUICulture = before; }
    }

    [Fact]
    public async Task PublicFilesAndAddressesThatNeedSignInRaiseNothing()
    {
        Answer(path => path.Contains(Hero, StringComparison.Ordinal) ? AssetReach.Public : AssetReach.SignInNeeded);
        var post = Post();

        (await Check().ProblemsAsync(post, await FieldsAsync(post), Ct)).ShouldBeEmpty();
    }

    [Fact]
    public async Task WhenStorageDoesNotAnswerTheStudioWarnsOnceAndThePublishCheckThrows()
    {
        Answer(_ => AssetReach.Unknown);
        var post = Post();
        var fields = await FieldsAsync(post);

        var warning = (await Check().ProblemsAsync(post, fields, Ct)).ShouldHaveSingleItem();
        warning.Severity.ShouldBe(ProblemSeverity.Warning);
        await Should.ThrowAsync<InvalidOperationException>(() => Check().FindingsAsync(post.Document, fields, Ct));
    }

    [Fact]
    public async Task AnAddressThatIsNotTheGatewaysIsNotChecked()
    {
        var post = Post();
        var cdn = new ContentDesignerOptions { AssetUrlTemplate = "https://cdn.example/{id}" };

        (await Check(cdn).ProblemsAsync(post, await FieldsAsync(post), Ct)).ShouldBeEmpty();
        _asked.ShouldBeEmpty();
    }

    [Fact]
    public async Task ThePublishCheckBlocksPublishingWithWhereTheFileIs()
    {
        Answer(path => path.Contains(Stage, StringComparison.Ordinal) ? AssetReach.NotPublic : AssetReach.Public);
        var content = Substitute.For<IContentApi>();
        content.GetPostAsync(7, Arg.Any<CancellationToken>()).Returns(Post());
        var check = new DesignPublishCheck(content, Bench.Workbench(), Check());

        var result = await check.CheckAsync(new PublishCheckRequest("7", 3, []), Ct);

        check.Key.ShouldBe(DesignPublishCheck.ProviderKey);
        result.Passed.ShouldBeFalse();
        var finding = result.Findings.ShouldHaveSingleItem();
        finding.Rule.ShouldBe(PublicAssetCheck.Rule);
        finding.Level.ShouldBe(PublishCheckLevel.Blocks);
        finding.Fix.ShouldNotBeNullOrEmpty();
        finding.Where.ShouldBe(new PublishFindingWhere("n-image", "image"));
    }

    [Fact]
    public async Task ThePublishCheckPassesAPostWhoseFilesArePublic()
    {
        var content = Substitute.For<IContentApi>();
        content.GetPostAsync(7, Arg.Any<CancellationToken>()).Returns(Post());

        var result = await new DesignPublishCheck(content, Bench.Workbench(), Check()).CheckAsync(new PublishCheckRequest("7", 3, []), Ct);

        result.Passed.ShouldBeTrue();
        result.Findings.ShouldBeEmpty();
    }

    [Fact]
    public async Task ThePublishCheckThrowsWhenItCannotReadThePost()
    {
        var content = Substitute.For<IContentApi>();
        var check = new DesignPublishCheck(content, Bench.Workbench(), Check());

        await Should.ThrowAsync<InvalidOperationException>(() => check.CheckAsync(new PublishCheckRequest("7", 3, []), Ct));
    }

    [Fact]
    public async Task TheStudiosCheckShowsTheSameRule()
    {
        Answer(path => path.Contains(Hero, StringComparison.Ordinal) ? AssetReach.NotPublic : AssetReach.Public);
        var post = Post();
        var blockTemplates = Substitute.For<IReadRepository<soft.square.net.WebApi.Modules.ContentDesigner.Core.TemplateAggregate.BlockTemplate>>();
        blockTemplates.ListAsync(Arg.Any<Ardalis.Specification.ISpecification<soft.square.net.WebApi.Modules.ContentDesigner.Core.TemplateAggregate.BlockTemplate>>(),
            Arg.Any<CancellationToken>()).Returns([]);
        var workbench = new DesignWorkbench(Bench.Fields(), blockTemplates, Microsoft.Extensions.Options.Options.Create(PublicTemplate), Bench.Renderer(),
            Bench.Tenant(), Bench.Terms(), publicAssets: Check());

        var problems = await workbench.CheckAsync(Samples.Design(), 2, post, null, null, Ct);

        var problem = problems.Where(p => p.Code == PublicAssetCheck.Rule).ShouldHaveSingleItem();
        problem.Severity.ShouldBe(ProblemSeverity.Error);
        problem.Path.ShouldBe("/content/image");
    }

    [Theory]
    [InlineData(HttpStatusCode.Found, AssetReach.Public)]
    [InlineData(HttpStatusCode.OK, AssetReach.Public)]
    [InlineData(HttpStatusCode.NotFound, AssetReach.NotPublic)]
    [InlineData(HttpStatusCode.Gone, AssetReach.NotPublic)]
    [InlineData(HttpStatusCode.Forbidden, AssetReach.NotPublic)]
    [InlineData(HttpStatusCode.Unauthorized, AssetReach.SignInNeeded)]
    [InlineData(HttpStatusCode.BadGateway, AssetReach.Unknown)]
    public void TheAddressesAnswerSaysWhetherTheFileIsPublic(HttpStatusCode status, AssetReach reach) =>
        PublicAssetsApi.Of(status).ShouldBe(reach);
}
