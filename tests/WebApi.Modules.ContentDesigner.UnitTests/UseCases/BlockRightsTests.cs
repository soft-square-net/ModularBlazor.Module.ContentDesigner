using Ardalis.Specification;
using Mediator;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Events;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Rendering;
using soft.square.net.WebApi.Modules.ContentDesigner.Web.Rendering;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.UseCases;

/// <summary>
/// The right a block template asks for (<c>ads.place</c> for the ad slot, a permission name only), on the server: saving or
/// arranging a design that adds, changes, moves or removes such a block needs it; anything else does not.
/// </summary>
public class BlockRightsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private const string Permission = "ads.place";

    private readonly IRepository<PostDesign> _designs = Substitute.For<IRepository<PostDesign>>();
    private readonly IContentApi _content = Substitute.For<IContentApi>();
    private readonly IAccessScopes _access = Substitute.For<IAccessScopes>();
    private readonly TestClock _clock = new();
    private DesignRights Rights => Bench.Rights(_access, _content);

    public BlockRightsTests()
    {
        _access.UserId.Returns("designer-1");
        Bench.AllowEverything(_access);
        _content.GetPostAsync(7, Arg.Any<CancellationToken>()).Returns(Samples.Post());
    }

    /// <summary>A caller who may arrange but not place ads.</summary>
    private void WithoutAdsPlace()
    {
        _access.HasPermissionAsync(Permission, Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>()).Returns(false);
        _access.HasPermissionAsync(Permission, Arg.Any<CancellationToken>()).Returns(false);
    }

    private void Existing(DesignViews views)
    {
        var design = PostDesign.Create(7, "pub-7", "post.news", 2, views, null, "designer-1", TestClock.Start);
        _designs.FirstOrDefaultAsync(Arg.Any<ISpecification<PostDesign>>(), Arg.Any<CancellationToken>()).Returns(design);
    }

    private static Placement Ad(int order = 5, string kind = "top-banner", string id = "ad-slot-1", bool hidden = false) =>
        new($"block:{id}", "body", order, hidden,
            Block: new BlockPart("ad-slot", JsonSerializer.SerializeToElement(new { slot = kind, kind, reserve = new { mobile = 100, desktop = 250 } })));

    private static DesignViews With(params Placement[] ads)
    {
        var views = Samples.Design();
        return views with { Mobile = views.Mobile with { Placements = [.. views.Mobile.AllPlacements, .. ads] } };
    }

    private ValueTask<Result<PostDesignDto>> Save(DesignViews views) =>
        new SaveDesignHandler(_designs, _access, Rights, _clock).Handle(new SaveDesignCommand(7, 0, views), Ct);

    [Fact]
    public async Task AddingAnAdSlotNeedsThePermission()
    {
        Existing(Samples.Design());
        WithoutAdsPlace();

        var result = await Save(With(Ad()));

        result.Status.ShouldBe(ResultStatus.Forbidden);
        result.Errors.ShouldContain(e => e.Contains(Permission));
        await _designs.DidNotReceiveWithAnyArgs().UpdateAsync(default!, Ct);
    }

    [Fact]
    public async Task TheRefusalIsInArabicForAnArabicRequest()
    {
        Existing(Samples.Design());
        WithoutAdsPlace();
        using var _ = new Culture("ar");

        var result = await Save(With(Ad()));

        result.Errors.ShouldContain(e => e.Contains("صلاحية وضع الإعلانات"));
    }

    [Fact]
    public async Task AdsPlaceLetsTheDesignerAddMoveHideAndRemoveAnAdSlot()
    {
        Existing(Samples.Design());
        (await Save(With(Ad()))).IsSuccess.ShouldBeTrue();

        foreach (var changed in new[] { With(Ad(order: 9)), With(Ad(hidden: true)), Samples.Design() })
        {
            Existing(With(Ad())); // a saved design is a new version: start each from the same one
            (await Save(changed)).IsSuccess.ShouldBeTrue();
        }
    }

    [Fact]
    public async Task MovingChangingOrRemovingAnExistingAdSlotNeedsThePermission()
    {
        Existing(With(Ad()));
        WithoutAdsPlace();

        (await Save(With(Ad(order: 9)))).Status.ShouldBe(ResultStatus.Forbidden);          // moved
        (await Save(With(Ad(kind: "in-article")))).Status.ShouldBe(ResultStatus.Forbidden); // its data changed
        (await Save(With(Ad(hidden: true)))).Status.ShouldBe(ResultStatus.Forbidden);      // hidden
        (await Save(Samples.Design())).Status.ShouldBe(ResultStatus.Forbidden);            // removed, which is what deleting its region does too
        (await Save(With(Ad(), Ad(id: "ad-slot-2")))).Status.ShouldBe(ResultStatus.Forbidden);
    }

    [Fact]
    public async Task EditingAnythingElseNeedsNoAdsPermissionEvenWhenTheDesignHoldsAds()
    {
        Existing(With(Ad()));
        WithoutAdsPlace();
        var views = With(Ad());
        views = views with { Mobile = views.Mobile with { Placements = [.. views.Mobile.AllPlacements.Where(p => p.Part != "prop:description")] } };

        var saved = await Save(views);
        saved.IsSuccess.ShouldBeTrue(string.Join("; ", saved.Errors) + saved.Status);
        Existing(With(Ad()));
        (await Save(With(Ad()))).IsSuccess.ShouldBeTrue(); // the same ad slot: nothing about it changed
    }

    [Fact]
    public async Task ArrangingAViewAppliesTheSameRule()
    {
        Existing(Samples.Design());
        WithoutAdsPlace();
        var handler = new ArrangeViewHandler(_designs, _access, Rights, _clock);

        (await handler.Handle(new ArrangeViewCommand(7, ViewKind.Mobile, 0, With(Ad()).Mobile), Ct)).Status.ShouldBe(ResultStatus.Forbidden);
        (await handler.Handle(new ArrangeViewCommand(7, ViewKind.Mobile, 0, Samples.Design().Mobile), Ct)).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task ARightHeldOnlyOnAnotherPostDoesNotCount()
    {
        // Granted on a unit the post is not in: the check carries the post's scopes.
        var access = Bench.Grants((ContentDesignerPermissions.Arrange, "tenant"));
        var designs = _designs;
        Existing(Samples.Design());
        var handler = new SaveDesignHandler(designs, access, Bench.Rights(access, _content), _clock);

        (await handler.Handle(new SaveDesignCommand(7, 0, With(Ad())), Ct)).Status.ShouldBe(ResultStatus.Forbidden);
    }

    [Fact]
    public async Task TheRightsSayWhichBlockPermissionsTheCallerHolds()
    {
        // (Other tests may register templates with permissions of their own: the catalog is process-wide.)
        (await Rights.EvaluateAsync(7, Samples.Post(), Ct)).BlockPermissions.ShouldNotBeNull().ShouldContain(Permission);

        WithoutAdsPlace();
        (await Rights.EvaluateAsync(7, Samples.Post(), Ct)).BlockPermissions.ShouldNotBeNull().ShouldNotContain(Permission);
    }

    [Fact]
    public void TheCatalogNamesThePermissionsItsTemplatesAskFor() =>
        BlockRights.AllRequired().ShouldContain(Permission);

    // ---- The publish event ----

    private sealed class Outbox : IIntegrationEvents
    {
        public List<object> Sent { get; } = [];

        public IntegrationEnvelope Publish(string type, object data, string subject, string? unitPath = null, string? orgId = null)
        {
            Sent.Add(data);
            return new IntegrationEnvelope(Guid.NewGuid(), type, "acme", subject, TestClock.Start, "c", "contentdesigner",
                JsonSerializer.SerializeToElement(data, data.GetType(), IntegrationEnvelope.JsonOptions), orgId, unitPath);
        }
    }

    [Fact]
    public async Task PublishingADesignWithAdsListsThemByOutputAndKind()
    {
        var outbox = new Outbox();
        Existing(With(Ad(), Ad(order: 6, kind: "in-article", id: "ad-slot-2")));
        var result = await new PublishDesignHandler(_designs, _content, Bench.Workbench(), _access, Rights, Bench.Gate(), Bench.Events(outbox), _clock)
            .Handle(new PublishDesignCommand(7, 0), Ct);

        result.IsSuccess.ShouldBeTrue(string.Join("; ", result.Errors));
        var published = outbox.Sent.OfType<DesignPublication>().Single();
        published.AdSlots.ShouldNotBeNull();
        var json = JsonSerializer.SerializeToElement(published, IntegrationEnvelope.JsonOptions);
        // The sample's Desktop is its own arrangement without the ads: two pages, and only Mobile's shows them.
        published.Outputs.ShouldBe(["mobile", "desktop"]);
        json.GetProperty("adSlots").GetProperty("mobile").GetProperty("top-banner").GetInt32().ShouldBe(1);
        json.GetProperty("adSlots").GetProperty("mobile").GetProperty("in-article").GetInt32().ShouldBe(1);
        json.GetProperty("adSlots").TryGetProperty("desktop", out _).ShouldBeFalse();
    }

    // ---- ads=none on the render route ----

    public class Route
    {
        private readonly IReadRepository<PostDesign> _designs = Substitute.For<IReadRepository<PostDesign>>();
        private readonly IContentApi _content = Substitute.For<IContentApi>();
        private readonly MemoryCache _cache = new(new MemoryCacheOptions());
        private readonly ITenantContext _tenant = Substitute.For<ITenantContext>();

        public Route()
        {
            var design = PostDesign.Create(7, "pub-7", "post.news", 2, With(Ad()), null, "editor-1", TestClock.Start);
            var post = Samples.Post();
            design.Publish(post.Contents.ToDictionary(c => c.ContentId, c => c.Revision), post.Contents.ToDictionary(c => c.ContentId, c => c.NodeId), "desk", TestClock.Start);
            _designs.FirstOrDefaultAsync(Arg.Any<ISpecification<PostDesign>>(), Arg.Any<CancellationToken>()).Returns(design);
            _content.GetPublishedAsync("pub-7", Arg.Any<string?>(), Arg.Any<CancellationToken>())
                .Returns(_ => new PublishedPost(7, "pub-7", "/news/final-day", "Final day at the venue", TestClock.Start, "post.news", 2, Samples.Document, ["en"]));
            _tenant.TenantId.Returns("acme");
        }

        private async Task<(string Html, int Status)> Get(string? ads)
        {
            var handler = new RenderPublishedHandler(_designs, _content, Bench.Workbench(), _cache, _tenant, Options.Create(Bench.Options));
            var sender = Substitute.For<ISender>();
            sender.Send(Arg.Any<IQuery<Result<RenderedHtml>>>(), Arg.Any<CancellationToken>()).Returns(call => handler.Handle((RenderPublishedQuery)call[0], Ct));
            var result = await RenderPage.HandleAsync("pub-7", null, false, null, new DefaultHttpContext(), sender, Ct, ads);
            return result.Result switch
            {
                Microsoft.AspNetCore.Http.HttpResults.ContentHttpResult content => (content.ResponseContent ?? "", 200),
                Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult problem => ("", problem.StatusCode),
                _ => ("", 0)
            };
        }

        [Fact]
        public async Task ThePageCarriesTheMarkerUnlessAdsAreAskedOff()
        {
            (await Get(null)).Html.ShouldContain("data-ad-place=\"ad-slot-1\"");
            (await Get("none")).Html.ShouldNotContain("data-ad-");
            (await Get("NONE")).Html.ShouldNotContain("data-ad-");
            // Both answers are cached on their own: asking off does not poison the page with markers, nor the other way round.
            (await Get(null)).Html.ShouldContain("data-ad-place=\"ad-slot-1\"");
        }

        [Fact]
        public async Task AnyOtherValueOfAdsIs400()
        {
            (await Get("all")).Status.ShouldBe(400);
        }
    }

    private sealed class Culture : IDisposable
    {
        private readonly System.Globalization.CultureInfo _was = System.Globalization.CultureInfo.CurrentUICulture;
        public Culture(string name) => System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(name);
        public void Dispose() => System.Globalization.CultureInfo.CurrentUICulture = _was;
    }
}
