using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.SettingsAggregate;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.UseCases;

/// <summary>A tenant's default layout for a workspace (new studio layout plan, S5): what it may hold.</summary>
public class StudioLayoutDefaultTests
{
    private const string Layout = """{"version":1,"root":null}""";
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 9, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("writer", true)]
    [InlineData("editor", true)]
    [InlineData("designer", true)]
    [InlineData("admin", true)]
    [InlineData("default", false)]
    [InlineData("", false)]
    public void Four_workspaces_have_a_default(string workspace, bool valid) =>
        StudioLayoutWorkspaces.IsValid(workspace).ShouldBe(valid);

    [Fact]
    public void A_default_keeps_its_layout_and_its_hidden_panes_once_each()
    {
        var row = StudioLayoutDefault.Create("editor", Layout, ["ai", " seo ", "ai", ""], "u-1", Now);

        row.Layout.ShouldBe(Layout);
        row.HiddenPanes.ShouldBe(["ai", "seo"]);
        row.UpdatedBy.ShouldBe("u-1");
        row.UpdatedAt.ShouldBe(Now);
    }

    [Fact]
    public void A_default_may_only_hide_panes()
    {
        var row = StudioLayoutDefault.Create("designer", null, ["ai"], "u-1", Now);

        row.Layout.ShouldBeNull();
        row.HiddenPanes.ShouldBe(["ai"]);
    }

    [Theory]
    [InlineData("canvas")]
    [InlineData("layouts")]
    [InlineData("a b")]
    [InlineData("<script>")]
    public void The_canvas_the_layout_manager_and_odd_ids_cannot_be_hidden(string pane) =>
        Should.Throw<DomainException>(() => StudioLayoutDefault.Create("editor", null, [pane], "u-1", Now));

    [Fact]
    public void Too_many_hidden_panes_are_refused() =>
        Should.Throw<DomainException>(() => StudioLayoutDefault.Create("editor", null, Enumerable.Range(0, StudioLayoutDefault.MaxHidden + 1).Select(i => "p" + i), "u-1", Now));

    [Theory]
    [InlineData("[]")]
    [InlineData("not json")]
    [InlineData("\"text\"")]
    public void A_layout_must_be_a_json_object(string layout) =>
        Should.Throw<DomainException>(() => StudioLayoutDefault.Create("editor", layout, null, "u-1", Now));

    [Fact]
    public void A_value_over_16_KiB_is_refused_and_one_at_the_limit_is_not()
    {
        var fits = "{\"a\":\"" + new string('x', StudioLayoutDefault.MaxBytes - 10 - 2) + "\"}";
        StudioLayoutDefault.Create("editor", fits, null, "u-1", Now).Layout.ShouldBe(fits);
        Should.Throw<DomainException>(() => StudioLayoutDefault.Create("editor", fits + new string(' ', 20), null, "u-1", Now));
    }

    [Fact]
    public void Changing_a_default_replaces_it_and_needs_a_user()
    {
        var row = StudioLayoutDefault.Create("editor", Layout, ["ai"], "u-1", Now);
        row.Set(null, [], "u-2", Now.AddHours(1));

        row.Layout.ShouldBeNull();
        row.HiddenPanes.ShouldBeEmpty();
        row.UpdatedBy.ShouldBe("u-2");
        Should.Throw<DomainException>(() => row.Set(null, null, " ", Now));
    }

    [Fact]
    public async Task The_list_shows_who_saved_a_default_by_name_and_keeps_the_id_when_no_name_is_known()
    {
        var units = new[] { new UnitName(Guid.NewGuid(), "News", "الأخبار") };
        var members = new[] { new UnitMemberName("u-1", "Wafa Writer") };
        var rows = new[]
        {
            StudioLayoutDefault.Create("writer", Layout, null, "u-1", Now),
            StudioLayoutDefault.Create("editor", Layout, null, "u-9", Now),
        };
        var repo = Substitute.For<IReadRepository<StudioLayoutDefault>>();
        repo.ListAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<List<StudioLayoutDefault>>([.. rows]));

        var result = await new ListStudioLayoutDefaultsHandler(repo, Bench.Organization(units, members)).Handle(new ListStudioLayoutDefaultsQuery(), default);

        var byWorkspace = result.Value.ToDictionary(d => d.Workspace);
        byWorkspace["writer"].UpdatedBy.ShouldBe("Wafa Writer");
        byWorkspace["editor"].UpdatedBy.ShouldBe("u-9");
    }
}
