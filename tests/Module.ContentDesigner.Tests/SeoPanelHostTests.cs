using soft.square.net.ModularBlazor.Abstractions.Shell;
using soft.square.net.Share.All;
using RenderBlock = soft.square.net.ContentDesigner.Rendering.Model.RenderBlock;
using RenderDocument = soft.square.net.ContentDesigner.Rendering.Model.RenderDocument;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>
/// Hosting Module.Seo's SEO panel (wave 4b): nothing without it, the studio's saves reach it, and its "go to" lands on
/// the block or value.
/// </summary>
public class SeoPanelHostTests
{
    private static readonly JsonElement Empty = JsonDocument.Parse("{}").RootElement;

    private sealed class FakePageContext : IPageContext
    {
        private readonly Dictionary<string, string> _values = [];
        public List<string> Writes { get; } = [];
        public IReadOnlyDictionary<string, string> Values => _values;
        public string? Get(string key) => _values.GetValueOrDefault(key);
        public void Set(string key, string value) { _values[key] = value; Writes.Add(key); Changed?.Invoke(); }
        public void Clear(string key) { if (_values.Remove(key)) { Writes.Add("-" + key); Changed?.Invoke(); } }
        public event Action? Changed;
    }

    private static ShellContribution Panel(string id) =>
        new(id, ShellContributionKinds.DockPanel, id, "X") { ForStudio = StudioKeys.Designer };

    // ───────────── no Module.Seo ─────────────

    [Fact]
    public void The_SEO_panel_is_known_by_its_local_id()
    {
        SeoPanels.Any([Panel("ContentDesigner:properties"), Panel("ContentDesigner:toolbox")]).ShouldBeFalse();
        SeoPanels.Any([Panel("ContentDesigner:properties"), Panel("SEO:seo")]).ShouldBeTrue();
        SeoPanels.IsSeo(Panel("SEO:seo-reports")).ShouldBeFalse();
    }

    [Fact]
    public void Without_the_SEO_panel_the_studio_sets_nothing()
    {
        var context = new FakePageContext();
        using (var link = new PageContextSeoLink(12, context, () => false))
        {
            link.Present.ShouldBeFalse();
            link.Saved();
            link.Show("ar", unsaved: true);
        }
        context.Writes.ShouldBeEmpty();
    }

    [Fact]
    public void A_panel_that_comes_later_is_told_from_then_on()
    {
        var context = new FakePageContext();
        var present = false;
        using var link = new PageContextSeoLink(12, context, () => present);
        link.Saved();
        present = true;
        link.Saved();
        context.Get(SeoKeys.Saved).ShouldBe("12:1");
    }

    // ───────────── save, then check ─────────────

    [Fact]
    public void Each_save_gives_the_panel_a_new_value_to_check_on()
    {
        var context = new FakePageContext();
        using var link = new PageContextSeoLink(12, context, () => true);
        link.Saved();
        context.Get(SeoKeys.Saved).ShouldBe("12:1");
        link.Saved();
        context.Get(SeoKeys.Saved).ShouldBe("12:2");
    }

    [Fact]
    public void The_language_and_unsaved_edits_are_passed_on_when_they_change()
    {
        var context = new FakePageContext();
        using var link = new PageContextSeoLink(12, context, () => true);
        link.Show("ar", unsaved: true);
        context.Get(SeoKeys.Culture).ShouldBe("ar");
        context.Get(SeoKeys.Unsaved).ShouldBe("12");

        var writes = context.Writes.Count;
        link.Show("ar", unsaved: true); // nothing new: nothing written (the studio calls it on every change)
        context.Writes.Count.ShouldBe(writes);

        link.Show(null, unsaved: false);
        context.Get(SeoKeys.Culture).ShouldBeNull();
        context.Get(SeoKeys.Unsaved).ShouldBeNull();
    }

    [Fact]
    public void Leaving_the_studio_clears_its_keys_only()
    {
        var context = new FakePageContext();
        var link = new PageContextSeoLink(12, context, () => true);
        link.Saved();
        link.Show("en", unsaved: true);
        link.Dispose();
        context.Get(SeoKeys.Saved).ShouldBeNull();
        context.Get(SeoKeys.Unsaved).ShouldBeNull();
        context.Get(SeoKeys.Culture).ShouldBeNull();

        // Another studio's save stays.
        context.Set(SeoKeys.Saved, "13:4");
        var other = new PageContextSeoLink(12, context, () => true);
        other.Saved();
        context.Set(SeoKeys.Saved, "13:5");
        other.Dispose();
        context.Get(SeoKeys.Saved).ShouldBe("13:5");
    }

    /// <summary>Answers a design save with the next version.</summary>
    private sealed class SaveHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent("""{ "postId": 7, "version": 2 }""", System.Text.Encoding.UTF8, "application/json")
            });
    }

    [Fact]
    public async Task The_studio_session_raises_PageSaved_after_a_design_save_only()
    {
        var client = new WebApi.Modules.ContentDesigner.Client.ContentDesignerClient(new HttpClient(new SaveHandler()) { BaseAddress = new Uri("http://localhost/") });
        var session = new StudioSession(7, () => client, e => e.Message, (_, _) => ValueTask.CompletedTask);
        var views = new DViews(
            new DView([new DRegion("body", "Section")], [new DPlacement("content:a", "body", 0)]),
            DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile));
        session.TakeDesign(new WebApi.Modules.ContentDesigner.Client.PostDesignDto { PostId = 7, Version = 1, Draft = StudioJson.ToApi(views) }, clearHistory: true);
        var saves = 0;
        session.PageSaved += () => saves++;

        session.Edit(v => DesignEditor.SetHidden(v, Views.Mobile, "content:a", true)).ShouldBeTrue();
        saves.ShouldBe(0); // editing is not saving: no check while the author works
        (await session.SaveAsync()).ShouldBeTrue();
        saves.ShouldBe(1);
        session.Dirty.ShouldBeFalse();
    }

    // ───────────── go to ─────────────

    [Fact]
    public void The_panel_asks_to_go_to_a_place_and_the_request_is_taken_once()
    {
        var context = new FakePageContext();
        using var link = new PageContextSeoLink(12, context, () => true);
        var got = new List<SeoGoTo>();
        link.GoTo += got.Add;

        context.Set(SeoKeys.GoTo, new SeoGoTo(12, "c-1", "image", 1).ToJson());
        got.ShouldHaveSingleItem().ShouldBe(new SeoGoTo(12, "c-1", "image", 1));
        context.Get(SeoKeys.GoTo).ShouldBeNull(); // taken

        context.Set(SeoKeys.GoTo, new SeoGoTo(99, "c-1", null, 2).ToJson()); // another post's studio
        got.Count.ShouldBe(1);
        context.Set(SeoKeys.GoTo, "not json");
        got.Count.ShouldBe(1);
    }

    [Fact]
    public void A_request_must_name_a_post_and_a_place()
    {
        SeoGoTo.Parse("""{"postId":12,"property":"headline","n":1}""").ShouldBe(new SeoGoTo(12, null, "headline", 1));
        SeoGoTo.Parse("""{"postId":12,"n":1}""").ShouldBeNull();
        SeoGoTo.Parse("""{"content":"c-1"}""").ShouldBeNull();
        SeoGoTo.Parse(null).ShouldBeNull();
    }

    [Fact]
    public void A_save_by_the_panel_tells_the_studio_once()
    {
        var context = new FakePageContext();
        using var link = new PageContextSeoLink(12, context, () => true);
        var saves = 0;
        link.PanelSaved += () => saves++;

        context.Set(SeoKeys.PanelSaved, "8"); // the panel sets it and clears it at once
        context.Clear(SeoKeys.PanelSaved);
        saves.ShouldBe(1);

        context.Set(SeoKeys.Culture, "ar"); // another key changing is not a save
        saves.ShouldBe(1);

        context.Set(SeoKeys.PanelSaved, "9");
        saves.ShouldBe(2);
    }

    private static DView Placed(params string[] parts) =>
        new([new DRegion("body", "Section")], [.. parts.Select((p, i) => new DPlacement(p, "body", i))]);

    /// <summary>c-1 (node n-1) holds a child node n-2; c-2 is in the post but not placed.</summary>
    private static RenderDocument Document() => new("article", "en", "Post", Empty,
    [
        new RenderBlock("c-1", "n-1", "block.image", 1, Empty, Empty, [new RenderBlock("n-2", "n-2", "block.caption", 1, Empty, Empty)]),
        new RenderBlock("c-2", "n-3", "block.text", 1, Empty, Empty)
    ]);

    [Fact]
    public void A_block_finding_selects_the_block_and_focuses_its_value()
    {
        var target = SeoTargets.Of(new SeoGoTo(1, "c-1", "alt", 1), Document(), Placed("prop:headline", "content:c-1"));
        target.ShouldBe(new SeoTarget("content:c-1", "c-1", "alt"));
        target.Found.ShouldBeTrue();
    }

    [Fact]
    public void A_node_id_goes_to_its_top_level_block()
    {
        SeoTargets.Of(new SeoGoTo(1, "n-2", null, 1), Document(), Placed("content:c-1")).Select.ShouldBe("content:c-1");
        SeoTargets.Of(new SeoGoTo(1, "n-1", null, 1), Document(), Placed("content:c-1")).Select.ShouldBe("content:c-1");
    }

    [Fact]
    public void A_block_not_placed_in_this_view_still_opens_its_values()
    {
        var target = SeoTargets.Of(new SeoGoTo(1, "c-2", "text", 1), Document(), Placed("content:c-1"));
        target.ShouldBe(new SeoTarget(null, "c-2", "text"));
        target.Found.ShouldBeTrue();
    }

    [Fact]
    public void A_post_value_selects_its_place_on_the_page()
    {
        SeoTargets.Of(new SeoGoTo(1, null, "headline", 1), Document(), Placed("prop:headline")).ShouldBe(new SeoTarget("prop:headline", null, null));
        SeoTargets.Of(new SeoGoTo(1, null, "seoTitle", 1), Document(), Placed("prop:headline")).Found.ShouldBeFalse();
    }

    [Fact]
    public void A_block_that_is_gone_is_not_found()
    {
        SeoTargets.Of(new SeoGoTo(1, "c-9", "alt", 1), Document(), Placed("content:c-1")).Found.ShouldBeFalse();
        SeoTargets.Of(new SeoGoTo(1, "c-1", null, 1), null, null).Found.ShouldBeFalse();
    }

    [Fact]
    public void Going_to_a_value_selects_and_hands_the_value_to_its_form_once()
    {
        var session = new StudioSession(1, () => throw new InvalidOperationException(), e => e.Message, (_, _) => ValueTask.CompletedTask);
        session.GoTo("content:c-1", "c-1", "alt");
        session.Selected.ShouldBe("content:c-1");
        session.TakeFocusValue("c-2").ShouldBeNull();
        session.TakeFocusValue("c-1").ShouldBe("alt");
        session.TakeFocusValue("c-1").ShouldBeNull();
    }
}
