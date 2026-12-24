using System.Globalization;
using Bunit;
using soft.square.net.Module.ContentDesigner.Panels;
using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.ModularBlazor.Abstractions.MudTail;
using StudioProblem = soft.square.net.Module.ContentDesigner.Studio.StudioProblem;
using System.Net;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using soft.square.net.ModularBlazor.Abstractions.Shell;
using soft.square.net.Share.All;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;
using RenderBlock = soft.square.net.ContentDesigner.Rendering.Model.RenderBlock;
using RenderDocument = soft.square.net.ContentDesigner.Rendering.Model.RenderDocument;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>
/// The Writer workspace (Studio layout plan, S4): its panes, the task rail's states, the "Ready to send" checklist over the
/// studio's problems, the locked layout shown read only, the inline Add block and the format bar's commands.
/// </summary>
public sealed class WriterWorkspaceTests : BunitContext
{
    private const int PostId = 7;
    private readonly CultureInfo _culture = CultureInfo.CurrentUICulture;
    private readonly List<string> _toasts = [];

    public WriterWorkspaceTests()
    {
        CultureInfo.CurrentUICulture = new CultureInfo("ar");
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<IPageContext>(new Context());
        Services.AddSingleton(NSubstitute.Substitute.For<IModuleDialogs>());
        Services.AddSingleton(sp => new MudTailRuntime(sp.GetRequiredService<Microsoft.JSInterop.IJSRuntime>()));
    }

    protected override ValueTask DisposeAsyncCore()
    {
        CultureInfo.CurrentUICulture = _culture;
        return base.DisposeAsyncCore();
    }

    private sealed class Context : IPageContext
    {
        public IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>();
        public string? Get(string key) => null;
        public void Set(string key, string value) { }
        public void Clear(string key) { }
#pragma warning disable CS0067
        public event Action? Changed;
#pragma warning restore CS0067
    }

    private static ContributionContext Open() => new("contentdesigner.pane", StudioKeys.Post, PostId.ToString(CultureInfo.InvariantCulture));

    private sealed class Cleanup(Action action) : IDisposable { public void Dispose() => action(); }

    // ───────────── the workspace's panes ─────────────

    private static ShellContribution Pane(string local, bool document = false, string area = DockPanelAreas.Right) =>
        new("cd:" + local, ShellContributionKinds.DockPanel, local, "X") { ForStudio = StudioKeys.Studio, Document = document, Area = area };

    private static readonly ShellContribution[] Every =
    [
        Pane("canvas", true), Pane("output", true), Pane("contents", area: DockPanelAreas.Left), Pane("structure", area: DockPanelAreas.Left),
        Pane("templates", area: DockPanelAreas.Left), Pane("toolbox"), Pane("properties"), Pane("problems", area: DockPanelAreas.Bottom),
        Pane("activity", area: DockPanelAreas.Bottom), Pane("workflow"), Pane("history"), Pane("jsonld"), Pane("formats"), Pane("ai"),
        Pane(WriterPanes.TaskRail, area: DockPanelAreas.Left), Pane(WriterPanes.Checklist)
    ];

    private static List<string> Locals(IEnumerable<PlacedPane> panes, PanePlace? place = null) =>
        [.. panes.Where(p => place is null || p.Place == place).Select(p => StudioWorkspaces.LocalId(p.Pane.Id))];

    [Fact]
    public void The_writer_gets_a_focus_canvas_with_a_task_rail_and_a_checklist_only()
    {
        var placed = StudioWorkspaces.Catalog(StudioWorkspaces.Writer, Every, new StudioGrants(false, false, false, false, false));

        Locals(placed, PanePlace.Document).ShouldBe(["canvas"]);
        Locals(placed, PanePlace.Left).ShouldBe([WriterPanes.TaskRail, "contents"], ignoreOrder: true);
        Locals(placed, PanePlace.Right).ShouldContain(WriterPanes.Checklist);
        // Not offered to a writer, whatever the grants: structure, the blocks palette, the generated output, formats, templates, full problems.
        Locals(placed).ShouldNotContain("structure");
        foreach (var hidden in new[] { "toolbox", "output", "jsonld", "formats", "templates", "problems" }) Locals(placed).ShouldNotContain(hidden);
    }

    [Fact]
    public void A_pane_the_writer_may_not_use_never_leaks_through_the_merge_catalog()
    {
        var all = new StudioGrants(true, true, true, true, true); // even a user with every grant, choosing the Writer workspace
        var merge = StudioWorkspaces.MergeCatalog(StudioWorkspaces.Catalog(StudioWorkspaces.Writer, Every, all)).Select(p => StudioWorkspaces.LocalId(p.Key)).ToList();

        merge.ShouldNotContain("structure");
        merge.ShouldNotContain("toolbox");
        merge.ShouldNotContain("jsonld");
        merge.ShouldContain(WriterPanes.TaskRail);
    }

    [Theory]
    [InlineData(StudioWorkspaces.Editor)]
    [InlineData(StudioWorkspaces.Designer)]
    [InlineData(StudioWorkspaces.Admin)]
    public void The_other_workspaces_do_not_offer_the_writers_own_panes(string workspace)
    {
        var placed = StudioWorkspaces.Catalog(workspace, Every, new StudioGrants(true, true, true, true, true));

        Locals(placed).ShouldNotContain(WriterPanes.TaskRail);
        Locals(placed).ShouldNotContain(WriterPanes.Checklist);
        Locals(placed).ShouldContain("canvas");
    }

    [Fact]
    public void The_writers_layout_has_its_own_default_with_the_rail_on_the_start_side()
    {
        var placed = StudioWorkspaces.Catalog(StudioWorkspaces.Writer, Every, new StudioGrants(false, false, false, false, false));
        var json = JsonSerializer.Serialize(StudioWorkspaces.DefaultLayout(placed));

        json.IndexOf("taskrail", StringComparison.Ordinal).ShouldBeLessThan(json.IndexOf("canvas", StringComparison.Ordinal));
        json.ShouldNotContain("structure");
    }

    [Fact]
    public void The_writers_start_group_opens_on_the_task_rail_even_when_contents_comes_first_in_the_catalog()
    {
        // S7 W1: the catalog lists Contents before the rail; the group must still open on the rail.
        var placed = StudioWorkspaces.Catalog(StudioWorkspaces.Writer, Every, new StudioGrants(false, false, false, false, false));
        var root = JsonDocument.Parse(JsonSerializer.Serialize(StudioWorkspaces.DefaultLayout(placed))).RootElement.GetProperty("root");

        var start = root.GetProperty("children").EnumerateArray().First();
        var panels = start.GetProperty("panels").EnumerateArray().Select(p => p.GetProperty("key").GetString()!).ToList();
        StudioWorkspaces.LocalId(panels[0]).ShouldBe(WriterPanes.TaskRail);
        start.GetProperty("activeId").GetString().ShouldBe(panels[0]);
    }

    // ───────────── the task rail ─────────────

    private static readonly JsonElement Empty = JsonDocument.Parse("{}").RootElement;
    private static JsonElement J(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static RenderBlock Block(string id, string field, string json = "{}", params RenderBlock[] children) =>
        new(id, "n-" + id, field, 1, J(json), Empty, children.Length == 0 ? null : children);

    private static RenderDocument Doc(string headline, params RenderBlock[] contents) =>
        new("post.news", "ar", "منشور", J($$"""{ "headline": "{{headline}}" }"""), contents);

    private static DViews PlacedViews(params string[] parts) => new(
        new DView([new DRegion("main", "Section")], [.. parts.Select((p, i) => new DPlacement(p, "main", i))]),
        DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile));

    private static StudioProblem Problem(ProblemSeverity severity, string message, string? nodeId = null, string path = "", string code = "content") =>
        new(new DesignProblem { Severity = severity, Code = code, Path = path, Message = message, NodeId = nodeId }, null, nodeId, message);

    private static WriterTask Step(IReadOnlyList<WriterTask> tasks, string id) => tasks.Single(t => t.Id == id);

    [Fact]
    public void The_headline_step_waits_for_a_required_summary()
    {
        var doc = Doc("عنوان");
        string[] required = ["headline", "description"];

        Step(WriterTasks.Build(doc, PlacedViews("prop:headline"), [], false, false, required), WriterTasks.Headline).State.ShouldBe(WriterTaskState.Todo);
        Step(WriterTasks.Build(doc, PlacedViews("prop:headline"), [], false, false), WriterTasks.Headline).State.ShouldBe(WriterTaskState.Done);

        var withSummary = new RenderDocument("post.news", "ar", "منشور", J("""{ "headline": "عنوان", "description": "ملخص" }"""), []);
        Step(WriterTasks.Build(withSummary, PlacedViews("prop:headline"), [], false, false, required), WriterTasks.Headline).State.ShouldBe(WriterTaskState.Done);

        // A required list of texts (post.news's author) is there when one of them is written.
        RenderDocument By(string authors) => new("post.news", "ar", "منشور", J($$"""{ "headline": "عنوان", "author": {{authors}} }"""), []);
        Step(WriterTasks.Build(By("""["سلمى"]"""), PlacedViews("prop:headline"), [], false, false, ["headline", "author"]), WriterTasks.Headline).State.ShouldBe(WriterTaskState.Done);
        Step(WriterTasks.Build(By("""[""]"""), PlacedViews("prop:headline"), [], false, false, ["headline", "author"]), WriterTasks.Headline).State.ShouldBe(WriterTaskState.Todo);
    }

    [Fact]
    public void The_task_rail_follows_the_post_and_has_the_steps_in_order()
    {
        var empty = WriterTasks.Build(Doc(""), PlacedViews("prop:headline"), [], false, false);

        empty.Select(t => t.Id).ShouldBe(WriterTasks.Order);
        Step(empty, WriterTasks.Headline).State.ShouldBe(WriterTaskState.Todo);
        Step(empty, WriterTasks.Body).State.ShouldBe(WriterTaskState.Todo);
        Step(empty, WriterTasks.Media).State.ShouldBe(WriterTaskState.Optional);
        Step(empty, WriterTasks.Seo).State.ShouldBe(WriterTaskState.Todo);
        Step(empty, WriterTasks.Ready).State.ShouldBe(WriterTaskState.Todo);

        var written = Doc("عنوان", Block("body", "block.body", "{}", Block("p1", "block.paragraph", """{ "text": "<p>نص</p>" }""")),
            Block("img", "block.image"));
        var done = WriterTasks.Build(written, PlacedViews("prop:headline"), [], checkedOnce: true, stale: false);
        Step(done, WriterTasks.Headline).State.ShouldBe(WriterTaskState.Done);
        Step(done, WriterTasks.Body).State.ShouldBe(WriterTaskState.Done);
        Step(done, WriterTasks.Media).State.ShouldBe(WriterTaskState.Done);
        Step(done, WriterTasks.Seo).State.ShouldBe(WriterTaskState.Done);
        Step(done, WriterTasks.Ready).State.ShouldBe(WriterTaskState.Done);
    }

    [Fact]
    public void A_problem_makes_its_step_need_attention_and_jumps_to_the_part()
    {
        var doc = Doc("عنوان", Block("body", "block.body", "{}", Block("p1", "block.paragraph", """{ "text": "نص" }""")), Block("img", "block.image"));
        var problems = new[]
        {
            Problem(ProblemSeverity.Error, "alt text is missing", nodeId: "n-img"),
            Problem(ProblemSeverity.Warning, "too long", nodeId: "n-p1"),
            Problem(ProblemSeverity.Warning, "no meta description", code: "seo.description")
        };
        var tasks = WriterTasks.Build(doc, PlacedViews("prop:headline"), problems, true, false);

        var media = Step(tasks, WriterTasks.Media);
        media.State.ShouldBe(WriterTaskState.Attention);
        media.Errors.ShouldBe(1);
        media.Part.ShouldBe("content:img");
        Step(tasks, WriterTasks.Body).Warnings.ShouldBe(1);
        Step(tasks, WriterTasks.Body).State.ShouldBe(WriterTaskState.Attention);
        Step(tasks, WriterTasks.Seo).State.ShouldBe(WriterTaskState.Attention);
        Step(tasks, WriterTasks.Seo).Pane.ShouldBe("seo");
        Step(tasks, WriterTasks.Ready).State.ShouldBe(WriterTaskState.Attention); // an error blocks
    }

    [Fact]
    public void Ready_to_send_needs_a_fresh_check_without_errors()
    {
        var doc = Doc("عنوان");
        var warning = new[] { Problem(ProblemSeverity.Warning, "w") };

        Step(WriterTasks.Build(doc, PlacedViews(), warning, true, false), WriterTasks.Ready).State.ShouldBe(WriterTaskState.Done); // advisory does not block
        Step(WriterTasks.Build(doc, PlacedViews(), [], true, true), WriterTasks.Ready).State.ShouldBe(WriterTaskState.Todo); // out of date
        Step(WriterTasks.Build(doc, PlacedViews(), [], false, false), WriterTasks.Ready).State.ShouldBe(WriterTaskState.Todo); // never checked
    }

    // ───────────── the checklist ─────────────

    [Fact]
    public void The_checklist_puts_blocking_lines_first_and_gives_fix_links_to_the_parts()
    {
        var doc = Doc("عنوان", Block("img", "block.image"));
        var list = WriterChecklist.Build(
            [Problem(ProblemSeverity.Warning, "advice"), Problem(ProblemSeverity.Error, "blocks", nodeId: "n-img"),
             Problem(ProblemSeverity.Error, "whole design", path: "/mobile")],
            PlacedViews("prop:headline"), doc, true, false);

        list.Items.Select(i => i.Blocking).ShouldBe([true, true, false]);
        list.Blocking.ShouldBe(2);
        list.Advisory.ShouldBe(1);
        list.Ready.ShouldBeFalse();
        var fix = list.Items.Single(i => i.Message == "blocks");
        fix.CanFix.ShouldBeTrue();
        fix.Target!.Id.ShouldBe("content:img");
        list.Items.Single(i => i.Message == "advice").CanFix.ShouldBeFalse(); // points at no part: no jump
    }

    [Fact]
    public void The_checklist_is_ready_only_when_checked_fresh_and_nothing_blocks()
    {
        var doc = Doc("x");
        WriterChecklist.Build([Problem(ProblemSeverity.Warning, "w")], null, doc, true, false).Ready.ShouldBeTrue();
        WriterChecklist.Build([], null, doc, true, true).Ready.ShouldBeFalse();
        WriterChecklist.Build([], null, doc, false, false).Ready.ShouldBeFalse();
    }

    // ───────────── the format bar ─────────────

    [Fact]
    public void The_format_bar_follows_the_rich_text_right()
    {
        var full = WriterFormat.Buttons("full", postLocked: false);
        full.Select(b => b.Command).ShouldBe([FormatCommand.Bold, FormatCommand.Italic, FormatCommand.Link, FormatCommand.Heading2, FormatCommand.Heading3, FormatCommand.List]);
        full.ShouldAllBe(b => b.Enabled);

        var basic = WriterFormat.Buttons("basic", false);
        basic.Where(b => b.Enabled).Select(b => b.Command).ShouldBe([FormatCommand.Bold, FormatCommand.Italic]);
        basic.Single(b => b.Command == FormatCommand.Link).Why.ShouldNotBeNullOrEmpty();

        WriterFormat.Buttons("none", false).ShouldAllBe(b => !b.Enabled && b.Why != null);
        WriterFormat.Buttons("full", postLocked: true).ShouldAllBe(b => !b.Enabled);
    }

    [Fact]
    public void The_format_bar_applies_all_but_the_link_in_place()
    {
        WriterFormat.InPlaceName(FormatCommand.Bold).ShouldBe("bold");
        WriterFormat.InPlaceName(FormatCommand.Italic).ShouldBe("italic");
        WriterFormat.InPlaceName(FormatCommand.Heading2).ShouldBe("h2");
        WriterFormat.InPlaceName(FormatCommand.Heading3).ShouldBe("h3");
        WriterFormat.InPlaceName(FormatCommand.List).ShouldBe("list");
        WriterFormat.InPlaceName(FormatCommand.Link).ShouldBeNull(); // asks for an address: the editor
    }

    [Fact]
    public void An_acting_pick_is_kept_per_person()
    {
        StudioWorkspaces.ActingKey("k", "u1").ShouldNotBe(StudioWorkspaces.ActingKey("k", "u2"));
        StudioWorkspaces.ActingKey("k", null).ShouldBe("k");
    }

    [Fact]
    public void The_format_bar_uses_lucide_icons_the_studio_knows()
    {
        foreach (var button in WriterFormat.Buttons("full", false))
            LucideIcons.ExtraMarkup.Keys.Concat(["bold", "link"]).ShouldContain(button.Icon);
    }

    // ───────────── the session: locked layout, inline add ─────────────

    private sealed class Api(bool structure, string[] placed) : HttpMessageHandler
    {
        public List<string> Saved { get; } = [];
        public HttpStatusCode DesignAnswer { get; set; } = HttpStatusCode.OK;

        private object Workspace() => new
        {
            post = new { id = PostId, publicId = "pub", title = "A post", kind = "post.news", kindVersion = 1, version = 1 },
            contents = new object[]
            {
                new { contentId = "img", nodeId = "n-img", fieldKey = "block.image", fieldVersion = 1, stage = "draft" },
                new { contentId = "extra", nodeId = "n-extra", fieldKey = "block.text", fieldVersion = 1, stage = "draft" }
            },
            document = new
            {
                kind = "post.news", title = "A post", culture = "ar", direction = "rtl", root = new { headline = "" },
                contents = new object[]
                {
                    new { id = "img", nodeId = "n-img", fieldKey = "block.image", fieldVersion = 1, content = new { }, style = new { } },
                    new { id = "extra", nodeId = "n-extra", fieldKey = "block.text", fieldVersion = 1, content = new { text = "نص إضافي" }, style = new { } }
                }
            },
            kindValues = Array.Empty<object>(),
            fieldStyles = new { },
            blockFields = new Dictionary<string, object[]>(),
            design = new
            {
                postId = PostId, publicId = "pub", kind = "post.news", version = 1,
                draft = StudioJson.ToApi(new DViews(new DView([new DRegion("main", "Section")], [.. placed.Select((p, i) => new DPlacement(p, "main", i))]),
                    DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile)))
            },
            rights = Rights()
        };

        private object Rights() => new { postId = PostId, canArrange = true, canPublish = true, canStructure = structure };

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/design/check", StringComparison.Ordinal))
                return Task.FromResult(Answer(new
                {
                    valid = false, errors = 1, warnings = 1,
                    problems = new object[]
                    {
                        new { severity = "Error", code = "content", path = "", message = "الصورة بلا نص بديل", nodeId = "n-img" },
                        new { severity = "Warning", code = "seo.description", path = "", message = "لا يوجد وصف" }
                    }
                }));
            if (path.EndsWith("/workspace", StringComparison.Ordinal)) return Task.FromResult(Answer(Workspace()));
            if (path.EndsWith("/rights", StringComparison.Ordinal)) return Task.FromResult(Answer(Rights()));
            if (path.EndsWith("/events", StringComparison.Ordinal)) return Task.FromResult(Answer(new { events = Array.Empty<object>(), last = 0, more = false }));
            if (path.EndsWith("/design", StringComparison.Ordinal) && request.Method == HttpMethod.Put)
            {
                Saved.Add(path);
                return Task.FromResult(DesignAnswer == HttpStatusCode.OK ? Answer(new { }) : new HttpResponseMessage(DesignAnswer)
                    { Content = new StringContent("""{ "status": 403, "detail": "No." }""", System.Text.Encoding.UTF8, "application/json") });
            }
            return Task.FromResult(Answer(Array.Empty<object>()));
        }

        private static HttpResponseMessage Answer(object value) =>
            new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(value, StudioJson.Options), System.Text.Encoding.UTF8, "application/json") };
    }

    private async Task<(StudioSession Session, Api Api)> OpenedAsync(bool structure, params string[] placed)
    {
        var api = new Api(structure, placed);
        var client = new ContentDesignerClient(new HttpClient(api) { BaseAddress = new Uri("http://localhost/") });
        var session = new StudioSession(PostId, () => client, e => e.Message, (text, _) => { _toasts.Add(text); return ValueTask.CompletedTask; });
        (await session.OpenAsync()).ShouldBeTrue(session.Error);
        await session.VerifyRightsAsync(Xunit.TestContext.Current.CancellationToken);
        return (session, api);
    }

    [Fact]
    public async Task The_writers_layout_is_locked_but_a_user_with_structure_is_not()
    {
        var (writer, _) = await OpenedAsync(structure: false, "prop:headline");
        writer.LayoutLocked.ShouldBeFalse(); // only the Writer workspace locks it
        writer.SetWriterWorkspace(true);
        writer.LayoutLocked.ShouldBeTrue();
        writer.LayoutRefused().ShouldBeTrue();
        _toasts.ShouldContain("مقفل من المصمم: لا يمكن تغيير التخطيط هنا.");

        var (designer, _) = await OpenedAsync(structure: true, "prop:headline");
        designer.SetWriterWorkspace(true); // the same workspace, with the right
        designer.LayoutLocked.ShouldBeFalse();
        designer.LayoutRefused().ShouldBeFalse();
        StudioWorkspaces.Pick(new StudioGrants(true, true, true, true, false), null).ShouldBe(StudioWorkspaces.Designer); // and its own workspace is not the Writer's
    }

    [Fact]
    public async Task The_locked_canvas_marks_regions_and_ad_slots_read_only_with_the_reason_and_hides_nothing()
    {
        var css = WriterLock.Css(StudioSession.LockReason);

        css.ShouldContain("region:");
        css.ShouldContain("data-ad-slot");
        css.ShouldContain("مقفل من المصمم");
        css.ShouldNotContain("display: none");
        css.ShouldNotContain("visibility");
        await Task.CompletedTask;
    }

    [Fact]
    public async Task A_writer_adds_one_of_the_posts_unplaced_blocks_inline_without_structure()
    {
        var (session, _) = await OpenedAsync(structure: false, "prop:headline", "content:img");
        session.SetWriterWorkspace(true);

        session.AddableBlocks().Select(b => b.Part).ShouldBe(["content:extra"]);
        (await session.AddWriterBlockAsync("content:extra", "content:img")).ShouldBeTrue();

        DesignEditor.FindPlacement(session.Current!, "content:extra").ShouldNotBeNull();
        session.AddableBlocks().ShouldBeEmpty();
        session.Dirty.ShouldBeTrue();
        _toasts.ShouldNotContain(t => t.Contains("structure"));
    }

    [Fact]
    public async Task Inline_add_takes_only_the_posts_own_content_blocks()
    {
        var (session, _) = await OpenedAsync(structure: false, "prop:headline");

        (await session.AddWriterBlockAsync("new-region:Section", null)).ShouldBeFalse();
        (await session.AddWriterBlockAsync("region:main", null)).ShouldBeFalse();
        _toasts.ShouldContain("يمكن هنا إضافة كتل المنشور نفسه فقط.");
    }

    [Fact]
    public async Task The_add_block_menu_lists_the_unplaced_blocks_and_adds_the_one_picked()
    {
        var (session, _) = await OpenedAsync(structure: false, "prop:headline");
        session.SetWriterWorkspace(true);
        var rendered = Render<WriterAddBlock>(p => p.Add(t => t.Session, session));
        rendered.Markup.ShouldContain("إضافة كتلة");
        rendered.Find("button.cd-writer-add__button").Click();
        rendered.FindAll("[role=menuitem]").Count.ShouldBe(2); // img and extra, none placed yet
        rendered.FindAll("[role=menuitem]")[0].Click();
        _toasts.ShouldBeEmpty();
        DesignEditor.FindPlacement(session.Current!, "content:img").ShouldNotBeNull();
    }

    [Fact]
    public async Task The_add_block_button_shows_only_in_the_writer_workspace()
    {
        var (session, _) = await OpenedAsync(structure: false, "prop:headline");
        session.SetWriterWorkspace(true);
        session.AddableBlocks().ShouldNotBeEmpty();
        Render<WriterAddBlock>(p => p.Add(t => t.Session, session)).Markup.ShouldContain("cd-writer-add");
        Render<WriterAddBlock>(p => p.Add(t => t.Session, new StudioSession(PostId, () => throw new InvalidOperationException(), e => e.Message,
            (_, _) => ValueTask.CompletedTask))).Markup.Trim().ShouldBeEmpty(); // a studio that is not the Writer's draws nothing
    }

    // ───────────── the panes ─────────────

    [Fact]
    public async Task The_task_rail_shows_each_step_with_its_status_in_arabic()
    {
        var (session, _) = await OpenedAsync(structure: false, "prop:headline", "content:img");
        StudioSessions.Add(session);
        using var _ = new Cleanup(() => StudioSessions.Remove(session));

        var cut = Render<WriterTaskRailPanel>(p => p.Add(t => t.Context, Open()));

        cut.FindAll("button.cd-writer-rail__task").Count.ShouldBe(5);
        cut.Find("[data-task=headline]").GetAttribute("data-state").ShouldBe("todo"); // no headline yet
        cut.Find("[data-task=media]").GetAttribute("data-state").ShouldBe("done");
        cut.Markup.ShouldContain("العنوان والملخص");
        cut.Markup.ShouldContain("جاهز للإرسال");
    }

    [Fact]
    public async Task The_checklist_shows_blocking_and_advisory_lines_and_fix_selects_the_part()
    {
        var (session, _) = await OpenedAsync(structure: false, "prop:headline", "content:img");
        await session.CheckAsync();
        StudioSessions.Add(session);
        using var _ = new Cleanup(() => StudioSessions.Remove(session));

        var cut = Render<WriterChecklistPanel>(p => p.Add(t => t.Context, Open()));

        cut.Find("ul[data-kind=blocking]").TextContent.ShouldContain("الصورة بلا نص بديل");
        cut.Find("ul[data-kind=advisory]").TextContent.ShouldContain("لا يوجد وصف");
        cut.Markup.ShouldContain("يجب إصلاحه قبل الإرسال");
        cut.Markup.ShouldContain("يستحق النظر");
        cut.Find("[data-state=blocked]").TextContent.ShouldContain("١"); // Arabic-Indic digits
        var fix = cut.FindAll("button.cd-writer-checklist__fix");
        fix.Count.ShouldBe(1); // the advisory line points at no part
        fix[0].Click();
        session.Selected.ShouldBe("content:img");
    }

    [Fact]
    public async Task The_publish_summary_says_when_the_post_is_ready()
    {
        var (session, _) = await OpenedAsync(structure: false, "prop:headline");

        var cut = Render<WriterReadySummary>(p => p.Add(t => t.Session, session));
        cut.Find("[data-state]").GetAttribute("data-state").ShouldBe("unchecked");
        await session.CheckAsync();
        cut.Render(); // the summary reads the session each time it renders
        Render<WriterReadySummary>(p => p.Add(t => t.Session, session)).Find("[data-state]").GetAttribute("data-state").ShouldBe("blocked");
    }

    // ───────────── the Writer screen (studio design v1) ─────────────

    private sealed class PostContext : IPageContext
    {
        public IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>();
        public string? Get(string key) => key == StudioKeys.Post ? PostId.ToString(CultureInfo.InvariantCulture) : null;
        public void Set(string key, string value) { }
        public void Clear(string key) { }
#pragma warning disable CS0067
        public event Action? Changed;
#pragma warning restore CS0067
    }

    [Fact]
    public async Task The_writer_screen_offers_a_tab_only_for_the_panes_it_has_and_says_the_layout_is_the_desks()
    {
        var (session, _) = await OpenedAsync(structure: false, "prop:headline");
        session.SetWriterWorkspace(true);
        StudioSessions.Add(session);
        using var _ = new Cleanup(() => StudioSessions.Remove(session));
        Services.AddSingleton<IPageContext>(new PostContext());
        ComponentFactories.AddStub<CanvasPanel>();
        var picked = new List<string>();

        var cut = Render<WriterShell>(p => p
            .Add(s => s.Panes, [new PlacedPane(Pane("contents"), PanePlace.Left), new PlacedPane(Pane("properties"), PanePlace.Right),
                new PlacedPane(Pane(WriterPanes.TaskRail), PanePlace.Left), new PlacedPane(Pane(WriterPanes.Checklist), PanePlace.Right)])
            .Add(s => s.OnTab, picked.Add));

        cut.FindAll("[data-writer-tab]").Select(b => b.GetAttribute("data-writer-tab")).ShouldBe([WriterTabs.Write, WriterTabs.Add, WriterTabs.Media]);
        cut.Find("[data-ready-count]").TextContent.ShouldContain("من");
        cut.FindAll("button.cd-writer-rail__task").Count.ShouldBe(5);
        cut.Find("[data-writer-lock]").TextContent.ShouldContain("تصميم المكتب");

        cut.Find("[data-writer-tab=add]").Click();
        picked.ShouldBe([WriterTabs.Add]);
        cut.Render(p => p.Add(s => s.Tab, WriterTabs.Add));
        cut.FindAll("[data-add-part]").Count.ShouldBe(session.AddableBlocks().Count);

        // A tab whose pane is not offered falls back to Write.
        cut.Render(p => p.Add(s => s.Tab, WriterTabs.Ai));
        cut.Find("[data-writer-side]").GetAttribute("data-writer-side").ShouldBe(WriterTabs.Write);
    }

    [Fact]
    public async Task The_selected_blocks_properties_stand_in_a_card_that_grows_with_them()
    {
        var (session, _) = await OpenedAsync(structure: false, "prop:headline");
        session.SetWriterWorkspace(true);
        session.Select("prop:headline");
        StudioSessions.Add(session);
        using var _ = new Cleanup(() => StudioSessions.Remove(session));
        Services.AddSingleton<IPageContext>(new PostContext());
        var http = NSubstitute.Substitute.For<IHttpClientFactory>();
        NSubstitute.SubstituteExtensions.Returns(http.CreateClient(NSubstitute.Arg.Any<string>()), _ => new HttpClient { BaseAddress = new Uri("http://localhost/") });
        Services.AddSingleton(http);
        ComponentFactories.AddStub<CanvasPanel>();

        var cut = Render<WriterShell>(p => p.Add(s => s.Panes, [new PlacedPane(Pane("properties"), PanePlace.Right)]));

        // The grid's body is laid over its frame, which only a dock pane gives a height. In the Writer's card the same markup
        // must take its own height (contentdesigner.css), or the values form and its editor are there but 0 px high.
        cut.FindAll(".cd-writer__side > .cd-writer__card[data-writer-selection] .cd-pg > .cd-pg__frame > .cd-pg__body").Count.ShouldBe(1);
        var css = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Module.ContentDesigner", "wwwroot", "contentdesigner.css"));
        css.ShouldContain(".cd-writer__card .cd-pg { height: auto; }");
        css.ShouldContain(".cd-writer__card .cd-pg__frame { flex: none; }");
        css.ShouldContain(".cd-writer__card .cd-pg__body { position: static; overflow: visible; }");
        // The dock pane's grid still fills the pane and scrolls inside it.
        css.ShouldContain(".cd-pg__body { position: absolute; inset: 0; overflow: auto; }");
    }

    [Fact]
    public void The_dark_format_bar_has_light_icons_where_the_theme_names_no_dark_text_colour()
    {
        var css = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Module.ContentDesigner", "wwwroot", "contentdesigner.css"));

        // MudTail defines --mud-palette-dark but not --mud-palette-dark-text: without a colour of its own the bar's icons take
        // the page's dark text colour.
        css.ShouldContain(".cd-studio--new .cd-writer-format { background: var(--mud-palette-dark, #0f172a); color: var(--mud-palette-dark-text, #fff);");
        css.ShouldNotContain("var(--mud-palette-dark-text)");
        // The 2 and 3 of the heading buttons too: they are all that tells the two apart.
        css.ShouldContain(".cd-studio--new .cd-writer-format button small { color: inherit; }");
        // Hover and keyboard focus show on the dark bar in both themes.
        css.ShouldContain(".cd-studio--new .cd-writer-format button:focus-visible { background: color-mix(in srgb, currentColor 20%, transparent); }");
    }
}
