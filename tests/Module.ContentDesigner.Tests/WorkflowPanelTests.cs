using System.Globalization;
using System.Net;
using System.Text;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>
/// The Workflow panel's reads: each of Content, Elsa and NewsRoom decides what the caller sees, and the panel declares
/// only the members it was agreed it shows.
/// </summary>
public class WorkflowPanelTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly Guid Project = Guid.Parse("0190b5a1-0000-7000-8000-0000000000aa");
    private static readonly Guid News = Guid.Parse("0190b5a1-0000-7000-8000-000000000001");
    private static readonly Guid Politics = Guid.Parse("0190b5a1-0000-7000-8000-000000000002");

    /// <summary>The modules behind the gateway: what each address answers; anything else is 404.</summary>
    private sealed class Gateway : HttpMessageHandler
    {
        public Dictionary<string, (HttpStatusCode Status, string Body)> Answers { get; } = new(StringComparer.Ordinal);
        public List<string> Asked { get; } = [];

        public void Answer(string url, object body) => Answers[url] = (HttpStatusCode.OK, JsonSerializer.Serialize(body, JsonSerializerOptions.Web));
        public void Refuse(string url, HttpStatusCode status) => Answers[url] = (status, "");

        public WorkflowReader Reader(string language = "en") =>
            new(new HttpClient(this) { BaseAddress = new Uri("http://gateway.localhost/") }, language);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!.PathAndQuery.TrimStart('/');
            lock (Asked) Asked.Add(url);
            request.Method.ShouldBe(HttpMethod.Get); // the panel only reads
            var (status, body) = Answers.GetValueOrDefault(url, (HttpStatusCode.NotFound, ""));
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    private static object Timeline(bool diagram = false) => new
    {
        runId = "run-1", status = "waiting", startedAt = "2026-11-30T09:00:00+00:00", finishedAt = (string?)null,
        steps = new[]
        {
            new
            {
                name = (string?)null, type = "SoftSquare.Newsroom.AskToHandIn", kind = "Ask the writer to hand in", status = "waiting",
                startedAt = "2026-11-30T09:00:00+00:00", completedAt = (string?)null, dueAt = (string?)"2026-11-30T19:00:00+00:00"
            }
        },
        truncated = false, endsAt = "2026-12-01T09:00:00+00:00", diagram,
        // Not approved, and the panel has nowhere to keep them even if a later Elsa sent them.
        waitingFor = "someone", answers = new[] { "returned" }, faultReason = "boom"
    };

    private static object ProjectAnswer(string? press = "press-a") => new
    {
        items = new[]
        {
            new
            {
                id = Project, state = "InProduction", postKind = "post.news", sectionId = Politics,
                sectionPath = $"/{News}/{Politics}/", proposalUnitId = News, proposalUnitPath = $"/{News}/",
                approvedBy = "0123456789abcdef", approvalNumber = 1, stateReason = (string?)null,
                updatedAt = "2026-11-30T08:00:00+00:00", pressId = press, workflowDefinitionId = press is null ? null : "newsroom-post",
                workflowDefinitionVersion = press is null ? (int?)null : 3, workflowName = "News story", workflowNameAr = "قصة خبرية"
            }
        }
    };

    private static Gateway Everything()
    {
        var gateway = new Gateway();
        gateway.Answer(WorkflowReader.PostUrl(7), new { id = 7, runId = "run-1" });
        gateway.Answer(WorkflowReader.TimelineUrl(7, "run-1"), Timeline());
        gateway.Answer(WorkflowReader.ProjectsUrl(7), ProjectAnswer());
        gateway.Answer(WorkflowReader.UnitsUrl, new[]
        {
            new { id = News, path = $"/{News}/", nameEn = "News", nameAr = "الأخبار" },
            new { id = Politics, path = $"/{News}/{Politics}/", nameEn = "Politics", nameAr = "السياسة" }
        });
        gateway.Answer($"{WorkflowReader.UnitsUrl}/{News}/members", new[] { new { subject = "0123456789abcdef", displayName = "Mona" } });
        gateway.Answer($"{WorkflowReader.UnitsUrl}/{Politics}/members", Array.Empty<object>());
        gateway.Answer(WorkflowReader.KindsUrl, new[] { new { key = "post.news", title = "News story" } });
        return gateway;
    }

    [Fact]
    public async Task The_timeline_is_asked_for_as_the_posts_run()
    {
        var gateway = Everything();

        var read = await gateway.Reader().ReadAsync(7, Ct);

        gateway.Asked.ShouldContain("api/elsa/runs/run-1/timeline?record=content:post:7");
        read.Run.ShouldBe(RunAnswer.Shown);
        var step = read.Timeline.ShouldNotBeNull().Steps.ShouldHaveSingleItem();
        step.DueAt.ShouldBe(new DateTimeOffset(2026, 11, 30, 19, 0, 0, TimeSpan.Zero));
        read.Timeline.EndsAt.ShouldBe(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));
        read.Timeline.Diagram.ShouldBeFalse();
    }

    /// <summary>The approved list: showing anything more needs a new yes, so a new member has to change this test.</summary>
    [Fact]
    public void The_panel_declares_only_the_approved_members()
    {
        static string[] Members<T>() => typeof(T).GetProperties().Select(p => p.Name).Order(StringComparer.Ordinal).ToArray();

        Members<WorkflowTimeline>().ShouldBe(
            ["Diagram", "EndsAt", "FinishedAt", "RunId", "StartedAt", "Status", "Steps", "Truncated"]);
        Members<WorkflowStep>().ShouldBe(["CompletedAt", "DueAt", "Kind", "Name", "StartedAt", "Status", "Type"]);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task Nothing_of_a_run_is_asked_for_a_post_content_does_not_show(HttpStatusCode refusal)
    {
        var gateway = Everything();
        gateway.Refuse(WorkflowReader.PostUrl(7), refusal);
        gateway.Refuse(WorkflowReader.ProjectsUrl(7), refusal);

        var read = await gateway.Reader().ReadAsync(7, Ct);

        read.ShouldBe(new WorkflowSnapshot(RunAnswer.PostHidden));
        gateway.Asked.ShouldNotContain(url => url.StartsWith("api/elsa/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_post_with_no_run_asks_elsa_nothing()
    {
        var gateway = Everything();
        gateway.Answer(WorkflowReader.PostUrl(7), new { id = 7, runId = (string?)null });

        var read = await gateway.Reader().ReadAsync(7, Ct);

        read.Run.ShouldBe(RunAnswer.NoRun);
        read.Timeline.ShouldBeNull();
        gateway.Asked.ShouldNotContain(url => url.StartsWith("api/elsa/", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, RunAnswer.Unavailable)]
    [InlineData(HttpStatusCode.Forbidden, RunAnswer.Unavailable)]
    [InlineData(HttpStatusCode.InternalServerError, RunAnswer.Failed)]
    [InlineData(HttpStatusCode.ServiceUnavailable, RunAnswer.Failed)]
    public async Task A_refused_timeline_is_told_apart_from_a_failed_one(HttpStatusCode status, RunAnswer expected)
    {
        var gateway = Everything();
        gateway.Refuse(WorkflowReader.TimelineUrl(7, "run-1"), status);

        var read = await gateway.Reader().ReadAsync(7, Ct);

        read.Run.ShouldBe(expected);
        read.Timeline.ShouldBeNull();
        read.FailedStatus.ShouldBe(expected == RunAnswer.Failed ? (int)status : 0);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task Whoever_newsroom_gives_no_project_gets_no_header_and_still_the_timeline(HttpStatusCode refusal)
    {
        var gateway = Everything();
        gateway.Refuse(WorkflowReader.ProjectsUrl(7), refusal);

        var read = await gateway.Reader().ReadAsync(7, Ct);

        read.Header.ShouldBeNull();
        read.Run.ShouldBe(RunAnswer.Shown);
        gateway.Asked.ShouldNotContain(url => url.StartsWith("api/organization/", StringComparison.Ordinal));
        gateway.Asked.ShouldNotContain(url => url.StartsWith("api/newsroom/projects/", StringComparison.Ordinal));
    }

    /// <summary>A deployment without NewsRoom (the publish gate says so): its projects are not asked for, the timeline still is.</summary>
    [Fact]
    public async Task Without_newsroom_its_projects_are_not_asked_for()
    {
        var gateway = Everything();

        var read = await gateway.Reader().ReadAsync(7, Ct, newsRoom: false);

        read.Header.ShouldBeNull();
        read.Run.ShouldBe(RunAnswer.Shown);
        gateway.Asked.ShouldNotContain(url => url.StartsWith("api/newsroom/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_empty_list_of_projects_gives_no_header()
    {
        var gateway = Everything();
        gateway.Answer(WorkflowReader.ProjectsUrl(7), new { items = Array.Empty<object>() });

        (await gateway.Reader().ReadAsync(7, Ct)).Header.ShouldBeNull();
    }

    [Theory]
    [InlineData("en", "News / Politics")]
    [InlineData("ar", "الأخبار / السياسة")]
    public async Task The_header_names_the_section_the_kind_and_who_approved(string language, string section)
    {
        var gateway = Everything();

        var header = (await gateway.Reader(language).ReadAsync(7, Ct)).Header.ShouldNotBeNull();

        (header.SectionName, header.ApprovedByName, header.PostKindName).ShouldBe((section, "Mona", "News story"));
        // A project whose workflow was chosen at approval has no binding to ask for.
        gateway.Asked.ShouldNotContain(WorkflowReader.BindingUrl(Project));
    }

    [Fact]
    public async Task Names_the_caller_may_not_read_show_as_ids()
    {
        var gateway = Everything();
        gateway.Refuse(WorkflowReader.UnitsUrl, HttpStatusCode.Forbidden);
        gateway.Refuse($"{WorkflowReader.UnitsUrl}/{News}/members", HttpStatusCode.Forbidden);
        gateway.Refuse(WorkflowReader.KindsUrl, HttpStatusCode.Forbidden);

        var header = (await gateway.Reader().ReadAsync(7, Ct)).Header.ShouldNotBeNull();

        (header.SectionName, header.ApprovedByName, header.PostKindName)
            .ShouldBe((Politics.ToString("N")[..8], "01234567", "post.news"));
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, BindingState.Bound)]
    [InlineData(HttpStatusCode.Conflict, BindingState.Unbound)]
    [InlineData(HttpStatusCode.InternalServerError, BindingState.Unreadable)]
    public async Task An_older_project_shows_its_units_binding(HttpStatusCode status, BindingState expected)
    {
        var gateway = Everything();
        gateway.Answer(WorkflowReader.ProjectsUrl(7), ProjectAnswer(press: null));
        if (status == HttpStatusCode.OK)
            gateway.Answer(WorkflowReader.BindingUrl(Project), new { definitionId = "old-flow", definitionVersion = (int?)null, boundUnitId = News });
        else gateway.Refuse(WorkflowReader.BindingUrl(Project), status);

        var header = (await gateway.Reader().ReadAsync(7, Ct)).Header.ShouldNotBeNull();

        header.BindingState.ShouldBe(expected);
        header.BoundOnName.ShouldBe(expected == BindingState.Bound ? "News" : null);
    }

    [Fact]
    public void A_built_in_step_reads_in_the_ui_language_and_an_unknown_one_keeps_elsas_name()
    {
        var before = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = new CultureInfo("ar");
            Step("SoftSquare.Newsroom.AskToHandIn", "Ask the writer to hand in").ShouldBe("طلب التسليم من الكاتب");
            Step("Platform.AskUser", "Ask user").ShouldBe("سؤال مستخدم");
            Step("Another.Module.Activity", "Another activity").ShouldBe("Another activity");
            Step(null, "Older answer").ShouldBe("Older answer");
            WorkflowText.Status("faulted").ShouldBe("أخفق");
            CultureInfo.CurrentUICulture = new CultureInfo("en");
            Step("SoftSquare.Newsroom.RunPublishWhenDue", "Run publish when due").ShouldBe("Publish when due");
        }
        finally { CultureInfo.CurrentUICulture = before; }

        static string Step(string? type, string kind) =>
            WorkflowText.Kind(new WorkflowStep(null, type, kind, "completed", DateTimeOffset.UnixEpoch, null));
    }

    [Theory]
    [InlineData("en-US", "en")]
    [InlineData("ar", "ar")]
    public void The_viewer_opens_read_only_in_the_posts_tenant_and_the_ui_language(string language, string culture)
    {
        var address = WorkflowRunViewer.Address(new Uri("http://gateway.localhost/"), "a b&c", "run-1", language);

        address.ShouldNotBeNull().AbsoluteUri.ShouldBe(
            $"http://gateway.localhost/studio/elsa/workflows/instances/run-1/view?tenant=a%20b%26c&viewer=1&culture={culture}");
        var frame = WorkflowRunViewer.Frame(address, "Run \"1\" <b>");
        frame.ShouldContain("&amp;viewer=1&amp;culture=");
        frame.ShouldContain("title=\"Run &quot;1&quot; &lt;b&gt;\"");
        frame.ShouldNotContain("token");
    }

    [Theory]
    [InlineData("")]
    [InlineData("..")]
    [InlineData("a/b")]
    [InlineData("a?b=c")]
    [InlineData("a b")]
    public void No_viewer_address_is_made_of_what_is_not_a_run_id(string run) =>
        WorkflowRunViewer.Address(new Uri("http://gateway.localhost/"), "t", run, "en").ShouldBeNull();
}
