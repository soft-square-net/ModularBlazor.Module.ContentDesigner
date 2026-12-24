using Shouldly;
using soft.square.net.Module.ContentDesigner.Studio;
using Xunit;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>What the page that opened the studio asks for in the address: a workspace for the visit, and a way back.</summary>
public class StudioEntryTests
{
    private static StudioEntry Of(string query) => StudioEntry.Of(new Uri("https://app.example/contentdesigner/studio-new/7" + query));

    [Fact]
    public void My_desk_asks_for_the_Writer_and_a_way_back() =>
        Of("?workspace=writer&returnTo=contents%2Fdesk").ShouldBe(new StudioEntry(StudioWorkspaces.Writer, "contents/desk"));

    [Theory]
    [InlineData("")]
    [InlineData("?workspace=&returnTo=")]
    [InlineData("?workspace=owner")]
    public void Nothing_known_asked_for_is_nothing(string query) => Of(query).ShouldBe(new StudioEntry(null, null));

    [Theory]
    [InlineData("https://evil.example/x")]
    [InlineData("//evil.example/x")]
    [InlineData("javascript:alert(1)")]
    [InlineData("a\\b")]
    public void The_way_back_never_leaves_the_app(string path) => Of("?returnTo=" + Uri.EscapeDataString(path)).ReturnTo.ShouldBeNull();

    [Fact]
    public void A_workspace_the_rights_do_not_offer_is_not_opened() =>
        StudioWorkspaces.Pick(new StudioGrants(true, false, false, false, false), Of("?workspace=admin").Workspace).ShouldBe(StudioWorkspaces.Editor);
}
