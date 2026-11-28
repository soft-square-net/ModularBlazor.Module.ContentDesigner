using Microsoft.EntityFrameworkCore;
using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Data.Messaging;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate.Specifications;
using soft.square.net.WebApi.Modules.ContentDesigner.Infrastructure.Data;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Events;

namespace soft.square.net.WebApi.Modules.ContentDesigner.IntegrationTests.Data;

/// <summary>The design-published event in the module's outbox: saved with the design change, or not at all.</summary>
public sealed class DesignEventOutbox : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 20, 9, 0, 0, TimeSpan.Zero);
    private readonly ContentDesignerDatabase _database = new();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    private static DesignEvents Events(ContentDesignerDbContext context) => new(new IntegrationEvents<ContentDesignerDbContext>(context,
        new IntegrationEventContext(), new IntegrationEventsSettings<ContentDesignerDbContext>(new IntegrationEventsOptions { Source = "contentdesigner" })));

    private async Task AddAsync()
    {
        await using var context = _database.For("acme");
        await new EfRepository<PostDesign>(context).AddAsync(PostDesign.Create(7, "pub-7", "post.news", 2, DesignViews.Starter, null, "u1", Now), Ct);
    }

    private static async Task<PostDesign> LoadAsync(ContentDesignerDbContext context) =>
        (await new EfRepository<PostDesign>(context).FirstOrDefaultAsync(new DesignByPostSpec(7), Ct))!;

    private async Task<List<IntegrationEnvelope>> OutboxAsync()
    {
        await using var context = _database.For("acme");
        return [.. (await context.Set<OutboxMessage>().ToListAsync(Ct)).Select(m => IntegrationEnvelope.Parse(m.Envelope))
            .OrderBy(e => e.DataAs<DesignPublication>().Version)];
    }

    private static void Publish(PostDesign design) =>
        design.Publish(new Dictionary<string, int>(), new Dictionary<string, string>(), "desk", Now);

    [Fact]
    public async Task PublishingAndDeletingEachSaveTheirEventWithTheChange()
    {
        await AddAsync();
        await using (var context = _database.For("acme"))
        {
            var design = await LoadAsync(context);
            Publish(design);
            Events(context).Published(design, null, Now);
            await new EfRepository<PostDesign>(context).UpdateAsync(design, Ct);
        }
        await using (var context = _database.For("acme"))
        {
            var design = await LoadAsync(context);
            Events(context).Deleted(design, null, Now);
            await new EfRepository<PostDesign>(context).DeleteAsync(design, Ct);
        }

        var sent = await OutboxAsync();
        sent.Count.ShouldBe(2);
        sent.ShouldAllBe(e => e.Type == DesignEvents.DesignPublished && e.TenantId == "acme" && e.Source == "contentdesigner" && e.Subject == "post:7");
        sent.Select(e => e.DataAs<DesignPublication>().Change).ShouldBe(["published", "withdrawn"]);
        sent[1].DataAs<DesignPublication>().Version.ShouldBe(sent[0].DataAs<DesignPublication>().Version + 1);
    }

    [Fact]
    public async Task AChangeThatIsNotSavedSendsNothing()
    {
        await AddAsync();
        await using var first = _database.For("acme");
        await using var second = _database.For("acme");
        var a = await LoadAsync(first);
        var b = await LoadAsync(second);
        a.Arrange(ViewKind.Desktop, ViewDesign.Starter, "u1", Now);
        await new EfRepository<PostDesign>(first).UpdateAsync(a, Ct);

        Publish(b); // someone saved the design meanwhile
        Events(second).Published(b, null, Now);
        await Should.ThrowAsync<DbUpdateConcurrencyException>(() => new EfRepository<PostDesign>(second).UpdateAsync(b, Ct));

        (await OutboxAsync()).ShouldBeEmpty();
    }
}
