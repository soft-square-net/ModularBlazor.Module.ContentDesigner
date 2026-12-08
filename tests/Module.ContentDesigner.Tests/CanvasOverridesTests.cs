using System.Net;
using System.Text.Json.Nodes;
using soft.square.net.DynamicFields.Rendering.Model;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;
using JsonObject = System.Text.Json.Nodes.JsonObject;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>
/// SEO rollout wave 7a, the canvas toolbar: a placement's overrides per view (the block's and its display's nodes'), how
/// the canvas shows them, and "Save to display draft".
/// </summary>
public class CanvasOverridesTests
{
    private const string Image = "content:img";
    private const string Body = "body";

    /// <summary>Mobile has its own design; Tablet and Desktop inherit it; AMP has its own copy.</summary>
    private static DViews Sample()
    {
        var mobile = new DView([new DRegion(Body, "Section")], [new DPlacement("prop:headline", Body, 0), new DPlacement(Image, Body, 1)]);
        return new DViews(mobile, DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile), mobile);
    }

    private static DPlacement In(DViews views, string view, string part = Image) => DesignEditor.FindPlacement(DesignEditor.Resolve(views, view), part)!;

    // ───────────── the edits ─────────────

    [Fact]
    public void A_node_override_is_set_in_the_view_being_edited_and_the_views_inheriting_it_follow()
    {
        var views = DesignEditor.SetOverride(Sample(), Views.Mobile, new OverrideTarget(Image, "caption"), "tone", "muted");

        In(views, Views.Mobile).NodeOf("caption")!.Tokens!["tone"].ShouldBe("muted");
        In(views, Views.Desktop).NodeOf("caption")!.Tokens!["tone"].ShouldBe("muted"); // inherits Mobile
        In(views, Views.Amp).NodeOf("caption").ShouldBeNull(); // a design of its own
    }

    [Fact]
    public void An_override_in_a_view_that_inherits_gives_it_its_own_copy()
    {
        var views = DesignEditor.SetOverride(Sample(), Views.Tablet, new OverrideTarget(Image, "caption"), "weight", "bold");

        views.Tablet.Inherits.ShouldBeFalse();
        In(views, Views.Tablet).NodeOf("caption")!.Tokens!["weight"].ShouldBe("bold");
        In(views, Views.Mobile).NodeOf("caption").ShouldBeNull();
    }

    [Fact]
    public void All_views_sets_it_in_every_view_with_a_design_of_its_own()
    {
        var views = DesignEditor.SetOverride(Sample(), Views.Tablet, new OverrideTarget(Image), "foreground", "accent", allViews: true);

        foreach (var view in Views.All) In(views, view).Tokens!["foreground"].ShouldBe("accent");
        views.Tablet.Inherits.ShouldBeTrue(); // it follows Mobile, which has it
    }

    [Fact]
    public void Values_are_checked_and_a_node_never_takes_a_level()
    {
        Should.Throw<EditException>(() => DesignEditor.SetOverride(Sample(), Views.Mobile, new OverrideTarget(Image), "foreground", "blue"));
        Should.Throw<EditException>(() => DesignEditor.SetOverride(Sample(), Views.Mobile, new OverrideTarget(Image), "color", "#1a73e8")); // theme tokens only
        Should.Throw<EditException>(() => DesignEditor.SetOverride(Sample(), Views.Mobile, new OverrideTarget(Image), "weight", "black"));
        Should.Throw<EditException>(() => DesignEditor.SetOverride(Sample(), Views.Mobile, new OverrideTarget(Image, "title"), "level", "h3"));
        Should.Throw<EditException>(() => DesignEditor.SetOverride(Sample(), Views.Mobile, new OverrideTarget("prop:headline", "x"), "tone", "muted"));
        Should.NotThrow(() => DesignEditor.SetOverride(Sample(), Views.Mobile, new OverrideTarget("prop:headline"), "level", "h1"));
    }

    [Fact]
    public void A_node_with_an_SEO_role_is_never_hidden_and_others_are_hidden_in_this_view_only()
    {
        Should.Throw<EditException>(() => DesignEditor.SetTargetHidden(Sample(), Views.Mobile, new OverrideTarget(Image, "title", "title"), true));

        var views = DesignEditor.SetTargetHidden(Sample(), Views.Amp, new OverrideTarget(Image, "credit"), true);
        In(views, Views.Amp).NodeOf("credit")!.Hidden.ShouldBeTrue();
        In(views, Views.Mobile).NodeOf("credit").ShouldBeNull();

        var shown = DesignEditor.SetTargetHidden(views, Views.Amp, new OverrideTarget(Image, "credit"), false);
        In(shown, Views.Amp).Nodes.ShouldBeNull(); // an override that changes nothing is dropped
    }

    [Fact]
    public void Clearing_takes_the_target_s_overrides_off_and_copying_a_view_carries_them()
    {
        var target = new OverrideTarget(Image, "caption");
        var views = DesignEditor.SetOverride(Sample(), Views.Mobile, target, "tone", "accent");
        views = DesignEditor.SetOverride(views, Views.Mobile, new OverrideTarget(Image), "weight", "bold");

        DesignEditor.CopyTo(views, Views.Mobile, Views.Amp, Image).Amp.AllPlacements.Single(p => p.Part == Image).NodeOf("caption").ShouldNotBeNull();
        var cleared = DesignEditor.ClearOverrides(views, Views.Mobile, target);
        In(cleared, Views.Mobile).Nodes.ShouldBeNull();
        In(cleared, Views.Mobile).Tokens!["weight"].ShouldBe("bold");
    }

    [Fact]
    public void Node_overrides_survive_the_round_trip_through_the_generated_client()
    {
        var views = DesignEditor.SetOverride(Sample(), Views.Mobile, new OverrideTarget(Image, "caption"), "tone", "muted");
        views = DesignEditor.SetTargetHidden(views, Views.Mobile, new OverrideTarget(Image, "credit"), true);

        var back = StudioJson.From(StudioJson.ToApi(views));

        In(back, Views.Mobile).NodeOf("caption")!.Tokens!["tone"].ShouldBe("muted");
        In(back, Views.Mobile).NodeOf("credit")!.Hidden.ShouldBeTrue();
    }

    // ───────────── on the canvas ─────────────

    private static ResolvedDisplay Display() => new("default", 0, null, null, new DisplayTrees(new DisplayNode
    {
        Kind = "stack", Id = "root",
        Nodes =
        [
            new DisplayNode { Kind = "value", Id = "caption", Property = "caption", As = "text" },
            new DisplayNode { Kind = "value", Id = "credit", Property = "credit", As = "badge", Tokens = new Dictionary<string, JsonElement> { ["tone"] = JsonSerializer.SerializeToElement("muted") } }
        ]
    }));

    [Fact]
    public void A_node_s_shared_tokens_go_into_the_display_weight_too()
    {
        var placement = new DPlacement(Image, Body, Nodes: [new DNode("credit", new Dictionary<string, string> { ["tone"] = "accent", ["weight"] = "bold" })]);

        var shown = CanvasOverrides.Apply(Display(), placement);

        var credit = shown.Trees.Default.Nodes![1];
        credit.Tokens!["tone"].GetString().ShouldBe("accent");
        credit.Tokens["weight"].GetString().ShouldBe("bold"); // a shared token since 2026-12-08
        shown.Trees.Default.Nodes[0].Tokens.ShouldBeNull();
        var plain = Display();
        CanvasOverrides.Apply(plain, new DPlacement(Image, Body)).ShouldBeSameAs(plain); // nothing to apply: the display as it is
    }

    [Fact]
    public void Weight_theme_colors_and_hidden_nodes_are_a_stylesheet_for_the_view_shown()
    {
        var design = new DView([new DRegion(Body, "Section")],
        [
            new DPlacement(Image, Body, Tokens: new Dictionary<string, string> { ["weight"] = "bold" },
                Nodes: [new DNode("caption", new Dictionary<string, string> { ["foreground"] = "accent" }), new DNode("credit", Hidden: true)])
        ]);

        var css = CanvasOverrides.Css(design, showHidden: false);

        css.ShouldContain(".cd-canvas [data-block-id=\"content:img\"]:not([data-cd-value]) { font-weight: 700; }");
        css.ShouldContain("[data-block-id=\"content:img\"] [data-df-id=\"caption\"] { color: var(--mb-color-accent); }");
        css.ShouldNotContain("#"); // no raw color: the dark theme follows the palette's variables
        css.ShouldContain("[data-df-id=\"credit\"] { display: none !important; }");
        CanvasOverrides.Css(design, showHidden: true).ShouldContain("[data-df-id=\"credit\"] { opacity: .35");
    }

    [Fact]
    public void A_node_id_cannot_break_out_of_the_stylesheet()
    {
        var design = new DView([new DRegion(Body, "Section")], [new DPlacement(Image, Body, Nodes: [new DNode("x\"]</style><script>", Hidden: true)])]);

        CanvasOverrides.Css(design, false).ShouldNotContain("</style>");
    }

    // ───────────── "Save to display draft" ─────────────

    private static JsonObject Trees() => JsonNode.Parse("""
        { "default": { "kind": "stack", "id": "root", "children": [
            { "kind": "value", "id": "caption", "property": "caption", "as": "text" },
            { "kind": "value", "id": "credit", "property": "credit", "as": "badge", "options": { "x": 1 } } ] } }
        """)!.AsObject();

    private static Func<string, DPlacement?> Same(DPlacement placement) => _ => placement;

    [Fact]
    public void One_look_in_every_view_goes_into_every_tree_and_what_a_display_cant_hold_stays()
    {
        var placement = new DPlacement(Image, Body, Tokens: new Dictionary<string, string> { ["spacing"] = "lg", ["weight"] = "bold", ["level"] = "h3" },
            Nodes: [new DNode("caption", new Dictionary<string, string> { ["tone"] = "muted", ["weight"] = "bold" }), new DNode("credit", Hidden: true)]);

        var result = DisplayPromotion.Promote(Trees(), Same(placement));

        var tree = result.Trees["default"]!;
        tree["tokens"]!["spacing"]!.GetValue<string>().ShouldBe("lg");
        tree["children"]!.AsArray().Count.ShouldBe(1); // the credit left the tree
        tree["children"]![0]!["tokens"]!["tone"]!.GetValue<string>().ShouldBe("muted");
        result.Trees.ContainsKey("mobile").ShouldBeFalse();
        tree["tokens"]!["weight"]!.GetValue<string>().ShouldBe("bold"); // weight is a shared token: it moves
        tree["children"]![0]!["tokens"]!["weight"]!.GetValue<string>().ShouldBe("bold");
        result.Kept.Select(k => (k.Node, k.Token)).Distinct().ShouldBe([(null, "level")]);
        var moved = result.Moved[Views.Mobile];
        moved.Tokens.ShouldBe(["spacing", "weight"], ignoreOrder: true);
        moved.NodeTokens["caption"].ShouldBe(["tone", "weight"], ignoreOrder: true);
        moved.Hidden.ShouldBe(["credit"]);
        Trees()["default"]!["children"]!.AsArray().Count.ShouldBe(2); // the input is not changed
    }

    [Fact]
    public void Views_that_differ_each_get_a_device_tree_of_their_own()
    {
        var mobile = new DPlacement(Image, Body, Nodes: [new DNode("caption", new Dictionary<string, string> { ["size"] = "sm" })]);
        var desktop = new DPlacement(Image, Body, Nodes: [new DNode("caption", new Dictionary<string, string> { ["size"] = "lg" })]);

        var result = DisplayPromotion.Promote(Trees(), v => v == Views.Desktop ? desktop : mobile);

        result.Trees["mobile"]!["children"]![0]!["tokens"]!["size"]!.GetValue<string>().ShouldBe("sm");
        result.Trees["desktop"]!["children"]![0]!["tokens"]!["size"]!.GetValue<string>().ShouldBe("lg");
        result.Trees["default"]!["children"]![0]!["tokens"].ShouldBeNull(); // the default stays as it was
        result.Trees["default"]!["children"]![1]!["options"]!["x"]!.GetValue<int>().ShouldBe(1); // what the studio doesn't edit is kept
    }

    [Fact]
    public void Views_through_another_display_take_no_part_and_an_unknown_node_stays()
    {
        var placement = new DPlacement(Image, Body, Nodes: [new DNode("nowhere", new Dictionary<string, string> { ["tone"] = "muted" })]);

        var result = DisplayPromotion.Promote(Trees(), v => v == Views.Amp ? null : placement);

        result.Changed.ShouldBeFalse();
        result.Kept.ShouldContain(k => k.Node == "nowhere");
        result.Moved.ContainsKey(Views.Amp).ShouldBeFalse();
    }

    [Fact]
    public void Moved_overrides_come_off_the_designs_weight_too()
    {
        var views = DesignEditor.SetOverride(Sample(), Views.Mobile, new OverrideTarget(Image, "caption"), "tone", "muted");
        views = DesignEditor.SetOverride(views, Views.Mobile, new OverrideTarget(Image, "caption"), "weight", "bold");
        views = DesignEditor.SetOverride(views, Views.Amp, new OverrideTarget(Image, "caption"), "tone", "muted");
        views = DesignEditor.SetOverride(views, Views.Amp, new OverrideTarget(Image, "caption"), "weight", "bold");

        var result = DisplayPromotion.Promote(Trees(), v => In(views, v), v => DesignEditor.SourceOf(views, v));
        var after = DesignEditor.RemoveMoved(views, Image, result.Moved);

        result.Kept.ShouldBeEmpty();
        foreach (var view in Views.All)
            (In(after, view).NodeOf("caption")?.Tokens ?? new Dictionary<string, string>()).ShouldBeEmpty();
    }

    [Fact]
    public void The_tree_a_device_shows_follows_DynamicFields_fallback()
    {
        var trees = JsonNode.Parse("""{ "default": {}, "mobile": {}, "desktop": {} }""")!.AsObject();

        DisplayPromotion.SourceTree(trees, "amp").ShouldBe("mobile");
        DisplayPromotion.SourceTree(trees, "tablet").ShouldBe("desktop");
        DisplayPromotion.SourceTree(JsonNode.Parse("""{ "default": {} }""")!.AsObject(), "tablet").ShouldBe("default");
    }

    // ───────────── through the session ─────────────

    private const string ContentId = "22222222-2222-2222-2222-222222222222";
    private const string Part = "content:" + ContentId;

    private sealed class FakeDrafts : IDisplayDrafts
    {
        public DisplayDraft? Draft { get; set; } = new("block.image", "default", new Dictionary<string, string> { ["en"] = "Default" }, null, Trees(), 3);
        public List<DisplayDraft> Saved { get; } = [];
        public List<int> Published { get; } = [];
        public HttpStatusCode? Refuse { get; set; }

        public Task<DisplayDraft?> GetAsync(string field, string key, CancellationToken ct = default) => Task.FromResult(Draft);

        public Task<DisplayDraft> SaveAsync(DisplayDraft draft, CancellationToken ct = default)
        {
            if (Refuse is { } status) throw new DisplayDraftException("Refused by DynamicFields.", status);
            Saved.Add(draft);
            Draft = draft with { Version = draft.Version + 1 };
            return Task.FromResult(Draft);
        }

        public Task<DisplayDraft> PublishAsync(string field, string key, int version, CancellationToken ct = default)
        {
            Published.Add(version);
            return Task.FromResult(Draft! with { LatestRevision = 1 });
        }
    }

    /// <summary>The module's API with one image content (a rich text caption); value edits answer with what was sent.</summary>
    private sealed class Api : HttpMessageHandler
    {
        public string Caption { get; set; } = "<p>Hello big world</p>";
        public List<JsonElement> ValueEdits { get; } = [];
        /// <summary>The rich text level the rights answer gives for the content; null: an answer without it (an older server).</summary>
        public string? RichText { get; set; }
        public HttpStatusCode ValueAnswer { get; set; } = HttpStatusCode.OK;

        private object Rights() => new
        {
            postId = 7, canArrange = true, canPublish = true,
            richText = RichText is null ? new Dictionary<string, string>() : new Dictionary<string, string> { [ContentId] = RichText }
        };

        private object Workspace() => new
        {
            post = new { id = 7, publicId = "pub-7", title = "A post", kind = "post.news", kindVersion = 1, version = 1 },
            contents = new[] { new { contentId = ContentId, nodeId = "n-2", fieldKey = "block.image", fieldVersion = 1, stage = "draft" } },
            document = new
            {
                kind = "post.news", title = "A post", culture = "en", direction = "ltr", root = new { headline = "A post" },
                contents = new[] { new { id = ContentId, nodeId = "n-2", fieldKey = "block.image", fieldVersion = 1, content = new { caption = Caption }, style = new { } } }
            },
            kindValues = Array.Empty<object>(),
            fieldStyles = new Dictionary<string, object> { ["block.image"] = new Dictionary<string, string[]> { ["spacing"] = ["sm", "lg"], ["tone"] = ["muted"] } },
            blockFields = new Dictionary<string, object[]> { ["block.image"] = [new { key = "caption", label = "Caption", kind = "RichText" }] },
            design = new
            {
                postId = 7, publicId = "pub-7", kind = "post.news", version = 1,
                draft = StudioJson.ToApi(new DViews(new DView([new DRegion("body", "Section")], [new DPlacement(Part, "body", 0)]),
                    DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile)))
            },
            rights = Rights()
        };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/values", StringComparison.Ordinal))
            {
                var edit = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)).RootElement.Clone();
                ValueEdits.Add(edit);
                if (ValueAnswer != HttpStatusCode.OK)
                    return new(ValueAnswer) { Content = new StringContent("""{"status":403,"detail":"Refused by Content."}""", System.Text.Encoding.UTF8, "application/problem+json") };
                Caption = edit.GetProperty("values").GetProperty("caption").GetString()!;
                return Json(Workspace());
            }
            if (path.EndsWith("/workspace", StringComparison.Ordinal)) return Json(Workspace());
            if (path.EndsWith("/rights", StringComparison.Ordinal)) return Json(Rights());
            if (path.EndsWith("/events", StringComparison.Ordinal)) return Json(new { events = Array.Empty<object>(), last = 0, more = false });
            return Json(Array.Empty<object>());
        }

        private static HttpResponseMessage Json(object value) =>
            new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(value, StudioJson.Options), System.Text.Encoding.UTF8, "application/json") };
    }

    private sealed class NoDrafts : IDraftStore
    {
        public Task<bool> SaveAsync(string key, StoredDraft draft) => Task.FromResult(true);
        public Task<StoredDraft?> LoadAsync(string key) => Task.FromResult<StoredDraft?>(null);
        public Task RemoveAsync(string key) => Task.CompletedTask;
    }

    private static async Task<(StudioSession Session, Api Api, FakeDrafts Drafts, List<string> Toasts)> Opened(string? richText = null)
    {
        var api = new Api { RichText = richText };
        var toasts = new List<string>();
        var client = new ContentDesignerClient(new HttpClient(api) { BaseAddress = new Uri("http://localhost/") });
        var session = new StudioSession(7, () => client, e => e.Message, (m, _) => { toasts.Add(m); return ValueTask.CompletedTask; }, new NoDrafts(), "editor-1");
        var drafts = new FakeDrafts();
        session.DisplayDrafts = drafts;
        (await session.OpenAsync()).ShouldBeTrue(session.Error);
        return (session, api, drafts, toasts);
    }

    [Theory]
    [InlineData("none", true)]
    [InlineData("basic", false)]
    [InlineData("full", false)]
    [InlineData(null, false)] // an older server says nothing: Content still checks every save
    public async Task The_values_editor_is_told_when_the_caller_may_not_change_rich_text(string? level, bool readOnly)
    {
        var (session, _, _, _) = await Opened(level);

        var request = ValueEditing.For(session, ContentId).ShouldNotBeNull();

        request.RichTextReadOnly.ShouldBe(readOnly);
        (request.RichTextReason is not null).ShouldBe(readOnly);
        request.ReadOnly.ShouldBeFalse(); // the other values stay the caller's to change
        // The panel reads these names from the request; the dialog from its parameters.
        JsonDocument.Parse(request.ToJson()).RootElement.GetProperty("richTextReadOnly").GetBoolean().ShouldBe(readOnly);
        var dialog = JsonSerializer.SerializeToElement(request.DialogParameters());
        (dialog.GetProperty("richTextReadOnly").ValueKind == JsonValueKind.True).ShouldBe(readOnly);
        (dialog.GetProperty("richTextReason").ValueKind == JsonValueKind.String).ShouldBe(readOnly);
    }

    [Fact]
    public async Task The_toolbar_acts_on_the_node_the_pointer_picked_and_offers_the_field_s_styles_for_the_block()
    {
        var (session, _, _, _) = await Opened();
        session.PickNode(Part, "caption", null, "caption");

        session.Target.ShouldBe(new OverrideTarget(Part, "caption", null, "caption"));
        session.OverrideValues(session.Target!, "tone").ShouldBe(["default", "muted", "accent", "inverse"]);
        session.OverrideValues(new OverrideTarget(Part), "tone").ShouldBe(["muted"]);
        session.OverrideValues(new OverrideTarget(Part), "size").ShouldBeEmpty();
        session.SetOverride("tone", "accent").ShouldBeTrue();
        session.Dirty.ShouldBeTrue();

        session.Select("prop:headline");
        session.Target.ShouldBe(new OverrideTarget("prop:headline")); // another selection: the block as a whole
    }

    [Fact]
    public async Task Save_to_display_draft_writes_the_draft_and_takes_the_moved_overrides_off()
    {
        var (session, _, drafts, toasts) = await Opened();
        session.PickNode(Part, "caption", null, "caption");
        session.SetOverride("tone", "muted");
        session.SetOverride("weight", "bold");

        (await session.PromoteAsync(Part)).ShouldBeTrue(session.Error);

        var saved = drafts.Saved.ShouldHaveSingleItem();
        saved.Version.ShouldBe(3);
        saved.Trees["default"]!["children"]![0]!["tokens"]!["tone"]!.GetValue<string>().ShouldBe("muted");
        saved.Trees["default"]!["children"]![0]!["tokens"]!["weight"]!.GetValue<string>().ShouldBe("bold"); // weight moves too
        var placement = DesignEditor.FindPlacement(session.Current!, Part)!;
        (placement.NodeOf("caption")?.Tokens ?? new Dictionary<string, string>()).ShouldBeEmpty();
        toasts.ShouldNotContain(t => t.Contains("stay on this page"));
        session.CanUndo.ShouldBeTrue(); // taking them off is a design edit
    }

    [Fact]
    public async Task A_refused_draft_changes_nothing_on_the_page()
    {
        var (session, _, drafts, _) = await Opened();
        drafts.Refuse = HttpStatusCode.Forbidden;
        session.PickNode(Part, "caption", null, "caption");
        session.SetOverride("tone", "muted");

        (await session.PromoteAsync(Part)).ShouldBeFalse();

        DesignEditor.FindPlacement(session.Current!, Part)!.NodeOf("caption")!.Tokens!["tone"].ShouldBe("muted");
    }

    [Fact]
    public async Task The_edit_display_mode_edits_saves_and_publishes_the_display()
    {
        var (session, _, drafts, _) = await Opened();

        (await session.OpenDisplayEditAsync(Part)).ShouldBeTrue(session.Error);
        var edit = session.EditingDisplay.ShouldNotBeNull();
        edit.Outline(session.View).Select(r => r.Id).ShouldBe(["root", "caption", "credit"]);
        session.EditDisplay(d => d.SetToken(session.View, "credit", "tone", "accent")).ShouldBeTrue();
        session.EditDisplay(d => d.SetToken(session.View, "credit", "level", "h2")).ShouldBeFalse(); // refused, said why
        edit.Dirty.ShouldBeTrue();

        (await session.PublishDisplayEditAsync()).ShouldBeTrue(session.Error);

        drafts.Saved.ShouldHaveSingleItem().Trees["default"]!["children"]![1]!["tokens"]!["tone"]!.GetValue<string>().ShouldBe("accent");
        drafts.Published.ShouldBe([4]);
        edit.Dirty.ShouldBeFalse();
        session.Dirty.ShouldBeFalse(); // the page's design did not change
    }

    [Fact]
    public async Task Bold_on_selected_words_is_a_content_edit_saved_through_Content()
    {
        var (session, api, _, _) = await Opened();
        session.Select(Part);
        session.SelectText(new TextSelection(Part, "caption", 6, 9, "big"));
        session.SelectionHas(TextFormat.Bold).ShouldBeFalse();

        (await session.FormatTextAsync(TextFormat.Bold)).ShouldBeTrue(session.Error);

        var edit = api.ValueEdits.ShouldHaveSingleItem();
        edit.GetProperty("values").GetProperty("caption").GetString().ShouldBe("<p>Hello <strong>big</strong> world</p>");
        edit.GetProperty("before").GetProperty("caption").GetString().ShouldBe("<p>Hello big world</p>");
        session.Dirty.ShouldBeFalse(); // not a design change
        session.Selection.ShouldBeNull();
    }

    [Theory]
    [InlineData("none", false, false)]
    [InlineData("basic", true, false)]
    [InlineData("full", true, true)]
    public async Task The_toolbar_formats_only_as_far_as_the_caller_s_rich_text_right(string level, bool bold, bool link)
    {
        var (session, api, _, _) = await Opened(level);
        session.RichTextOf(ContentId).ShouldBe(level);
        session.Select(Part);

        session.SelectText(new TextSelection(Part, "caption", 6, 9, "big"));
        (await session.FormatTextAsync(TextFormat.Bold)).ShouldBe(bold, session.Error);
        session.SelectText(new TextSelection(Part, "caption", 6, 9, "big"));
        (await session.FormatTextAsync(TextFormat.Link, "https://example.com/x")).ShouldBe(link, session.Error);

        api.ValueEdits.Count.ShouldBe((bold ? 1 : 0) + (link ? 1 : 0));
    }

    [Fact]
    public async Task Rights_read_again_change_what_may_be_formatted()
    {
        var (session, api, _, _) = await Opened("basic");
        session.CanFormat(ContentId, TextFormat.Link).ShouldBeFalse();

        api.RichText = "full";
        await session.VerifyRightsAsync(TestContext.Current.CancellationToken);

        session.CanFormat(ContentId, TextFormat.Link).ShouldBeTrue();
    }

    [Theory]
    [InlineData("basic", true)]
    [InlineData("full", false)]
    public async Task A_refused_format_change_leaves_the_other_values_editable(string level, bool editable)
    {
        var (session, api, _, _) = await Opened(level);
        api.ValueAnswer = HttpStatusCode.Forbidden;
        var before = JsonDocument.Parse("""{"caption":"<p>Hello big world</p>"}""").RootElement;
        var values = JsonDocument.Parse("""{"caption":"<h2>Hello</h2>"}""").RootElement;

        (await session.EditContentValuesAsync(ContentId, values, before)).ShouldBeFalse();

        session.CanEditValues(ContentId).ShouldBe(editable);
    }

    [Fact]
    public async Task Only_a_rich_text_value_is_formatted()
    {
        var (session, api, _, _) = await Opened();
        session.SelectText(new TextSelection(Part, "credit", 0, 3, "abc"));

        (await session.FormatTextAsync(TextFormat.Italic)).ShouldBeFalse();
        api.ValueEdits.ShouldBeEmpty();
    }
}
