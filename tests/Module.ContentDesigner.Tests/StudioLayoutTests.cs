using System.Text;
using soft.square.net.ModularBlazor.Abstractions.Preferences;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>
/// The new studio's layout (new studio layout plan, S1): kept per user in <see cref="IUserPreferences"/> under
/// <c>studio.layout/{workspace}</c>, debounced, at most 16 KiB; and the merge on load that replaces the layout key bump:
/// a new pane appears in the area it declares, a pane no longer offered is dropped, and nothing else moves.
/// </summary>
public class StudioLayoutTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly LayoutPane Templates = new("cd:templates", "القوالب", "left", false);
    private static readonly LayoutPane Contents = new("cd:contents", "المحتويات", "left", false);
    private static readonly LayoutPane Structure = new("cd:structure", "البنية", "left", false);
    private static readonly LayoutPane Designer = new("cd:designer", "المصمم", null, true);
    private static readonly LayoutPane Workflow = new("cd:workflow", "سير العمل", "right", false);
    private static readonly LayoutPane Problems = new("cd:problems", "المشكلات", "bottom", false);

    private static string Layout(params string[][] groups) => JsonSerializer.Serialize(new
    {
        version = 1,
        root = new
        {
            type = "split", direction = "row", weight = 1, children = groups.Select((g, i) => new
            {
                type = "group", id = $"g{i}", weight = 1, panels = g.Select(k => new { id = "p-" + k, key = k, title = "t" }).ToArray()
            }).ToArray()
        },
        left = Array.Empty<object>(), right = Array.Empty<object>()
    });

    private static List<string> KeysOf(string json, string group) => [.. JsonDocument.Parse(json).RootElement.GetProperty("root").GetProperty("children").EnumerateArray()
        .Single(g => g.GetProperty("id").GetString() == group).GetProperty("panels").EnumerateArray().Select(p => p.GetProperty("key").GetString()!)];

    // ───────────── the merge on load ─────────────

    [Fact]
    public void A_new_pane_appears_in_the_area_it_declares_without_a_reset()
    {
        // Saved before the Templates pane: left holds Contents and Structure, the centre Designer, the right Workflow.
        var saved = Layout(["cd:contents", "cd:structure"], ["cd:designer"], ["cd:workflow"]);

        var merged = DockLayouts.Merge(saved, [Templates, Contents, Structure, Designer, Workflow]);

        merged.Added.ShouldBe(["cd:templates"]);
        merged.Dropped.ShouldBeEmpty();
        KeysOf(merged.Json!, "g0").ShouldBe(["cd:templates", "cd:contents", "cd:structure"]); // first: it comes before Contents in the catalog
        KeysOf(merged.Json!, "g1").ShouldBe(["cd:designer"]);
        KeysOf(merged.Json!, "g2").ShouldBe(["cd:workflow"]); // nothing else moved
    }

    [Fact]
    public void A_pane_that_must_be_seen_becomes_the_active_tab_of_its_group_when_the_merge_adds_it()
    {
        // The Writer's task rail, added to a layout saved before it (the group opened on Contents).
        var rail = new LayoutPane("cd:taskrail", "المهام", "left", false, Reveal: true);
        var saved = Layout(["cd:contents"], ["cd:designer"]);

        var merged = DockLayouts.Merge(saved, [rail, Contents, Designer]);

        var group = JsonDocument.Parse(merged.Json!).RootElement.GetProperty("root").GetProperty("children").EnumerateArray().First();
        group.GetProperty("activeId").GetString().ShouldBe("cd:taskrail");
        KeysOf(merged.Json!, "g0").ShouldBe(["cd:taskrail", "cd:contents"]);

        // A pane that need not be seen leaves the active tab alone.
        var plain = DockLayouts.Merge(saved, [Templates, Contents, Designer]);
        JsonDocument.Parse(plain.Json!).RootElement.GetProperty("root").GetProperty("children").EnumerateArray().First().TryGetProperty("activeId", out _).ShouldBeFalse();
    }

    [Fact]
    public void A_pane_the_user_closed_stays_closed_and_a_pane_that_was_never_known_still_appears()
    {
        // S7 D7. The layout was saved when Contents, Structure, Designer and Workflow were offered; Structure was closed on purpose.
        var saved = DockLayouts.WithKnown(Layout(["cd:contents"], ["cd:designer"], ["cd:workflow"]), ["cd:contents", "cd:structure", "cd:designer", "cd:workflow"]);
        var known = DockLayouts.KnownOf(saved);
        known.ShouldNotBeNull();

        // Structure is known, so it is not added again; Templates is new, so it is.
        var merged = DockLayouts.Merge(saved, [Templates, Contents, Structure, Designer, Workflow], known);

        merged.Added.ShouldBe(["cd:templates"]);
        KeysOf(merged.Json!, "g0").ShouldBe(["cd:templates", "cd:contents"]);

        // Nothing new and the closed pane is the only one missing: nothing to write.
        DockLayouts.Merge(saved, [Contents, Structure, Designer, Workflow], known).Json.ShouldBeNull();

        // A layout saved before the list existed adds every missing pane, as before.
        DockLayouts.KnownOf(Layout(["cd:contents"])).ShouldBeNull();
        DockLayouts.Merge(Layout(["cd:contents"], ["cd:designer"]), [Contents, Structure, Designer], null).Added.ShouldBe(["cd:structure"]);
    }

    [Fact]
    public void The_list_of_known_panes_rides_with_the_layout_and_leaves_it_otherwise_as_it_is()
    {
        var layout = Layout(["cd:contents"], ["cd:designer"]);

        var withKnown = DockLayouts.WithKnown(layout, ["cd:b", "cd:a", "cd:a"]);

        DockLayouts.KnownOf(withKnown)!.OrderBy(k => k).ShouldBe(["cd:a", "cd:b"]);
        KeysOf(withKnown, "g0").ShouldBe(["cd:contents"]);
        DockLayouts.WithKnown("not json", ["x"]).ShouldBe("not json");
    }

    [Fact]
    public void A_new_pane_follows_the_panes_before_it_in_the_catalog_and_a_bottom_pane_joins_the_bottom()
    {
        var saved = Layout(["cd:contents"], ["cd:designer", "cd:problems"]);

        var merged = DockLayouts.Merge(saved, [Contents, Structure, Designer, Problems, new("cd:activity", "النشاط", "bottom", false)]);

        merged.Added.ShouldBe(["cd:structure", "cd:activity"]);
        KeysOf(merged.Json!, "g0").ShouldBe(["cd:contents", "cd:structure"]);
        KeysOf(merged.Json!, "g1").ShouldBe(["cd:designer", "cd:problems", "cd:activity"]);
    }

    [Fact]
    public void A_pane_that_is_no_longer_offered_is_dropped_and_the_rest_stay()
    {
        var saved = Layout(["cd:contents", "cd:explorer"], ["cd:designer"], ["cd:workflow"]);

        var merged = DockLayouts.Merge(saved, [Contents, Designer, Workflow]);

        merged.Dropped.ShouldBe(["cd:explorer"]);
        merged.Added.ShouldBeEmpty();
        KeysOf(merged.Json!, "g0").ShouldBe(["cd:contents"]);
        KeysOf(merged.Json!, "g1").ShouldBe(["cd:designer"]);
    }

    [Fact]
    public void A_layout_that_is_in_step_is_left_alone_even_when_the_user_moved_panes()
    {
        // Structure was moved to the right group by the user: it is present, so it is not added back to the left.
        var saved = Layout(["cd:contents"], ["cd:designer"], ["cd:workflow", "cd:structure"]);

        DockLayouts.Merge(saved, [Contents, Structure, Designer, Workflow]).Json.ShouldBeNull();
    }

    [Fact]
    public void A_pane_on_an_auto_hide_strip_counts_as_present()
    {
        var saved = JsonSerializer.Serialize(new
        {
            version = 1,
            root = new { type = "group", id = "g0", weight = 1, panels = new[] { new { id = "p1", key = "cd:designer", title = "t" } } },
            left = new[] { new { type = "group", id = "s0", weight = 1, panels = new[] { new { id = "p2", key = "cd:contents", title = "t" } } } },
            right = Array.Empty<object>()
        });

        DockLayouts.Merge(saved, [Contents, Designer]).Json.ShouldBeNull();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[1,2]")]
    public void Nothing_is_merged_into_what_is_not_a_layout(string? saved) =>
        DockLayouts.Merge(saved, [Contents]).Json.ShouldBeNull();

    // ───────────── the preference ─────────────

    [Fact]
    public void The_layout_is_kept_under_the_workspace_key()
    {
        StudioLayoutStore.Key("default").ShouldBe("studio.layout/default");
        StudioLayoutStore.Key("writer").ShouldBe("studio.layout/writer");
        StudioLayoutStore.DefaultWorkspace.ShouldBe("default");
    }

    [Fact]
    public async Task A_saved_layout_comes_back_for_the_user()
    {
        var preferences = new InMemoryUserPreferences();
        var store = new StudioLayoutStore(preferences);
        var layout = Layout(["cd:contents"], ["cd:designer"]);

        (await store.SaveAsync(layout, ct: Ct)).ShouldBeTrue();

        JsonDocument.Parse((await store.LoadAsync(ct: Ct))!).RootElement.GetProperty("version").GetInt32().ShouldBe(1);
        (await preferences.GetAsync("contentdesigner", "studio.layout/default", Ct)).ShouldNotBeNull();
        (await new StudioLayoutStore(new InMemoryUserPreferences()).LoadAsync(ct: Ct)).ShouldBeNull(); // another user has none
    }

    [Fact]
    public async Task A_layout_of_exactly_16_KiB_fits_and_one_byte_more_does_not()
    {
        var preferences = new InMemoryUserPreferences();
        var store = new StudioLayoutStore(preferences);
        string Padded(int bytes)
        {
            var baseLength = Encoding.UTF8.GetByteCount("{\"version\":1,\"pad\":\"\"}");
            return "{\"version\":1,\"pad\":\"" + new string('x', bytes - baseLength) + "\"}";
        }

        StudioLayoutStore.MaxBytes.ShouldBe(16 * 1024);
        StudioLayoutStore.Fits(Padded(16 * 1024)).ShouldBeTrue();
        StudioLayoutStore.Fits(Padded(16 * 1024 + 1)).ShouldBeFalse();

        (await store.SaveAsync(Padded(16 * 1024), ct: Ct)).ShouldBeTrue();
        (await store.SaveAsync(Padded(16 * 1024 + 1), "other", Ct)).ShouldBeFalse();
        (await preferences.GetAsync("contentdesigner", "studio.layout/other", Ct)).ShouldBeNull(); // too big: not sent, the browser keeps it
    }

    [Fact]
    public async Task Changes_are_kept_once_the_layout_stands_still_the_last_one_winning()
    {
        var preferences = new InMemoryUserPreferences();
        var changes = new List<string>();
        preferences.Changed += c => changes.Add(c.Key!);
        var store = new StudioLayoutStore(preferences);
        StudioLayoutStore.Debounce.ShouldBe(TimeSpan.FromSeconds(1));

        store.Changed(Layout(["cd:contents"]));
        store.Changed(Layout(["cd:contents", "cd:structure"]));
        changes.ShouldBeEmpty(); // nothing yet: the layout has not stood still for a second
        await store.DisposeAsync(); // leaving the page keeps what is waiting, once

        changes.ShouldBe(["studio.layout/default"]);
        KeysOf((await store.LoadAsync(ct: Ct))!, "g0").ShouldBe(["cd:contents", "cd:structure"]);
    }

    [Fact]
    public async Task The_debounced_keep_runs_by_itself_after_the_delay()
    {
        var preferences = new InMemoryUserPreferences();
        var time = new ManualTime();
        var store = new StudioLayoutStore(preferences, time);

        store.Changed(Layout(["cd:contents"]));
        await Task.Yield();
        (await store.LoadAsync(ct: Ct)).ShouldBeNull();

        time.Advance(TimeSpan.FromMilliseconds(999));
        await Task.Yield();
        (await store.LoadAsync(ct: Ct)).ShouldBeNull();

        time.Advance(TimeSpan.FromMilliseconds(1));
        await store.SettledAsync();
        (await store.LoadAsync(ct: Ct)).ShouldNotBeNull();
    }

    [Fact]
    public async Task Reset_drops_the_saved_layout_and_what_was_waiting()
    {
        var preferences = new InMemoryUserPreferences();
        var store = new StudioLayoutStore(preferences);
        await store.SaveAsync(Layout(["cd:contents"]), ct: Ct);
        store.Changed(Layout(["cd:designer"]));

        await store.ResetAsync();
        await store.DisposeAsync();

        (await store.LoadAsync(ct: Ct)).ShouldBeNull();
    }

    [Fact]
    public async Task Without_a_preferences_service_the_browsers_copy_is_all_there_is()
    {
        var store = new StudioLayoutStore(null);

        (await store.LoadAsync(ct: Ct)).ShouldBeNull();
        (await store.SaveAsync(Layout(["cd:contents"]), ct: Ct)).ShouldBeFalse();
        store.Changed(Layout(["cd:contents"])); // nothing to do, and nothing breaks
        await store.DisposeAsync();
    }

    /// <summary>A clock whose timers fire when it is advanced.</summary>
    private sealed class ManualTime : TimeProvider
    {
        private readonly List<ManualTimer> _timers = [];
        private DateTimeOffset _now = new(2026, 12, 11, 9, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualTimer(callback, state, _now + dueTime, this);
            _timers.Add(timer);
            return timer;
        }

        public void Advance(TimeSpan by)
        {
            _now += by;
            foreach (var timer in _timers.Where(t => t.Due <= _now && !t.Fired).ToList()) timer.Fire();
        }

        private sealed class ManualTimer(TimerCallback callback, object? state, DateTimeOffset due, ManualTime owner) : ITimer
        {
            public DateTimeOffset Due { get; private set; } = due;
            public bool Fired { get; private set; }

            public void Fire()
            {
                Fired = true;
                callback(state);
            }

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                Due = owner._now + dueTime;
                return true;
            }

            public void Dispose() { }
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
