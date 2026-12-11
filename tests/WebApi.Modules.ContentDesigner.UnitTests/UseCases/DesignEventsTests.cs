using Ardalis.Specification;
using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Events;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.UseCases;

/// <summary><c>contentdesigner.design-published.v1</c>: which design changes send it, and what it carries.</summary>
public class DesignEventsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class Outbox : IIntegrationEvents
    {
        public List<(string Type, object Data, string Subject, string? UnitPath)> Sent { get; } = [];

        public IntegrationEnvelope Publish(string type, object data, string subject, string? unitPath = null, string? orgId = null)
        {
            Sent.Add((type, data, subject, unitPath));
            return new IntegrationEnvelope(Guid.NewGuid(), type, "acme", subject, TestClock.Start, "c", "contentdesigner",
                JsonSerializer.SerializeToElement(data, data.GetType(), IntegrationEnvelope.JsonOptions), orgId, unitPath);
        }
    }

    private readonly IRepository<PostDesign> _designs = Substitute.For<IRepository<PostDesign>>();
    private readonly IContentApi _content = Substitute.For<IContentApi>();
    private readonly IAccessScopes _access = Substitute.For<IAccessScopes>();
    private readonly TestClock _clock = new();
    private readonly Outbox _outbox = new();
    private readonly PostDesign _design = PostDesign.Create(7, "pub-7", "post.news", 2, Samples.Design(), null, "editor-1", TestClock.Start);
    private DesignRights Rights => Bench.Rights(_access, _content);
    private DesignEvents Events => Bench.Events(_outbox);

    public DesignEventsTests()
    {
        _access.UserId.Returns("editor-1");
        Bench.AllowEverything(_access);
        _content.GetPostAsync(7, Arg.Any<CancellationToken>()).Returns(Samples.Post() with
        {
            UnitPath = "/org/sport", Translations = ["ar", "en"], Slugs = new Dictionary<string, string> { ["en"] = "final-day", ["fr"] = "dernier-jour" }
        });
        _designs.FirstOrDefaultAsync(Arg.Any<ISpecification<PostDesign>>(), Arg.Any<CancellationToken>()).Returns(_design);
    }

    private ValueTask<Result<PostDesignDto>> Publish(int version) =>
        new PublishDesignHandler(_designs, _content, Bench.Workbench(), _access, Rights, Bench.Gate(), Events, _clock)
            .Handle(new PublishDesignCommand(7, version), Ct);

    private ValueTask<Result<PostDesignDto>> Unpublish(int version) =>
        new UnpublishDesignHandler(_designs, _access, Rights, Events, _clock).Handle(new UnpublishDesignCommand(7, version), Ct);

    private ValueTask<Result> Delete(int version) =>
        new DeleteDesignHandler(_designs, Rights, Events, _clock).Handle(new DeleteDesignCommand(7, version), Ct);

    [Fact]
    public async Task PublishingSaysWhichPostChangedWithIdsOnly()
    {
        // The event goes into the outbox before the design is saved, so both are one save.
        var sentAtSave = -1;
        _designs.When(d => d.UpdateAsync(Arg.Any<PostDesign>(), Arg.Any<CancellationToken>())).Do(_ => sentAtSave = _outbox.Sent.Count);

        (await Publish(0)).IsSuccess.ShouldBeTrue();

        sentAtSave.ShouldBe(1);
        var (type, data, subject, unitPath) = _outbox.Sent.ShouldHaveSingleItem();
        type.ShouldBe("contentdesigner.design-published.v1");
        subject.ShouldBe("post:7");
        unitPath.ShouldBe("/org/sport");
        var json = JsonSerializer.SerializeToElement(data, data.GetType(), IntegrationEnvelope.JsonOptions);
        json.EnumerateObject().Select(p => p.Name).ShouldBe(["postId", "publicId", "change", "cultures", "version", "designId", "at", "outputs"]);
        // The sample's web views share one tree: one responsive page for every device.
        json.GetProperty("outputs").EnumerateArray().Select(o => o.GetString()).ShouldBe(["responsive"]);
        json.GetProperty("postId").GetInt32().ShouldBe(7);
        json.GetProperty("publicId").GetString().ShouldBe("pub-7");
        json.GetProperty("change").GetString().ShouldBe("published");
        json.GetProperty("cultures").EnumerateArray().Select(c => c.GetString()).ShouldBe(["ar", "en", "fr"]);
        json.GetProperty("version").GetInt32().ShouldBe(_design.Version);
        json.GetRawText().ShouldNotContain("Final day"); // nothing of the post, and nothing of the design
        json.GetRawText().ShouldNotContain(Samples.Heading);
    }

    [Fact]
    public async Task PublishingADesignWithAnOwnDesktopViewListsItsPages()
    {
        _design.ReplaceDraft(soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.Rendering.IndependentViewsTests.OwnDesktop(), "editor-1", TestClock.Start);

        (await Publish(_design.Version)).IsSuccess.ShouldBeTrue();

        var data = (DesignPublication)_outbox.Sent.ShouldHaveSingleItem().Data;
        data.Outputs.ShouldBe(["mobile", "desktop"]);
    }

    [Fact]
    public void TheEventStaysReadableBothWays()
    {
        // A consumer's copy from before outputs reads a new event, and an event sent before outputs reads as none.
        var now = new DesignPublication(7, "pub-7", "published", ["ar"], 3, 1, TestClock.Start, ["mobile", "desktop"]);
        var json = JsonSerializer.Serialize(now, IntegrationEnvelope.JsonOptions);
        var old = JsonSerializer.Deserialize<OldPublication>(json, IntegrationEnvelope.JsonOptions)!;
        old.PublicId.ShouldBe("pub-7");
        old.Version.ShouldBe(3);

        var before = JsonSerializer.Serialize(new OldPublication(7, "pub-7", "published", ["ar"], 3, 1, TestClock.Start), IntegrationEnvelope.JsonOptions);
        JsonSerializer.Deserialize<DesignPublication>(before, IntegrationEnvelope.JsonOptions)!.Outputs.ShouldBeNull();
    }

    /// <summary>The event's shape before independent views V2, as a consumer keeps its own copy.</summary>
    private sealed record OldPublication(int PostId, string PublicId, string Change, IReadOnlyList<string> Cultures, int Version, int DesignId, DateTimeOffset At);

    [Fact]
    public async Task TakingADesignDownIsAWithdrawal()
    {
        await Publish(0);
        (await Unpublish(_design.Version)).IsSuccess.ShouldBeTrue();

        var withdrawn = (DesignPublication)_outbox.Sent[1].Data;
        withdrawn.Change.ShouldBe("withdrawn");
        withdrawn.Outputs.ShouldBeNull();
        withdrawn.Version.ShouldBeGreaterThan(((DesignPublication)_outbox.Sent[0].Data).Version);
    }

    [Fact]
    public async Task DeletingAPublishedDesignIsAWithdrawalOneVersionOn()
    {
        await Publish(0);
        var version = _design.Version;
        (await Delete(version)).IsSuccess.ShouldBeTrue();

        var withdrawn = (DesignPublication)_outbox.Sent[1].Data;
        withdrawn.Change.ShouldBe("withdrawn");
        withdrawn.Version.ShouldBe(version + 1);
    }

    [Fact]
    public async Task ChangesTheRenderRoutesDoNotShowSendNothing()
    {
        (await new SaveDesignHandler(_designs, _access, Rights, _clock).Handle(new SaveDesignCommand(7, 0, Samples.Design()), Ct)).IsSuccess.ShouldBeTrue();
        (await Delete(_design.Version)).IsSuccess.ShouldBeTrue(); // never published

        _outbox.Sent.ShouldBeEmpty();
    }

    [Fact]
    public async Task ARefusedChangeSendsNothing()
    {
        (await Publish(5)).Status.ShouldBe(ResultStatus.Conflict); // stale
        (await Delete(5)).Status.ShouldBe(ResultStatus.Conflict);
        await Should.ThrowAsync<DomainException>(async () => await Unpublish(0)); // not published

        _outbox.Sent.ShouldBeEmpty();
    }

    [Fact]
    public void WhenContentShowsNoPostTheEventStillNamesIt()
    {
        _design.Publish(new Dictionary<string, int>(), new Dictionary<string, string>(), "desk", TestClock.Start);

        Events.Withdrawn(_design, null, TestClock.Start);

        var data = (DesignPublication)_outbox.Sent.ShouldHaveSingleItem().Data;
        data.PublicId.ShouldBe("pub-7");
        data.Cultures.ShouldBeEmpty();
    }
}
