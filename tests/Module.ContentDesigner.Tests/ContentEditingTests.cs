using System.Text.Json.Nodes;
using soft.square.net.Module.ContentDesigner.Panels;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>Delete and Hide (this view only), Forget (removed from the post), and the Properties panel's values form.</summary>
public class ContentEditingTests
{
    private const string Body = "body";
    private const string Heading = "content:h1";
    private const string Loose = "content:loose";

    /// <summary>Mobile has its own design (heading, then items); Tablet and Desktop inherit it; AMP has its own copy.</summary>
    private static DViews Sample()
    {
        var mobile = new DView(
            [new DRegion(Body, "Section")],
            [new DPlacement("prop:headline", Body, 0), new DPlacement(Heading, Body, 1), new DPlacement(DesignEditor.Body, Body, 2)]);
        return new DViews(mobile, DView.Inherit(Views.Mobile), DView.Inherit(Views.Tablet), mobile);
    }

    [Fact]
    public void Delete_hides_a_placed_part_in_this_view_only()
    {
        var views = DesignEditor.Delete(Sample(), Views.Tablet, Heading);

        DesignEditor.FindPlacement(DesignEditor.Resolve(views, Views.Tablet), Heading)!.Hidden.ShouldBeTrue();
        DesignEditor.FindPlacement(DesignEditor.Resolve(views, Views.Mobile), Heading)!.Hidden.ShouldBeFalse();
    }

    [Fact]
    public void Hiding_a_content_shown_through_the_body_places_it_where_the_body_is_and_hides_it_here()
    {
        var views = DesignEditor.Hide(Sample(), Views.Desktop, Loose);

        var desktop = DesignEditor.Resolve(views, Views.Desktop);
        DesignEditor.FindPlacement(desktop, Loose)!.Hidden.ShouldBeTrue();
        DesignEditor.Children(desktop, Body).ShouldBe(["prop:headline", Heading, Loose, DesignEditor.Body]);
        // Desktop followed Tablet, which follows Mobile: it got its own copy, and Mobile (and Tablet) still show the content
        // through the body, untouched.
        views.Desktop.Mode.ShouldBe(DView.Own);
        var mobile = DesignEditor.Resolve(views, Views.Mobile);
        DesignEditor.FindPlacement(mobile, Loose).ShouldBeNull();
        DesignEditor.Children(mobile, Body).ShouldBe(["prop:headline", Heading, DesignEditor.Body]);
    }

    [Fact]
    public void Hiding_what_is_not_on_the_page_is_refused()
    {
        var views = Sample() with { Mobile = new DView([new DRegion(Body, "Section")], [new DPlacement(Heading, Body, 0)]) };

        Should.Throw<EditException>(() => DesignEditor.Hide(views, Views.Mobile, Loose));
    }

    [Fact]
    public void Delete_removes_an_empty_region_and_hides_a_full_one()
    {
        var withEmpty = Sample() with
        {
            Mobile = Sample().Mobile with { Regions = [new DRegion(Body, "Section"), new DRegion("empty", "Row", Body)] }
        };
        var removed = DesignEditor.Delete(withEmpty, Views.Mobile, DesignEditor.RegionPrefix + "empty");
        DesignEditor.FindRegion(DesignEditor.Resolve(removed, Views.Mobile), "empty").ShouldBeNull();

        var hidden = DesignEditor.Delete(Sample(), Views.Mobile, DesignEditor.RegionPrefix + Body);
        DesignEditor.FindRegion(DesignEditor.Resolve(hidden, Views.Mobile), Body)!.Hidden.ShouldBeTrue();
    }

    [Fact]
    public void Forget_takes_a_part_out_of_every_view()
    {
        var views = DesignEditor.Forget(Sample(), Heading);

        foreach (var view in Views.All)
            DesignEditor.FindPlacement(DesignEditor.Resolve(views, view), Heading).ShouldBeNull();
    }

    // ───────────── the values form ─────────────

    private static WorkspaceBlockValue Def(string key, string kind, bool multiple = false, bool required = false, FieldValueForm? form = null) =>
        new() { Key = key, Label = key, Kind = kind, Multiple = multiple, Required = required, Form = form };

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    [Fact]
    public void The_form_writes_typed_values_and_keeps_what_it_does_not_edit()
    {
        var lookup = Json("""{"key":"regions","recursive":true}""");
        var form = ContentValues.Load("c1", "block.x", 1,
            [Def("title", "Text"), Def("count", "Integer"), Def("price", "Decimal"), Def("on", "Boolean"), Def("tags", "Keyword", multiple: true),
             Def("place", "Lookup", form: new FieldValueForm { Lookup = lookup })],
            Json("""{"title":"Old","count":3,"price":1.5,"on":true,"tags":["k1"],"place":{"key":"r1","text":"R1","path":["r0"]},"legacy":"x"}"""));

        form.Dirty.ShouldBeFalse();
        form.Values[0].Value = "New";
        form.Values[1].Value = "12";
        form.Values[3].Flag = false;
        form.Values[4].Pick([("k2", "Two"), ("k3", null)]);

        var json = form.ToJson();
        form.Dirty.ShouldBeTrue();
        json["title"]!.GetValue<string>().ShouldBe("New");
        json["count"]!.GetValue<long>().ShouldBe(12);
        json["price"]!.GetValue<decimal>().ShouldBe(1.5m);
        json["on"]!.GetValue<bool>().ShouldBeFalse();
        json["tags"]!.AsArray().Select(t => t!.GetValue<string>()).ShouldBe(["k2", "k3"]);
        form.Values[4].Names["k2"].ShouldBe("Two");
        JsonNode.DeepEquals(json["place"], JsonNode.Parse("""{"key":"r1","text":"R1","path":["r0"]}""")).ShouldBeTrue(); // a recursive lookup is kept
        form.Values[5].Editable.ShouldBeFalse();
        json["legacy"]!.GetValue<string>().ShouldBe("x");
    }

    [Fact]
    public void Emptied_values_are_left_out_and_required_ones_are_named()
    {
        var form = ContentValues.Load("c1", "block.x", 1, [Def("title", "Text", required: true), Def("note", "Text")], Json("""{"title":"T","note":"N"}"""));

        form.Values[0].Value = " ";
        form.Values[1].Value = "";

        form.ToJson().Count.ShouldBe(0);
        form.MissingRequired.Select(v => v.Def.Key).ShouldBe(["title"]);
    }

    [Fact]
    public void A_simple_lookup_is_edited_as_key_and_text()
    {
        var lookup = Json("""{"key":"cities","mode":"Autocomplete","searchFields":["name"],"minChars":2}""");
        var form = ContentValues.Load("c1", "block.x", 1, [Def("city", "Lookup", form: new FieldValueForm { Lookup = lookup })], default);

        var city = form.Values[0];
        city.Editable.ShouldBeTrue();
        city.Lookup!.MinChars.ShouldBe(2);
        city.Picked = new soft.square.net.ModularBlazor.Abstractions.Lookups.LookupItem("c-9", "Cairo");

        JsonNode.DeepEquals(form.ToJson()["city"], JsonNode.Parse("""{"key":"c-9","text":"Cairo"}""")).ShouldBeTrue();
    }

    [Fact]
    public void A_picker_lookup_is_left_to_the_editor()
    {
        ContentValues.LookupInfo.From(Json("""{"key":"cities","mode":1}"""))!.Picker.ShouldBeTrue();
        ContentValues.LookupInfo.From(Json("""{"key":"cities","mode":"Picker"}"""))!.Picker.ShouldBeTrue();
        ContentValues.LookupInfo.From(Json("""{"mode":"Picker"}""")).ShouldBeNull();
    }

    [Fact]
    public void A_pickers_answer_gives_ids_in_order_with_their_names()
    {
        var picked = ContentValuesForm.Picked(Json("""{"ids":["a","b"],"concepts":[{"id":"b","name":"Bee"}],"files":[{"id":"a","name":"a.jpg"}]}"""));

        picked.ShouldBe([("a", (string?)"a.jpg"), ("b", "Bee")]);
        ContentValuesForm.Picked(Json("""{"terms":[]}""")).ShouldBeEmpty();
    }
}
