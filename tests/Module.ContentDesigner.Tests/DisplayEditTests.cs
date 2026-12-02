using System.Text.Json.Nodes;
using soft.square.net.DynamicFields.Rendering.Model;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>The edit display mode on a placement (SEO rollout wave 7a): the display itself, per device tree.</summary>
public class DisplayEditTests
{
    private static DisplayEdit Edit(string trees = """
        { "default": { "kind": "stack", "id": "root", "children": [
            { "kind": "value", "id": "title", "property": "headline", "as": "heading" },
            { "kind": "value", "id": "caption", "property": "caption", "as": "text", "if": { "has-value": "caption" } },
            { "kind": "value", "id": "credit", "property": "credit", "as": "badge" } ] } }
        """) =>
        new("c1", "block.image", 2, new DisplayDraft("block.image", "card", new Dictionary<string, string> { ["en"] = "Card" }, "^2",
            JsonNode.Parse(trees)!.AsObject(), 5), new HashSet<string> { "headline" });

    [Fact]
    public void A_view_edits_the_tree_it_shows_until_it_has_its_own()
    {
        var edit = Edit();
        edit.TreeOf(Views.Mobile).ShouldBe("default");
        edit.SetToken(Views.Mobile, "caption", "tone", "muted");
        edit.TokensOf(Views.Desktop, "caption")["tone"].ShouldBe("muted"); // the same Default tree

        edit.OwnTree(Views.Desktop);
        edit.SetToken(Views.Desktop, "caption", "tone", "accent");

        edit.TreeOf(Views.Desktop).ShouldBe("desktop");
        edit.TokensOf(Views.Mobile, "caption")["tone"].ShouldBe("muted");
        edit.TokensOf(Views.Tablet, "caption")["tone"].ShouldBe("accent"); // Tablet falls back to Desktop
        edit.DropOwnTree(Views.Desktop);
        edit.TreeOf(Views.Tablet).ShouldBe("default");
    }

    [Fact]
    public void Moving_and_leaving_out_keep_what_the_studio_does_not_edit()
    {
        var edit = Edit();
        edit.Move(Views.Mobile, "credit", -1);
        edit.Outline(Views.Mobile).Select(r => r.Id).ShouldBe(["root", "title", "credit", "caption"]);

        edit.Remove(Views.Mobile, "caption");

        edit.Outline(Views.Mobile).Select(r => r.Id).ShouldBe(["root", "title", "credit"]);
        edit.Dirty.ShouldBeTrue();
        edit.Undo();
        edit.Outline(Views.Mobile).Single(r => r.Id == "caption").Property.ShouldBe("caption");
        edit.Trees["default"]!["children"]![2]!["if"]!["has-value"]!.GetValue<string>().ShouldBe("caption");
    }

    [Fact]
    public void A_node_with_an_SEO_role_and_the_top_node_are_never_left_out()
    {
        var edit = Edit();
        Should.Throw<EditException>(() => edit.Remove(Views.Mobile, "title")); // binds the headline
        Should.Throw<EditException>(() => edit.Remove(Views.Mobile, "caption", role: "lead-image"));
        Should.Throw<EditException>(() => edit.Remove(Views.Mobile, "root"));
        Should.Throw<EditException>(() => edit.SetToken(Views.Mobile, "title", "level", "h1"));
        Should.Throw<EditException>(() => edit.SetToken(Views.Mobile, "nowhere", "tone", "muted"));
    }

    [Fact]
    public void Saving_takes_the_answer_and_the_canvas_renders_the_edited_trees()
    {
        var edit = Edit();
        edit.SetToken(Views.Mobile, "credit", "spacing", "lg");

        var rendered = edit.ToRendered().ShouldNotBeNull();
        rendered.IsDraft.ShouldBeTrue();
        rendered.Trees.Default.Nodes![2].Tokens!["spacing"].GetString().ShouldBe("lg");

        var draft = edit.ToSave();
        draft.Version.ShouldBe(5);
        edit.Saved(draft with { Version = 6 });
        edit.Dirty.ShouldBeFalse();
        edit.CanUndo.ShouldBeFalse();
    }

    [Fact]
    public void A_starter_display_becomes_a_new_display()
    {
        var starter = new ResolvedDisplay("default", 0, null, null, new DisplayTrees(new DisplayNode { Kind = "stack", Id = "s" }), Starter: true);

        var draft = DisplayEdit.FromStarter("block.quote", starter);

        draft.Version.ShouldBe(0);
        draft.Title["en"].ShouldBe("default");
        draft.Trees["default"]!["id"]!.GetValue<string>().ShouldBe("s");
        new DisplayEdit("c", "block.quote", 1, draft).IsNew.ShouldBeTrue();
    }
}
