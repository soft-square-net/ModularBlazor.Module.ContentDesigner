using System.Net;
using System.Text.Json;
using Ardalis.Result;
using Ardalis.Specification;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Security;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.IntegrationTests.Http;

/// <summary>The backfill for designs published before their field versions were kept.</summary>
public partial class FieldRulesPublicPageTests
{
    private static PostDesign PublishedBeforeTheRulesWereKept()
    {
        var design = NewDesign();
        design.Publish(new Dictionary<string, int>(), new Dictionary<string, string> { ["match"] = "n-match" }, "editor-1", DateTimeOffset.UtcNow);
        design.PublishedFields.ShouldBeNull();
        return design;
    }

    /// <summary>One run of the backfill, by a signed-in admin, over one published design.</summary>
    private sealed class Run
    {
        public IReadRepository<PostDesign> Designs { get; } = Substitute.For<IReadRepository<PostDesign>>();
        public IPublishedFieldsStore Store { get; } = Substitute.For<IPublishedFieldsStore>();
        public IContentApi Content { get; } = Substitute.For<IContentApi>();
        public IAccessScopes Access { get; } = Substitute.For<IAccessScopes>();

        private readonly Services _services;

        /// <summary><paramref name="live"/>: what readers get; <paramref name="working"/>: the working copy. Null: Content has none.</summary>
        public Run(Services services, PostDesign design, JsonElement? live, JsonElement? working)
        {
            _services = services;
            Designs.ListAsync(Arg.Any<ISpecification<PostDesign>>(), Arg.Any<CancellationToken>()).Returns([design]);
            Store.TryKeepAsync(Arg.Any<int>(), Arg.Any<int>(), Arg.Any<IReadOnlyList<JsonElement>>(), Arg.Any<CancellationToken>()).Returns(call =>
            {
                design.KeepFields(call.Arg<IReadOnlyList<JsonElement>>());
                return true;
            });
            Content.GetPublishedAsync("pub-7", Arg.Any<string?>(), Arg.Any<CancellationToken>())
                .Returns(live is { } published ? Published(published) : null);
            Content.GetPostAsync(7, Arg.Any<CancellationToken>()).Returns(working is { } document
                ? new ContentPost(7, "pub-7", "/api/content/public/pub-7", Headline, "post.news", KindVersionOf(document), 3, document,
                    [new PostContentInfo("match", "n-match", "block.match", 1, 0, false, 1, 1, null, "accepted")])
                : null);
            May(true);
        }

        public void May(bool publish)
        {
            Access.UserId.Returns("admin-1");
            Access.HasPermissionAsync(default!, default!, default).ReturnsForAnyArgs(Task.FromResult(publish));
            Access.HasPermissionAsync(default!, default).ReturnsForAnyArgs(Task.FromResult(publish));
        }

        public async Task<Result<FieldRulesBackfillReport>> Async(bool dryRun = false, int limit = 100)
        {
            var settings = Settings(serviceClient: false);
            var workbench = Workbench(Fields(_services, settings, "Bearer admin-token"), settings);
            return await new BackfillFieldRulesHandler(Designs, Store, Content, workbench, Access, new DesignRights(Access, Content, Options.Create(settings)))
                .Handle(new BackfillFieldRulesCommand(dryRun, Limit: limit), Ct);
        }

        public Task WroteNothingAsync() =>
            Store.DidNotReceive().TryKeepAsync(Arg.Any<int>(), Arg.Any<int>(), Arg.Any<IReadOnlyList<JsonElement>>(), Arg.Any<CancellationToken>());
    }

    /// <summary>The server has the field versions from earlier work, and DynamicFields now says it has none of them.</summary>
    private static Func<IFieldsApi, Task> VersionsAreUnknown(Services services) => async fields =>
    {
        (await fields.GetFieldVersionAsync("post.news", 2, Ct)).ShouldNotBeNull();
        (await fields.GetFieldVersionAsync("block.match", 1, Ct)).ShouldNotBeNull();
        services.Instead = request => request.RequestUri!.AbsolutePath.Contains("/versions/", StringComparison.Ordinal)
            ? new HttpResponseMessage(HttpStatusCode.NotFound)
            : null;
    };

    private static FieldRulesBackfillReport Report(Result<FieldRulesBackfillReport> result)
    {
        result.IsSuccess.ShouldBeTrue(string.Join("; ", result.Errors.Concat(result.ValidationErrors.Select(e => e.ErrorMessage))));
        return result.Value;
    }

    [Theory]
    [MemberData(nameof(Troubles))]
    public async Task An_already_published_design_hides_its_values_once_the_backfill_has_run(Trouble trouble, bool amp)
    {
        var services = new Services(rules: true);
        var document = Stored(finished: false);
        var design = PublishedBeforeTheRulesWereKept();
        var serviceClient = trouble != Trouble.NoServiceClient;

        services.Instead = Make(trouble);
        (await ReadAsync(design, services, document, serviceClient, amp)).ShouldContain(PostScore);

        services.Instead = null;
        var report = Report(await new Run(services, design, document, document).Async());
        report.Updated.ShouldBe(1);
        report.Skipped.ShouldBeEmpty();

        services.Instead = Make(trouble);
        var html = await ReadAsync(design, services, document, serviceClient, amp);
        html.ShouldContain(Headline);
        html.ShouldContain(Venue);
        html.ShouldNotContain(PostScore);
        html.ShouldNotContain(ContentScore);
        html.ShouldNotContain(PostSummary);
    }

    [Fact]
    public async Task A_page_cached_before_the_backfill_is_not_served_after_it()
    {
        var services = new Services(rules: true);
        var document = Stored(finished: false);
        var design = PublishedBeforeTheRulesWereKept();
        using var pages = new MemoryCache(new MemoryCacheOptions());

        services.Instead = Make(Trouble.Failing);
        (await ReadAsync(design, services, document, pages: pages)).ShouldContain(PostScore);
        pages.Count.ShouldBe(1);

        services.Instead = null;
        Report(await new Run(services, design, document, document).Async()).Updated.ShouldBe(1);

        services.Instead = Make(Trouble.Failing);
        (await ReadAsync(design, services, document, pages: pages)).ShouldNotContain(PostScore);
    }

    [Fact]
    public async Task Nothing_else_of_the_design_changes()
    {
        var services = new Services(rules: true);
        var document = Stored(finished: false);
        var design = PublishedBeforeTheRulesWereKept();
        var published = design.Published;
        var before = (design.Version, design.PublishedVersion, design.RevisionCount, design.Recorded.Count, design.UpdatedBy, design.UpdatedAt);

        Report(await new Run(services, design, document, document).Async()).Updated.ShouldBe(1);

        design.PublishedFields.ShouldNotBeNull();
        design.Published.ShouldBeSameAs(published);
        (design.Version, design.PublishedVersion, design.RevisionCount, design.Recorded.Count, design.UpdatedBy, design.UpdatedAt).ShouldBe(before);
    }

    [Fact]
    public async Task Running_it_again_writes_nothing()
    {
        var services = new Services(rules: true);
        var document = Stored(finished: false);
        var run = new Run(services, PublishedBeforeTheRulesWereKept(), document, document);

        Report(await run.Async()).Updated.ShouldBe(1);
        var again = Report(await run.Async());

        again.Updated.ShouldBe(0);
        again.UpToDate.ShouldBe(1);
        await run.Store.Received(1).TryKeepAsync(Arg.Any<int>(), Arg.Any<int>(), Arg.Any<IReadOnlyList<JsonElement>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_post_that_moved_on_since_gets_its_new_versions_too()
    {
        var services = new Services(rules: true);
        var design = await PublishAsync(services, Stored(finished: false));
        var moved = Stored(finished: false, kindVersion: 3, matchVersion: 2);

        Report(await new Run(services, design, moved, moved).Async()).Updated.ShouldBe(1);

        services.Instead = Make(Trouble.Failing);
        var html = await ReadAsync(design, services, moved);
        html.ShouldContain(Venue);
        html.ShouldNotContain(PostScore);
        html.ShouldNotContain(ContentScore);
    }

    [Fact]
    public async Task A_dry_run_reports_and_writes_nothing()
    {
        var services = new Services(rules: true);
        var document = Stored(finished: false);
        var design = PublishedBeforeTheRulesWereKept();
        var run = new Run(services, design, document, document);

        var report = Report(await run.Async(dryRun: true));

        report.DryRun.ShouldBeTrue();
        report.Updated.ShouldBe(1);
        design.PublishedFields.ShouldBeNull();
        await run.WroteNothingAsync();
    }

    [Fact]
    public async Task A_design_whose_rules_cannot_be_read_is_left_as_it_was()
    {
        var services = new Services(rules: true);
        var document = Stored(finished: false);
        var design = PublishedBeforeTheRulesWereKept();
        var run = new Run(services, design, document, document);
        // One of its two fields can be read and the other cannot: half the rules would blank the rest of the page later.
        services.Instead = request => request.RequestUri!.AbsolutePath.Contains("/block.match/", StringComparison.Ordinal)
            ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            : null;

        var report = Report(await run.Async());

        report.Updated.ShouldBe(0);
        report.Skipped.ShouldHaveSingleItem().ShouldBe(new FieldRulesSkipDto(7, "The rules of its fields could not be read."));
        design.PublishedFields.ShouldBeNull();
        await run.WroteNothingAsync();
        services.Instead = Make(Trouble.Failing);
        (await ReadAsync(design, services, document)).ShouldContain(Venue);
    }

    [Fact]
    public async Task A_design_whose_field_DynamicFields_does_not_know_is_left_as_it_was()
    {
        var services = new Services(rules: true);
        var document = Stored(finished: false);
        var design = PublishedBeforeTheRulesWereKept();
        var run = new Run(services, design, document, document);
        // What a tenant with DynamicFields switched off answers: taking it for "no rules" would report the design as covered.
        services.Instead = _ => new HttpResponseMessage(HttpStatusCode.NotFound);

        var report = Report(await run.Async());

        report.Updated.ShouldBe(0);
        report.Skipped.ShouldHaveSingleItem().Reason.ShouldStartWith("DynamicFields has no version ");
        design.PublishedFields.ShouldBeNull();
        await run.WroteNothingAsync();
    }

    [Fact]
    public async Task A_run_while_DynamicFields_is_switched_off_leaves_the_kept_rules_alone()
    {
        var services = new Services(rules: true);
        var document = Stored(finished: false);
        var design = await PublishAsync(services, document);
        var run = new Run(services, design, document, document);
        services.Instead = _ => new HttpResponseMessage(HttpStatusCode.NotFound);

        Report(await run.Async()).UpToDate.ShouldBe(1);

        await run.WroteNothingAsync();
        services.Instead = Make(Trouble.Failing);
        (await ReadAsync(design, services, document)).ShouldNotContain(PostScore);
    }

    [Fact]
    public async Task Publishing_again_while_DynamicFields_is_switched_off_leaves_the_kept_rules_alone()
    {
        var services = new Services(rules: true);
        var document = Stored(finished: false);
        var design = await PublishAsync(services, document);

        // The publish checks still have the versions from earlier work; the definitions to keep are asked for again.
        var again = await TryPublishAsync(services, document, design, before: VersionsAreUnknown(services));
        again.IsSuccess.ShouldBeTrue(string.Join("; ", again.Errors.Concat(again.ValidationErrors.Select(e => e.ErrorMessage))));
        design.PublishedVersion.ShouldBe(2);

        services.Instead = Make(Trouble.Failing);
        (await ReadAsync(design, services, document)).ShouldNotContain(PostScore);
    }

    [Fact]
    public async Task A_version_only_the_working_copy_uses_is_not_kept_as_a_field_without_rules()
    {
        var services = new Services(rules: true);
        var live = Stored(finished: false);
        var moved = Stored(finished: false, kindVersion: 3, matchVersion: 2);
        var design = await PublishAsync(services, live);
        var run = new Run(services, design, live, working: moved);
        services.Instead = request => request.RequestUri!.AbsolutePath.EndsWith("/post.news/versions/3", StringComparison.Ordinal)
            || request.RequestUri.AbsolutePath.EndsWith("/block.match/versions/2", StringComparison.Ordinal)
            ? new HttpResponseMessage(HttpStatusCode.NotFound)
            : null;

        Report(await run.Async()).Skipped.ShouldBeEmpty();

        // That copy goes live later, while DynamicFields is down: nobody has read its rules, so it is not shown.
        services.Instead = Make(Trouble.Failing);
        (await AskAsync(design, services, moved)).Status.ShouldBe(ResultStatus.Unavailable);
    }

    [Fact]
    public async Task A_field_that_was_kept_without_a_definition_is_not_reported_as_covered()
    {
        var services = new Services(rules: true);
        var document = Stored(finished: false);
        var design = NewDesign();
        var published = await TryPublishAsync(services, document, design, before: VersionsAreUnknown(services));
        published.IsSuccess.ShouldBeTrue(string.Join("; ", published.Errors.Concat(published.ValidationErrors.Select(e => e.ErrorMessage))));
        var run = new Run(services, design, document, document);

        var report = Report(await run.Async());
        report.UpToDate.ShouldBe(0);
        report.Skipped.ShouldHaveSingleItem().Reason.ShouldStartWith("DynamicFields has no version ");
        await run.WroteNothingAsync();

        services.Instead = null;
        Report(await run.Async()).Updated.ShouldBe(1);
        services.Instead = Make(Trouble.Failing);
        (await ReadAsync(design, services, document)).ShouldNotContain(PostScore);
    }

    [Fact]
    public async Task It_stops_when_DynamicFields_cannot_be_reached()
    {
        var services = new Services(rules: true);
        var document = Stored(finished: false);
        var run = new Run(services, PublishedBeforeTheRulesWereKept(), document, document);
        services.Instead = Make(Trouble.Unreachable);

        var result = await run.Async();

        result.Status.ShouldBe(ResultStatus.Unavailable);
        result.Errors.ShouldContain("DynamicFields cannot be reached. What was done is kept: run this again when it answers.");
        await run.WroteNothingAsync();
    }

    [Fact]
    public async Task It_stops_when_Content_cannot_be_reached()
    {
        var run = new Run(new Services(rules: true), PublishedBeforeTheRulesWereKept(), null, null);
        run.Content.GetPostAsync(7, Arg.Any<CancellationToken>())
            .Returns(Task.FromException<ContentPost?>(new ExternalApiException("Content", null, "Connection refused")));

        var result = await run.Async();

        result.Status.ShouldBe(ResultStatus.Unavailable);
        result.Errors.ShouldContain("Content cannot be reached. What was done is kept: run this again when it answers.");
    }

    [Fact]
    public async Task A_post_Content_fails_on_is_left_as_it_was()
    {
        var run = new Run(new Services(rules: true), PublishedBeforeTheRulesWereKept(), null, null);
        run.Content.GetPostAsync(7, Arg.Any<CancellationToken>())
            .Returns(Task.FromException<ContentPost?>(new ExternalApiException("Content", 500, "Something broke")));

        var report = Report(await run.Async());

        report.Skipped.ShouldHaveSingleItem().ShouldBe(new FieldRulesSkipDto(7, "Content could not be read: Something broke"));
        await run.WroteNothingAsync();
    }

    [Fact]
    public async Task A_post_the_caller_may_not_publish_is_left_as_it_was()
    {
        var document = Stored(finished: false);
        var run = new Run(new Services(rules: true), PublishedBeforeTheRulesWereKept(), document, document);
        run.May(publish: false);

        var report = Report(await run.Async());

        report.Updated.ShouldBe(0);
        report.Skipped.ShouldHaveSingleItem().Reason.ShouldContain("contentdesigner.publish");
        await run.WroteNothingAsync();
    }

    [Fact]
    public async Task A_post_that_is_not_live_is_covered_from_its_working_copy()
    {
        var services = new Services(rules: true);
        var document = Stored(finished: false);
        var design = PublishedBeforeTheRulesWereKept();

        Report(await new Run(services, design, live: null, working: document).Async()).Updated.ShouldBe(1);

        services.Instead = Make(Trouble.Failing);
        (await ReadAsync(design, services, document)).ShouldNotContain(PostScore);
    }

    [Fact]
    public async Task A_post_that_is_gone_is_left_as_it_was()
    {
        var design = PublishedBeforeTheRulesWereKept();
        var run = new Run(new Services(rules: true), design, live: null, working: null);

        var report = Report(await run.Async());

        report.Skipped.ShouldHaveSingleItem().ShouldBe(new FieldRulesSkipDto(7, "Content has no document for the post."));
        await run.WroteNothingAsync();
    }

    [Fact]
    public async Task Only_what_readers_get_has_to_be_readable()
    {
        var services = new Services(rules: true);
        var live = Stored(finished: false);
        var design = PublishedBeforeTheRulesWereKept();
        var run = new Run(services, design, live, working: Stored(finished: false, kindVersion: 3, matchVersion: 2));
        services.Instead = request => request.RequestUri!.AbsolutePath.EndsWith("/post.news/versions/3", StringComparison.Ordinal)
            || request.RequestUri.AbsolutePath.EndsWith("/block.match/versions/2", StringComparison.Ordinal)
            ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            : null;

        Report(await run.Async()).Updated.ShouldBe(1);

        services.Instead = Make(Trouble.Failing);
        (await ReadAsync(design, services, live)).ShouldNotContain(PostScore);
    }

    [Fact]
    public async Task A_design_somebody_changed_while_it_ran_is_reported_and_the_batch_goes_on()
    {
        var document = Stored(finished: false);
        var first = PublishedBeforeTheRulesWereKept();
        var run = new Run(new Services(rules: true), first, document, document);
        run.Designs.ListAsync(Arg.Any<ISpecification<PostDesign>>(), Arg.Any<CancellationToken>()).Returns([first, PublishedBeforeTheRulesWereKept()]);
        run.Store.TryKeepAsync(Arg.Any<int>(), Arg.Any<int>(), Arg.Any<IReadOnlyList<JsonElement>>(), Arg.Any<CancellationToken>()).Returns(false, true);

        var report = Report(await run.Async());

        report.Updated.ShouldBe(1);
        report.Skipped.ShouldHaveSingleItem().ShouldBe(new FieldRulesSkipDto(7, "The design was changed while this ran. Run this again."));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(501)]
    public async Task The_batch_size_is_checked(int limit)
    {
        var run = new Run(new Services(rules: true), PublishedBeforeTheRulesWereKept(), null, null);

        (await run.Async(limit: limit)).Status.ShouldBe(ResultStatus.Invalid);
    }

    [Fact]
    public async Task A_full_batch_says_where_the_next_one_starts()
    {
        var document = Stored(finished: false);
        var run = new Run(new Services(rules: true), PublishedBeforeTheRulesWereKept(), document, document);

        Report(await run.Async(limit: 1)).Next.ShouldNotBeNull();
        Report(await run.Async(limit: 2)).Next.ShouldBeNull();
    }
}
