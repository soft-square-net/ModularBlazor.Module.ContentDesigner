using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using soft.square.net.WebApi.Contracts.Security;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.TemplateAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Infrastructure.Data;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Packs;
using soft.square.net.WebApi.Modules.ContentDesigner.Web.Lookups;

namespace soft.square.net.WebApi.Modules.ContentDesigner.IntegrationTests.Data;

/// <summary>
/// The row queries of <c>contentdesigner.templates</c> and <c>contentdesigner.template-tags</c> on a real database, composed
/// the way the platform's lookup engine composes them (a filter, a search, an order, a page): they translate to SQL, the
/// tenant filter applies, and the tags, origin, description and preview columns come out right. Arabic text round-trips.
/// </summary>
public sealed class TemplateLookups : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid Preview = Guid.Parse("8d3f0d8e-6a3b-4c8e-9a51-2f0d9c1b7e42");
    private readonly ContentDesignerDatabase _database = new();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    private async Task SeedAsync()
    {
        await using (var acme = _database.For("acme"))
        {
            var longRead = DocumentTemplate.Create("Long read", "A quiet page", "post.news", 2, DesignViews.Starter, "editor-1", Now);
            longRead.Describe("قراءة طويلة", "صفحة هادئة للقراءة", ["long-read", "تحقيق"], Preview.ToString(), Now);
            var breaking = DocumentTemplate.Create("Breaking", null, "post.news", 2, DesignViews.Starter, "editor-2", Now);
            breaking.Describe(null, null, ["breaking", "long-read-ish"], null, Now);
            var starter = DocumentTemplate.Create("Opinion column", "The pack's column", "post.opinion", 1, DesignViews.Starter,
                DesignPackContributor.SystemAuthor, Now);
            starter.Describe("عمود رأي", null, ["تحقيق"], null, Now);
            acme.DocumentTemplates.AddRange(longRead, breaking, starter);
            await acme.SaveChangesAsync(Ct);
        }
        await using var other = _database.For("globex");
        var theirs = DocumentTemplate.Create("Theirs", null, "post.news", 2, DesignViews.Starter, "editor-1", Now);
        theirs.Describe(null, null, ["long-read", "secret"], null, Now);
        other.DocumentTemplates.Add(theirs);
        await other.SaveChangesAsync(Ct);
    }

    private IServiceProvider Services(ContentDesignerDbContext context, string me = "editor-1")
    {
        var access = Substitute.For<IAccessScopes>();
        access.UserId.Returns(me);
        return new ServiceCollection().AddSingleton(context).AddSingleton(access).BuildServiceProvider();
    }

    [Fact]
    public async Task TheTemplatesRowsCarryTheLibraryColumns()
    {
        await SeedAsync();
        await using var context = _database.For("acme");

        var rows = await TemplateLookupRow.Query(Services(context)).OrderBy(t => t.Name).ToListAsync(Ct);

        rows.Select(r => r.Name).ShouldBe(["Breaking", "Long read", "Opinion column"]); // the tenant's only
        var longRead = rows[1];
        longRead.NameAr.ShouldBe("قراءة طويلة");
        longRead.NameEn.ShouldBe("Long read");
        longRead.Kind.ShouldBe("post.news");
        longRead.PostKind.ShouldBe("post.news");
        longRead.Tags.ShouldBe("|long-read|تحقيق|");
        longRead.Description.ShouldBe("صفحة هادئة للقراءة"); // Arabic first
        longRead.DescriptionEn.ShouldBe("A quiet page");
        longRead.PreviewUrl.ShouldBe($"/api/storage/items/{Preview:D}/content");
        longRead.Origin.ShouldBe(TemplateOrigins.Mine);
        rows[0].Origin.ShouldBe(TemplateOrigins.Tenant);
        rows[0].PreviewUrl.ShouldBeNull();
        rows[0].Description.ShouldBeNull();
        rows[2].Origin.ShouldBe(TemplateOrigins.Starter);
        rows[2].Description.ShouldBe("The pack's column"); // no Arabic description: the English one
    }

    [Fact]
    public async Task TheFiltersRunInSql()
    {
        await SeedAsync();
        await using var context = _database.For("acme");
        var rows = TemplateLookupRow.Query(Services(context));

        // Tags contains "|long-read|": the whole tag, not "long-read-ish".
        var tag = DocumentTemplate.TagFilterValue("long-read");
        (await rows.Where(t => t.Tags.ToLower().Contains(tag)).Select(t => t.Name).ToListAsync(Ct)).ShouldBe(["Long read"]);
        (await rows.Where(t => t.Tags.Contains(DocumentTemplate.TagFilterValue("تحقيق"))).OrderBy(t => t.Name).Select(t => t.Name).ToListAsync(Ct))
            .ShouldBe(["Long read", "Opinion column"]);
        (await rows.Where(t => t.PostKind == "post.opinion").Select(t => t.Name).ToListAsync(Ct)).ShouldBe(["Opinion column"]);
        (await rows.Where(t => t.Origin == TemplateOrigins.Starter).Select(t => t.Name).ToListAsync(Ct)).ShouldBe(["Opinion column"]);
        string[] own = [TemplateOrigins.Tenant, TemplateOrigins.Mine];
        (await rows.Where(t => own.Contains(t.Origin)).OrderBy(t => t.Name).Select(t => t.Name).ToListAsync(Ct)).ShouldBe(["Breaking", "Long read"]);
        // Search on the Arabic name and the description (the engine lowers both sides and uses Contains).
        (await rows.Where(t => (t.NameAr != null && t.NameAr.ToLower().Contains("طويلة")) || (t.Description != null && t.Description.ToLower().Contains("هادئة")))
            .Select(t => t.Id).CountAsync(Ct)).ShouldBe(1);
        // "Mine" follows the caller.
        await using var other = _database.For("acme");
        (await TemplateLookupRow.Query(Services(other, "editor-2")).Where(t => t.Origin == TemplateOrigins.Mine).Select(t => t.Name).ToListAsync(Ct))
            .ShouldBe(["Breaking"]);
    }

    [Fact]
    public async Task TheTagsLookupListsTheTenantsTagsWithTheirCounts()
    {
        await SeedAsync();
        await using var context = _database.For("acme");
        var tags = TemplateTagLookupRow.Query(Services(context));

        var all = await tags.OrderBy(t => t.Tag).ToListAsync(Ct);
        all.Select(t => (t.Tag, t.Templates)).ShouldBe([("breaking", 1), ("long-read", 1), ("long-read-ish", 1), ("تحقيق", 2)]);
        // A page of a search, and keys resolved, as the engine asks them.
        (await tags.Where(t => t.Tag.ToLower().Contains("long")).OrderBy(t => t.Tag).Skip(1).Take(1).Select(t => t.Tag).ToListAsync(Ct))
            .ShouldBe(["long-read-ish"]);
        string[] keys = ["تحقيق", "secret"];
        (await tags.Where(t => keys.Contains(t.Tag)).Select(t => t.Tag).ToListAsync(Ct)).ShouldBe(["تحقيق"]); // not the other tenant's
    }

    [Fact]
    public async Task ChangingTheTagsReplacesTheirRows()
    {
        await SeedAsync();
        await using (var context = _database.For("acme"))
        {
            var template = await context.DocumentTemplates.SingleAsync(t => t.Name == "Long read", Ct);
            template.TagRows.Count.ShouldBe(2); // owned: loaded with the template
            template.Describe(template.NameAr, template.DescriptionAr, ["تحقيق", "feature"], template.PreviewAssetId, Now);
            await context.SaveChangesAsync(Ct);
        }

        await using var read = _database.For("acme");
        var saved = await read.DocumentTemplates.AsNoTracking().SingleAsync(t => t.Name == "Long read", Ct);
        saved.Tags.ShouldBe(["تحقيق", "feature"]);
        saved.TagRows.Select(r => r.Tag).ShouldBe(["تحقيق", "feature"], ignoreOrder: true);
        (await TemplateTagLookupRow.Query(Services(read)).Select(t => t.Tag).ToListAsync(Ct)).ShouldNotContain("long-read");
    }
}
