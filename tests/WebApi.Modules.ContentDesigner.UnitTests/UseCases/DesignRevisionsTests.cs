using System.Reflection;
using Ardalis.Specification;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate.Specifications;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.TemplateAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.UseCases;

/// <summary>Design revisions (R2): recorded with each change, listed, compared, restored, and pruned.</summary>
public class DesignRevisionsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly IRepository<PostDesign> _designs = Substitute.For<IRepository<PostDesign>>();
    private readonly IReadRepository<PostDesign> _reads = Substitute.For<IReadRepository<PostDesign>>();
    private readonly IReadRepository<PostDesignRevision> _revisions = Substitute.For<IReadRepository<PostDesignRevision>>();
    private readonly IContentApi _content = Substitute.For<IContentApi>();
    private readonly IAccessScopes _access = Substitute.For<IAccessScopes>();
    private readonly TestClock _clock = new();
    private DesignRights Rights => Bench.Rights(_access, _content);

    public DesignRevisionsTests()
    {
        _access.UserId.Returns("editor-1");
        Bench.AllowEverything(_access);
        _content.GetPostAsync(7, Arg.Any<CancellationToken>()).Returns(Samples.Post());
    }

    private static PostDesign Design() => PostDesign.Create(7, "pub-7", "post.news", 2, Samples.Design(), null, "editor-1", TestClock.Start);

    private static DesignViews HeadlineHidden()
    {
        var design = Samples.Design();
        return design with { Mobile = design.Mobile with { Placements = [.. design.Mobile.AllPlacements.Select(p => p.Part == "prop:headline" ? p with { Hidden = true } : p)] } };
    }

    /// <summary>The design as the repositories hold it, with its revisions so far (ids = numbers).</summary>
    private void Holds(PostDesign design)
    {
        _designs.FirstOrDefaultAsync(Arg.Any<ISpecification<PostDesign>>(), Arg.Any<CancellationToken>()).Returns(design);
        _reads.FirstOrDefaultAsync(Arg.Any<ISpecification<PostDesign>>(), Arg.Any<CancellationToken>()).Returns(design);
        _revisions.FirstOrDefaultAsync(Arg.Any<ISpecification<PostDesignRevision>>(), Arg.Any<CancellationToken>()).Returns(call =>
            call.Arg<ISpecification<PostDesignRevision>>() is RevisionByNumberSpec spec
                ? design.Recorded.FirstOrDefault(r => r.Number == spec.Number)
                : null);
    }

    // ───────────── recording ─────────────

    [Fact]
    public void EachChangeOfTheViewsRecordsARevisionNumberedFromOne()
    {
        var design = Design();
        design.ReplaceDraft(HeadlineHidden(), "editor-2", TestClock.Start.AddMinutes(1));
        design.Publish(new Dictionary<string, int>(), new Dictionary<string, string>(), "desk", TestClock.Start.AddMinutes(2));

        design.Recorded.Select(r => (r.Number, r.Kind)).ShouldBe([(1, "created"), (2, "saved"), (3, "published")]);
        design.RevisionCount.ShouldBe(3);
        var saved = design.Recorded.ElementAt(1);
        saved.By.ShouldBe("editor-2");
        saved.DesignVersion.ShouldBe(1);
        saved.Views.Mobile.AllPlacements.Single(p => p.Part == "prop:headline").Hidden.ShouldBeTrue();
        design.Recorded.Last().PublishedVersion.ShouldBe(1);
    }

    [Fact]
    public void ASaveThatChangesNothingRecordsNothing()
    {
        var design = Design();
        design.ReplaceDraft(Samples.Design(), "editor-1", TestClock.Start);
        design.Arrange(ViewKind.Mobile, Samples.Design().Mobile, "editor-1", TestClock.Start);

        design.Recorded.ShouldHaveSingleItem().Kind.ShouldBe("created");
        design.Version.ShouldBe(2); // still a change of the draft's version
    }

    [Fact]
    public void ADesignMadeBeforeRevisionsStartsItsHistoryWithWhatItHad()
    {
        var design = Design();
        design.Publish(new Dictionary<string, int>(), new Dictionary<string, string>(), "desk", TestClock.Start);
        design.ReplaceDraft(HeadlineHidden(), "editor-1", TestClock.Start); // the draft now differs from the published design
        // As read from a database written before revisions: none recorded.
        typeof(PostDesign).GetProperty(nameof(PostDesign.RevisionCount))!.SetValue(design, 0);
        ((List<PostDesignRevision>)typeof(PostDesign).GetField("_recorded", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(design)!).Clear();

        design.ReplaceDraft(Samples.Design(), "editor-3", TestClock.Start.AddHours(1));

        design.Recorded.Select(r => r.Kind).ShouldBe(["published", "saved", "saved"]);
        design.Recorded.First().By.ShouldBe("desk");
        design.Recorded.ElementAt(1).Views.Mobile.AllPlacements.Single(p => p.Part == "prop:headline").Hidden.ShouldBeTrue();
        design.Recorded.Last().By.ShouldBe("editor-3");
    }

    // ───────────── the handlers ─────────────

    [Fact]
    public async Task TheDiffOfTheDraftIsAgainstThePublishedDesignByDefault()
    {
        var design = Design();
        design.Publish(new Dictionary<string, int>(), new Dictionary<string, string>(), "desk", TestClock.Start);
        design.ReplaceDraft(HeadlineHidden(), "editor-1", TestClock.Start);
        Holds(design);

        var diff = await new DiffDesignHandler(_reads, _revisions).Handle(new DiffDesignQuery(7), Ct);

        diff.IsSuccess.ShouldBeTrue();
        diff.Value.Subject.ShouldBe("design");
        diff.Value.From.Source.ShouldBe("published");
        diff.Value.To.Source.ShouldBe("draft");
        diff.Value.Views.Single(v => v.View == "mobile").Changes.ShouldHaveSingleItem().Op.ShouldBe(DesignChangeOps.Hidden);
    }

    [Fact]
    public async Task ARevisionIsComparedWithTheOneBeforeIt()
    {
        var design = Design();
        design.ReplaceDraft(HeadlineHidden(), "editor-1", TestClock.Start);
        Holds(design);

        var diff = await new DiffDesignHandler(_reads, _revisions).Handle(new DiffDesignQuery(7, To: "2"), Ct);

        diff.Value.From.Revision.ShouldBe(1);
        diff.Value.To.Revision.ShouldBe(2);
        diff.Value.To.Kind.ShouldBe("saved");
        diff.Value.Changed.ShouldBeTrue();
    }

    [Theory]
    [InlineData("latest")]
    [InlineData("0")]
    [InlineData("-2")]
    public async Task ASideIsANumberDraftOrPublished(string side)
    {
        Holds(Design());

        (await new DiffDesignHandler(_reads, _revisions).Handle(new DiffDesignQuery(7, From: side), Ct)).Status.ShouldBe(ResultStatus.Invalid);
    }

    [Fact]
    public async Task AMissingRevisionOrPublicationIsNotFound()
    {
        Holds(Design());
        var handler = new DiffDesignHandler(_reads, _revisions);

        (await handler.Handle(new DiffDesignQuery(7, From: "9"), Ct)).Status.ShouldBe(ResultStatus.NotFound);
        (await handler.Handle(new DiffDesignQuery(7, From: "published"), Ct)).Status.ShouldBe(ResultStatus.NotFound);
        // A design with one revision and no publication has nothing earlier to compare its draft with.
        (await handler.Handle(new DiffDesignQuery(7), Ct)).Status.ShouldBe(ResultStatus.NotFound);
    }

    [Fact]
    public async Task ARestoreMakesTheRevisionTheDraftAsANewRevision()
    {
        var design = Design();
        design.ReplaceDraft(HeadlineHidden(), "editor-1", TestClock.Start);
        Holds(design);

        var result = await new RestoreDesignRevisionHandler(_designs, _revisions, _access, Rights, _clock)
            .Handle(new RestoreDesignRevisionCommand(7, 1, design.Version), Ct);

        result.IsSuccess.ShouldBeTrue();
        result.Value.Draft.Mobile.ShouldMatch(Samples.Design().Mobile);
        var restored = design.Recorded.Last();
        restored.Kind.ShouldBe("restored");
        restored.RestoredFrom.ShouldBe(1);
        restored.Number.ShouldBe(3);
        await _designs.Received(1).UpdateAsync(design, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ARestoreOnAnOldVersionOrOfTheDraftItselfIsAConflict()
    {
        var design = Design();
        design.ReplaceDraft(HeadlineHidden(), "editor-1", TestClock.Start);
        Holds(design);
        var handler = new RestoreDesignRevisionHandler(_designs, _revisions, _access, Rights, _clock);

        (await handler.Handle(new RestoreDesignRevisionCommand(7, 1, design.Version - 1), Ct)).Status.ShouldBe(ResultStatus.Conflict);
        (await handler.Handle(new RestoreDesignRevisionCommand(7, 2, design.Version), Ct)).Status.ShouldBe(ResultStatus.Conflict);
        (await handler.Handle(new RestoreDesignRevisionCommand(7, 9, design.Version), Ct)).Status.ShouldBe(ResultStatus.NotFound);
        await _designs.DidNotReceive().UpdateAsync(Arg.Any<PostDesign>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ARestoreNeedsTheRightToArrangeThePost()
    {
        var design = Design();
        design.ReplaceDraft(HeadlineHidden(), "editor-1", TestClock.Start);
        Holds(design);
        var reader = Bench.Grants((ContentDesignerPermissions.Read, "tenant"));

        var result = await new RestoreDesignRevisionHandler(_designs, _revisions, reader, Bench.Rights(reader, _content), _clock)
            .Handle(new RestoreDesignRevisionCommand(7, 1, design.Version), Ct);

        result.Status.ShouldBe(ResultStatus.Forbidden);
    }

    [Fact]
    public async Task TheListMarksTheLiveAndTheCurrentRevision()
    {
        var design = Design();
        design.Publish(new Dictionary<string, int>(), new Dictionary<string, string>(), "desk", TestClock.Start);
        design.ReplaceDraft(HeadlineHidden(), "editor-1", TestClock.Start);
        Holds(design);
        var heads = design.Recorded.Reverse().Select(r => new DesignRevisionHead(r.Number, r.Number, r.Kind, r.KindVersion, r.DesignVersion,
            r.PublishedVersion, r.RestoredFrom, r.TemplateId, r.By, r.At)).ToList();
        _revisions.ListAsync(Arg.Any<ISpecification<PostDesignRevision, DesignRevisionHead>>(), Arg.Any<CancellationToken>()).Returns(heads);
        _revisions.CountAsync(Arg.Any<ISpecification<PostDesignRevision>>(), Arg.Any<CancellationToken>()).Returns(3);

        var page = await new ListDesignRevisionsHandler(_reads, _revisions, Options.Create(Bench.Options)).Handle(new ListDesignRevisionsQuery(7), Ct);

        page.Value.Total.ShouldBe(3);
        page.Value.Items.Select(r => (r.Number, r.Live, r.Current)).ShouldBe([(3, false, true), (2, true, false), (1, false, false)]);
    }

    // ───────────── retention ─────────────

    [Fact]
    public void TheRetentionKeepsTheNewestAndTheLatestPublications()
    {
        // 10 revisions, the newest first; 2, 5 and 8 were publications.
        var keys = Enumerable.Range(1, 10).Reverse()
            .Select(n => new RevisionKey(n, n, n is 2 or 5 or 8 ? DesignRevisionKinds.Published : DesignRevisionKinds.Saved)).ToList();

        DesignRevisionRetention.Dropped(keys, kept: 3, publishedKept: 2).Order().ShouldBe([1, 2, 3, 4, 6, 7]);
        DesignRevisionRetention.Dropped(keys, kept: 0, publishedKept: 0).Order().ShouldBe([1, 2, 3, 4, 5, 6, 7, 9]); // at least one of each
        DesignRevisionRetention.Dropped(keys, kept: 50, publishedKept: 20).ShouldBeEmpty();
    }
}
