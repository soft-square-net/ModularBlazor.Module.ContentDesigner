using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ardalis.Result;
using Ardalis.Specification;
using Mediator;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using soft.square.net.ContentDesigner.Rendering;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.TemplateAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Infrastructure.Http;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.IntegrationTests.Http;

/// <summary>
/// A content's whole values saved from the studio, on a field with DynamicFields' value rules. DynamicFields checks
/// neither a locked nor a hidden value, so what is refused is refused here; and its editor sends calculated values
/// recalculated, leaves hidden ones out and writes some values back its own way, so those saves must keep working.
/// </summary>
public class FieldRulesValuesSaveTests
{
    private const string Story = "33333333-3333-3333-3333-333333333333";
    private const string Node = "n-story";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string NewsKind = """
        {"field":{"key":"post.news","version":2,"schemaType":"NewsArticle","properties":[
          {"key":"headline","label":"Headline","kind":"Text","required":true}
        ]}}
        """;

    /// <summary>Kicker and the values after it are changed only on breaking news; Dateline and Flash show only then.</summary>
    private static readonly string StoryBlock = """
        {"field":{"key":"block.story","version":1,"schemaType":"WebPageElement","properties":[
          {"key":"name","label":"Name","kind":"Text"},
          {"key":"note","label":"Note","kind":"Text"},
          {"key":"byline","label":"Byline","kind":"Text","rules":{"formula":"concat(\"By \", name)"}},
          {"key":"breaking","label":"Breaking","kind":"Boolean"},
          {"key":"kicker","label":"Kicker","kind":"Text","rules":{"enabledWhen":ON_BREAKING}},
          {"key":"urgent","label":"Urgent","kind":"Boolean","rules":{"enabledWhen":ON_BREAKING}},
          {"key":"seats","label":"Seats","kind":"Decimal","rules":{"enabledWhen":ON_BREAKING}},
          {"key":"embargo","label":"Embargo","kind":"DateTime","rules":{"enabledWhen":ON_BREAKING}},
          {"key":"place","label":"Place","kind":"Lookup","rules":{"enabledWhen":ON_BREAKING}},
          {"key":"desks","label":"Desks","kind":"Text","multiple":true,"rules":{"enabledWhen":ON_BREAKING}},
          {"key":"dateline","label":"Dateline","kind":"Text","rules":{"visibleWhen":ON_BREAKING}},
          {"key":"flash","label":"Flash","kind":"Text","rules":{"formula":"upper(name)","visibleWhen":ON_BREAKING}},
          {"key":"origin","label":"Origin","kind":"Text","rules":{"formula":"coalesce(dateline, name)"}},
          {"key":"letters","label":"Letters","kind":"Integer","rules":{"formula":"len(name)"}},
          {"key":"price","label":"Price","kind":"Decimal"},
          {"key":"total","label":"Total","kind":"Decimal","rules":{"formula":"price * 1.5"}},
          {"key":"paid","label":"Paid","kind":"Boolean","rules":{"formula":"price > 0"}},
          {"key":"tag","label":"Tag","kind":"Text","rules":{"formula":"if(empty(price), '', concat(price, ' EGP'))"}},
          {"key":"starts","label":"Starts","kind":"Date"},
          {"key":"ends","label":"Ends","kind":"Date","rules":{"formula":"addDays(starts, 2)"}}
        ]}}
        """.Replace("ON_BREAKING", """{"match":"All","tests":[{"key":"breaking","op":"Is","to":["true"]}]}""");

    /// <summary>DynamicFields' <c>GET /fields/{key}/versions/{n}</c>, answering with the fields above.</summary>
    private sealed class DynamicFields(string story) : HttpMessageHandler, IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.RequestUri!.AbsolutePath switch
            {
                "/api/dynamicfields/fields/post.news/versions/2" => NewsKind,
                "/api/dynamicfields/fields/block.story/versions/1" => story,
                _ => null
            };
            return Task.FromResult(body is null
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") });
        }
    }

    private const string Ordinary = """{"name":"Mona","note":"old","byline":"By Mona","breaking":false,"kicker":"Old kicker"}""";

    /// <summary>The story's field as DynamicFields answers it.</summary>
    private string _field = StoryBlock;

    private readonly IContentApi _content = Substitute.For<IContentApi>();
    private readonly ISender _sender = Substitute.For<ISender>();

    /// <summary>The values Content was asked to save for the content, and the translation it was asked to save.</summary>
    private JsonElement? _saved;
    private IReadOnlyDictionary<string, OverlayText>? _arabic;

    public FieldRulesValuesSaveTests()
    {
        _sender.Send(Arg.Any<GetWorkspaceQuery>(), Arg.Any<CancellationToken>()).Returns(Result<WorkspaceDto>.Success(
            new WorkspaceDto(new WorkspacePost(7, "pub-7", "T", "post.news", 2, 4, null), [], null!, [],
                new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyList<string>>>(), null)));
        _content.When(c => c.EditContentAsync(Story, Arg.Any<int>(), Arg.Any<JsonElement>(), Arg.Any<CancellationToken>()))
            .Do(call => _saved = call.Arg<JsonElement>().GetProperty("content").Clone());
        _content.When(c => c.SetPostTranslationAsync(7, Arg.Any<int>(), "ar",
                Arg.Any<IReadOnlyDictionary<string, IReadOnlyDictionary<string, OverlayText>>>(), Arg.Any<CancellationToken>()))
            .Do(call => _arabic = call.Arg<IReadOnlyDictionary<string, IReadOnlyDictionary<string, OverlayText>>>().GetValueOrDefault(Node));
        Holds(Ordinary);
    }

    private static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    /// <summary>Gives the story's value <paramref name="key"/> these rules in place of its own.</summary>
    private void Rules(string key, string rules)
    {
        var field = JsonNode.Parse(_field)!;
        field["field"]!["properties"]!.AsArray().Single(p => (string?)p!["key"] == key)!["rules"] = JsonNode.Parse(rules);
        _field = field.ToJsonString();
    }

    /// <summary>Gives the story one more value, as DynamicFields describes it.</summary>
    private void Adds(string value)
    {
        var field = JsonNode.Parse(_field)!;
        field["field"]!["properties"]!.AsArray().Add(JsonNode.Parse(value));
        _field = field.ToJsonString();
    }

    /// <summary>What Content has: the story with these values, and their Arabic texts when given.</summary>
    private void Holds(string values, Dictionary<string, string>? arabic = null)
    {
        var node = JsonSerializer.SerializeToElement(new
        {
            nodeId = Node, schemaId = "block.story", schemaVersion = 1, content = Json(values), style = new { }, children = Array.Empty<object>()
        });
        var document = JsonSerializer.SerializeToElement(new
        {
            schemaId = "post.news", schemaVersion = 2, content = new { headline = "H" }, style = new { }, children = new[] { node }
        });
        var post = new ContentPost(7, "pub-7", null, "T", "post.news", 2, 4, document,
            [new PostContentInfo(Story, Node, "block.story", 1, 0, false, 3, null, null, "draft")]);
        if (arabic is not null)
            post = post with
            {
                Overlays = [new PostOverlay("ar", new Dictionary<string, IReadOnlyDictionary<string, OverlayText>>
                {
                    [Node] = arabic.ToDictionary(t => t.Key, t => new OverlayText(JsonSerializer.SerializeToElement(t.Value), "h"))
                })]
            };
        _content.GetPostAsync(7, Arg.Any<CancellationToken>()).Returns(post);
        _content.GetContentAsync(Story, Arg.Any<CancellationToken>()).Returns(new LibraryContentDetail(
            new LibraryContent(Story, Node, "block.story", 1, "draft", 3, null, null, null, DateTimeOffset.UnixEpoch), node, Version: 9));
    }

    /// <summary>The studio saves these as the content's values, over DynamicFields' real client.</summary>
    private async Task<Result<WorkspaceDto>> Save(string values, string? culture = null)
    {
        var fields = new DynamicFields(_field);
        var options = Options.Create(new ContentDesignerOptions { ApiBaseUrl = "http://gateway" });
        var gateway = new Gateway(fields.CreateClient("gateway"), new HttpContextAccessor { HttpContext = new DefaultHttpContext() },
            Substitute.For<ITenantContext>(), new ServiceTokenSource(fields, options), options);
        var api = new FieldsApi(gateway, new MemoryCache(new MemoryCacheOptions()), Substitute.For<ITenantContext>());
        var workbench = new DesignWorkbench(api, Substitute.For<IReadRepository<BlockTemplate>>(), options,
            new PageRenderer(new ServiceCollection().BuildServiceProvider(), NullLoggerFactory.Instance),
            Substitute.For<ITenantContext>(), Substitute.For<ITermsApi>());
        return await new EditContentValuesHandler(_content, workbench, _sender)
            .Handle(new EditContentValuesCommand(7, Story, Json(values), null, culture), Ct);
    }

    private static string Said(Result<WorkspaceDto> result) =>
        string.Join("; ", result.Errors.Concat(result.ValidationErrors.Select(e => e.ErrorMessage)));

    private void Refused(Result<WorkspaceDto> result, params string[] messages)
    {
        result.Status.ShouldBe(ResultStatus.Invalid, Said(result));
        result.ValidationErrors.Select(e => e.ErrorMessage).ShouldBe(messages);
        _saved.ShouldBeNull();
        _arabic.ShouldBeNull();
    }

    // ───────────── locked until a condition holds ─────────────

    [Theory]
    [InlineData("""{"name":"Mona","note":"old","byline":"By Mona","breaking":false,"kicker":"New kicker"}""")]
    [InlineData("""{"name":"Mona","note":"old","byline":"By Mona","breaking":false}""")]
    public async Task A_value_is_neither_changed_nor_cleared_while_its_condition_does_not_hold(string values) =>
        Refused(await Save(values), "'Kicker' is locked until its condition is met.");

    [Fact]
    public async Task A_change_elsewhere_does_not_carry_a_locked_value_with_it() =>
        Refused(await Save("""{"name":"Mona","note":"new","byline":"By Mona","breaking":false,"kicker":"New kicker"}"""),
            "'Kicker' is locked until its condition is met.");

    [Fact]
    public async Task A_value_is_not_changed_in_the_save_that_locks_it()
    {
        Holds("""{"breaking":true,"kicker":"Old kicker"}""");

        Refused(await Save("""{"breaking":false,"kicker":"New kicker"}"""), "'Kicker' is locked until its condition is met.");
    }

    [Fact]
    public async Task A_value_is_changed_in_the_save_that_meets_its_condition()
    {
        var result = await Save("""{"name":"Mona","note":"old","byline":"By Mona","breaking":true,"kicker":"Urgent"}""");

        result.IsSuccess.ShouldBeTrue(Said(result));
        _saved!.Value.GetProperty("kicker").GetString().ShouldBe("Urgent");
    }

    [Fact]
    public async Task A_locked_value_sent_back_as_it_is_does_not_stop_the_save()
    {
        var result = await Save("""{"name":"Mona","note":"new","byline":"By Mona","breaking":false,"kicker":"Old kicker"}""");

        result.IsSuccess.ShouldBeTrue(Said(result));
        _saved!.Value.GetProperty("note").GetString().ShouldBe("new");
    }

    [Theory]
    [InlineData(""" "kicker":"  Old kicker " """, """ "kicker":"Old kicker" """)] // the editor trims text
    [InlineData(""" "kicker":"" """, """ "breaking":false """)] // and leaves an empty value out
    [InlineData(""" "breaking":false """, """ "urgent":false """)] // it sends a box nobody ticked as no
    [InlineData(""" "seats":"12.50" """, """ "seats":12.5 """)] // a number as a number
    [InlineData(""" "embargo":"2026-12-20T08:30:15Z" """, """ "embargo":"2026-12-20T10:30:00+02:00" """)] // a moment in the browser's zone, without seconds
    [InlineData(""" "place":{"key":"eg","text":"Egypt","url":"/eg"} """, """ "place":{"key":"eg","text":"Egypt"} """)] // a lookup item as its key and text
    [InlineData(""" "desks":["news"," ","sport"] """, """ "desks":["news","sport"] """)] // a list without its empty items
    public async Task A_locked_value_the_editor_only_writes_differently_has_not_changed(string held, string sent)
    {
        Holds("{\"note\":\"old\"," + held + "}");

        var result = await Save("{\"note\":\"new\"," + sent + "}");

        result.IsSuccess.ShouldBeTrue(Said(result));
    }

    [Theory]
    [InlineData(""" "urgent":false """, """ "urgent":true """, "Urgent")]
    [InlineData(""" "seats":12.5 """, """ "seats":13 """, "Seats")]
    [InlineData(""" "embargo":"2026-12-20T08:30:15Z" """, """ "embargo":"2026-12-20T11:30:00+02:00" """, "Embargo")]
    [InlineData(""" "place":{"key":"eg","text":"Egypt"} """, """ "place":{"key":"jo","text":"Jordan"} """, "Place")]
    [InlineData(""" "desks":["news","sport"] """, """ "desks":["news"] """, "Desks")]
    public async Task A_locked_value_of_any_kind_is_not_changed(string held, string sent, string label)
    {
        Holds("{" + held + "}");

        Refused(await Save("{" + sent + "}"), $"'{label}' is locked until its condition is met.");
    }

    // ───────────── hidden until a condition holds ─────────────

    [Fact]
    public async Task A_hidden_value_is_not_set() =>
        Refused(await Save("""{"name":"Mona","note":"old","byline":"By Mona","breaking":false,"kicker":"Old kicker","dateline":"Cairo"}"""),
            "'Dateline' is hidden by a rule of its field.");

    [Fact]
    public async Task A_hidden_value_the_editor_leaves_out_is_saved_without()
    {
        Holds("""{"note":"old","breaking":false,"dateline":"Cairo"}""");

        var result = await Save("""{"note":"old","breaking":false}""");

        result.IsSuccess.ShouldBeTrue(Said(result));
        _saved!.Value.TryGetProperty("dateline", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task A_value_is_set_in_the_save_that_shows_it()
    {
        var result = await Save("""{"name":"Mona","note":"old","byline":"By Mona","breaking":true,"kicker":"Old kicker","dateline":"Cairo","flash":"MONA"}""");

        result.IsSuccess.ShouldBeTrue(Said(result));
        _saved!.Value.GetProperty("dateline").GetString().ShouldBe("Cairo");
    }

    [Fact]
    public async Task A_calculated_value_that_is_hidden_is_hidden_first() =>
        Refused(await Save("""{"name":"Mona","note":"old","byline":"By Mona","breaking":false,"kicker":"Old kicker","flash":"TYPED"}"""),
            "'Flash' is hidden by a rule of its field.");

    // ───────────── calculated ─────────────

    [Theory]
    [InlineData("""{"name":"Mona","note":"old","byline":"By somebody else","breaking":false,"kicker":"Old kicker"}""")]
    [InlineData("""{"name":"Mona","note":"old","breaking":false,"kicker":"Old kicker"}""")]
    public async Task A_calculated_value_is_neither_typed_over_nor_cleared(string values) =>
        Refused(await Save(values), "'Byline' is calculated from other values: it cannot be typed.");

    [Fact]
    public async Task A_calculated_value_is_saved_recalculated_from_a_changed_value()
    {
        var result = await Save("""{"name":"Omar","note":"old","byline":"By Omar","breaking":false,"kicker":"Old kicker"}""");

        result.IsSuccess.ShouldBeTrue(Said(result));
        _saved!.Value.GetProperty("byline").GetString().ShouldBe("By Omar");
    }

    [Fact]
    public async Task A_result_that_was_out_of_date_is_saved_with_any_other_change()
    {
        // The name was edited in place on the canvas since, which works no formula out.
        Holds("""{"name":"Omar","note":"old","byline":"By Mona"}""");

        var result = await Save("""{"name":"Omar","note":"new","byline":"By Omar"}""");

        result.IsSuccess.ShouldBeTrue(Said(result));
        _saved!.Value.GetProperty("byline").GetString().ShouldBe("By Omar");
    }

    [Fact]
    public async Task A_result_that_was_out_of_date_is_saved_on_its_own()
    {
        Holds("""{"name":"Omar","note":"old","byline":"By Mona"}""");

        var result = await Save("""{"name":"Omar","note":"old","byline":"By Omar"}""");

        result.IsSuccess.ShouldBeTrue(Said(result));
        _saved!.Value.GetProperty("byline").GetString().ShouldBe("By Omar");
    }

    [Fact]
    public async Task A_result_sent_back_as_it_was_shown_does_not_stop_the_save()
    {
        // Out of date, and from something that works no formula out: nobody typed it.
        Holds("""{"name":"Omar","note":"old","byline":"By Mona"}""");

        var result = await Save("""{"name":"Omar","note":"new","byline":"By Mona"}""");

        result.IsSuccess.ShouldBeTrue(Said(result));
    }

    [Theory]
    [InlineData("""{"name":"Mona","note":"new","byline":"By somebody else","breaking":false,"kicker":"Old kicker"}""")] // with a value it does not read
    [InlineData("""{"name":"Omar","note":"old","byline":"By somebody else","breaking":false,"kicker":"Old kicker"}""")] // with the value it reads
    [InlineData("""{"name":"Omar","note":"old","byline":"By Mona Ali","breaking":false,"kicker":"Old kicker"}""")] // close to a result
    [InlineData("""{"name":"Mona","note":"new","breaking":false,"kicker":"Old kicker"}""")] // cleared
    public async Task Another_change_in_the_save_does_not_carry_a_typed_result_with_it(string values) =>
        Refused(await Save(values), "'Byline' is calculated from other values: it cannot be typed.");

    [Theory]
    [InlineData(""" "price":10,"total":15 """, """ "price":20,"total":30.0 """)]
    [InlineData(""" "price":10,"total":15 """, """ "note":"the price is gone, and its total with it" """)]
    [InlineData(""" "price":0,"paid":false """, """ "price":20,"paid":true """)]
    [InlineData(""" "price":20,"paid":true """, """ "price":0,"paid":false """)]
    [InlineData(""" "name":"Mona","letters":4 """, """ "name":"Omar Ali","letters":8 """)]
    [InlineData(""" "starts":"2026-12-20","ends":"2026-12-22" """, """ "starts":"2026-12-30","ends":"2027-01-01" """)]
    [InlineData(""" "breaking":true,"dateline":"Cairo","name":"Mona","origin":"Cairo" """, """ "breaking":false,"name":"Mona","origin":"Mona" """)] // what hides is read as empty
    [InlineData(""" "breaking":false,"dateline":"Cairo","name":"Mona","origin":"Giza" """, """ "breaking":false,"dateline":"Cairo","name":"Mona","origin":"Mona" """)] // and so is what is hidden but sent
    public async Task What_the_formula_gives_for_the_values_sent_is_saved(string held, string sent)
    {
        Holds("{" + held + "}");

        var result = await Save("{" + sent + "}");

        result.IsSuccess.ShouldBeTrue(Said(result));
        _saved.ShouldNotBeNull();
    }

    [Theory]
    [InlineData(""" "price":10,"total":15 """, """ "price":20,"total":31 """, "Total")]
    [InlineData(""" "price":10,"total":15 """, """ "total":99 """, "Total")] // with no price there is no total
    [InlineData(""" "price":0,"paid":false """, """ "price":0,"note":"new","paid":true """, "Paid")]
    [InlineData(""" "name":"Mona","letters":4 """, """ "name":"Mona","note":"new","letters":99 """, "Letters")]
    [InlineData(""" "starts":"2026-12-20","ends":"2026-12-22" """, """ "starts":"2026-12-24","ends":"2026-12-31" """, "Ends")]
    [InlineData(""" "breaking":true,"dateline":"Cairo","name":"Mona","origin":"Cairo" """, """ "breaking":false,"name":"Mona","origin":"Giza" """, "Origin")]
    public async Task What_the_formula_does_not_give_is_refused(string held, string sent, string label)
    {
        Holds("{" + held + "}");

        Refused(await Save("{" + sent + "}"), $"'{label}' is calculated from other values: it cannot be typed.");
    }

    [Fact]
    public async Task A_typed_result_is_not_saved_as_a_translation()
    {
        Holds(Ordinary, new() { ["name"] = "منى" });

        Refused(await Save("""{"name":"منى","note":"old","byline":"كتبه شخص آخر","breaking":false,"kicker":"Old kicker"}""", "ar"),
            "'Byline' is calculated from other values: it cannot be typed.");
    }

    [Fact]
    public async Task A_formula_of_a_newer_DynamicFields_takes_a_result_that_comes_with_another_change()
    {
        _field = StoryBlock.Replace("concat(", "soundex(");

        var result = await Save("""{"name":"Mona","note":"new","byline":"M500","breaking":false,"kicker":"Old kicker"}""");

        result.IsSuccess.ShouldBeTrue(Said(result));
        _saved!.Value.GetProperty("byline").GetString().ShouldBe("M500");
    }

    [Fact]
    public async Task A_formula_of_a_newer_DynamicFields_is_still_not_typed_over_on_its_own()
    {
        _field = StoryBlock.Replace("concat(", "soundex(");

        Refused(await Save("""{"name":"Mona","note":"old","byline":"M500","breaking":false,"kicker":"Old kicker"}"""),
            "'Byline' is calculated from other values: it cannot be typed.");
    }

    [Fact]
    public async Task A_save_that_changes_nothing_is_not_refused()
    {
        var result = await Save(Ordinary);

        result.IsSuccess.ShouldBeTrue(Said(result));
    }

    // ───────────── together, and in a translation ─────────────

    [Fact]
    public async Task Every_value_that_may_not_change_is_named() =>
        Refused(await Save("""{"name":"Mona","note":"old","byline":"By Mona","breaking":false,"kicker":"New kicker","dateline":"Cairo"}"""),
            "'Kicker' is locked until its condition is met.", "'Dateline' is hidden by a rule of its field.");

    [Fact]
    public async Task A_locked_value_is_not_translated_over()
    {
        Holds(Ordinary, new() { ["kicker"] = "عاجل" });

        Refused(await Save("""{"name":"Mona","note":"old","byline":"By Mona","breaking":false,"kicker":"هام"}""", "ar"),
            "'Kicker' is locked until its condition is met.");
    }

    [Fact]
    public async Task The_translation_of_a_hidden_value_the_editor_leaves_out_stays()
    {
        Holds("""{"note":"old","breaking":false,"dateline":"Cairo"}""", new() { ["note"] = "قديم", ["dateline"] = "القاهرة" });

        var result = await Save("""{"note":"جديد","breaking":false}""", "ar");

        result.IsSuccess.ShouldBeTrue(Said(result));
        _arabic!["note"].Value.GetString().ShouldBe("جديد");
        _arabic["dateline"].Value.GetString().ShouldBe("القاهرة");
    }

    [Fact]
    public async Task The_translation_of_a_value_that_shows_is_still_removed_by_emptying_it()
    {
        Holds(Ordinary, new() { ["note"] = "قديم" });

        var result = await Save("""{"name":"Mona","byline":"By Mona","breaking":false,"kicker":"Old kicker"}""", "ar");

        result.IsSuccess.ShouldBeTrue(Said(result));
        await _content.Received(1).SetPostTranslationAsync(7, 4, "ar",
            Arg.Is<IReadOnlyDictionary<string, IReadOnlyDictionary<string, OverlayText>>>(n => !n.ContainsKey(Node)), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_text_calculated_from_translated_values_is_saved_as_a_translation()
    {
        Holds(Ordinary, new() { ["name"] = "منى" });

        var result = await Save("""{"name":"منى","note":"old","byline":"By منى","breaking":false,"kicker":"Old kicker"}""", "ar");

        result.IsSuccess.ShouldBeTrue(Said(result));
        _arabic!["byline"].Value.GetString().ShouldBe("By منى");
    }

    // ───────────── calculated, saved in a translation ─────────────
    //
    // DynamicFields' editor works the calculated values out from the texts it was given, so in Arabic it answers the
    // Arabic texts' results. The post's own results come from its own values.

    [Theory]
    [InlineData("letters", "len(name)", """{"name":"Mona","letters":4}""", """{"name":"منى","letters":3}""")]
    [InlineData("total", "len(name) * 1.5", """{"name":"Mona","total":6}""", """{"name":"منى","total":4.5}""")]
    [InlineData("paid", "name = 'Mona'", """{"name":"Mona","paid":true}""", """{"name":"منى","paid":false}""")]
    [InlineData("ends", "addDays(starts, len(name))", """{"name":"Mona","starts":"2026-12-20","ends":"2026-12-24"}""", """{"name":"منى","starts":"2026-12-20","ends":"2026-12-23"}""")]
    public async Task A_result_worked_out_from_a_translated_text_is_not_saved_over_the_originals(string key, string formula, string held, string sent)
    {
        Rules(key, JsonSerializer.Serialize(new { formula }));
        Holds(held, new() { ["name"] = "منى" });

        var result = await Save(sent, "ar");

        result.IsSuccess.ShouldBeTrue(Said(result));
        // Nothing of the post's own changed, so Content is not asked to save the content; nothing was translated either.
        _saved.ShouldBeNull();
        _arabic.ShouldBeNull();
    }

    [Fact]
    public async Task The_originals_results_are_worked_out_again_when_a_value_changes_in_the_translation()
    {
        Holds("""{"name":"Mona","letters":4,"price":10,"total":15}""", new() { ["name"] = "منى" });

        var result = await Save("""{"name":"منى","letters":3,"price":20,"total":30}""", "ar");

        result.IsSuccess.ShouldBeTrue(Said(result));
        _saved!.Value.GetProperty("name").GetString().ShouldBe("Mona");
        _saved.Value.GetProperty("price").GetDecimal().ShouldBe(20);
        _saved.Value.GetProperty("total").GetDecimal().ShouldBe(30);
        _saved.Value.GetProperty("letters").GetInt32().ShouldBe(4);
    }

    [Fact]
    public async Task The_originals_result_follows_a_changed_value_even_when_the_translations_result_does_not_move()
    {
        // 4 letters and 10 were 14; in Arabic 3 letters and 11 are 14 too.
        Rules("total", """{"formula":"len(name) + price"}""");
        Holds("""{"name":"Mona","price":10,"total":14}""", new() { ["name"] = "منى" });

        var result = await Save("""{"name":"منى","price":11,"total":14}""", "ar");

        result.IsSuccess.ShouldBeTrue(Said(result));
        _saved!.Value.GetProperty("total").GetDecimal().ShouldBe(15);
    }

    [Fact]
    public async Task A_text_calculated_from_a_value_that_is_not_translated_is_saved_to_the_original()
    {
        Holds("""{"name":"Mona","price":10,"tag":"10 EGP"}""", new() { ["name"] = "منى" });

        var result = await Save("""{"name":"منى","price":20,"tag":"20 EGP"}""", "ar");

        result.IsSuccess.ShouldBeTrue(Said(result));
        _saved!.Value.GetProperty("tag").GetString().ShouldBe("20 EGP");
        _arabic.ShouldBeNull();
    }

    [Fact]
    public async Task A_translation_of_a_text_that_comes_out_the_same_in_both_languages_is_removed()
    {
        Holds("""{"note":"old","price":10,"tag":"10 EGP"}""", new() { ["note"] = "قديم", ["tag"] = "10 EGP" });

        var result = await Save("""{"note":"قديم","price":20,"tag":"20 EGP"}""", "ar");

        result.IsSuccess.ShouldBeTrue(Said(result));
        _saved!.Value.GetProperty("tag").GetString().ShouldBe("20 EGP");
        _arabic!.Keys.ShouldBe(["note"]);
    }

    [Fact]
    public async Task A_calculated_text_the_original_does_not_have_yet_is_worked_out_in_its_own_language()
    {
        Holds("""{"name":"Mona"}""", new() { ["name"] = "منى" });

        var result = await Save("""{"name":"منى","byline":"By منى"}""", "ar");

        result.IsSuccess.ShouldBeTrue(Said(result));
        _saved!.Value.GetProperty("name").GetString().ShouldBe("Mona");
        _saved.Value.GetProperty("byline").GetString().ShouldBe("By Mona");
        _arabic!["byline"].Value.GetString().ShouldBe("By منى");
        _arabic["byline"].SourceHash.ShouldBe(PostLanguages.SourceHash(Json("\"By Mona\"")));
        _arabic["name"].Value.GetString().ShouldBe("منى");
    }

    [Fact]
    public async Task A_calculated_text_that_was_out_of_date_is_worked_out_again_under_its_translation()
    {
        // The name was edited in place on the canvas since, which works no formula out.
        Holds("""{"name":"Omar","byline":"By Mona"}""", new() { ["name"] = "عمر" });

        var result = await Save("""{"name":"عمر","byline":"By عمر"}""", "ar");

        result.IsSuccess.ShouldBeTrue(Said(result));
        _saved!.Value.GetProperty("byline").GetString().ShouldBe("By Omar");
        _arabic!["byline"].Value.GetString().ShouldBe("By عمر");
        _arabic["byline"].SourceHash.ShouldBe(PostLanguages.SourceHash(Json("\"By Omar\"")));
    }

    [Fact]
    public async Task A_save_that_only_translates_leaves_a_result_that_was_sent_back_as_it_was_shown()
    {
        Holds("""{"name":"Omar","note":"old","byline":"By Mona"}""", new() { ["note"] = "قديم" });

        var result = await Save("""{"name":"Omar","note":"جديد","byline":"By Mona"}""", "ar");

        result.IsSuccess.ShouldBeTrue(Said(result));
        _saved.ShouldBeNull();
        _arabic!.Keys.ShouldBe(["note"]);
        _arabic["note"].Value.GetString().ShouldBe("جديد");
    }

    [Fact]
    public async Task A_calculated_value_hidden_only_in_the_translation_keeps_the_originals_result()
    {
        Rules("total", """{"formula":"price * 1.5","visibleWhen":{"match":"All","tests":[{"key":"letters","op":"GreaterThan","to":["3"]}]}}""");
        Holds("""{"name":"Mona","letters":4,"price":10,"total":15,"paid":true,"tag":"10 EGP"}""", new() { ["name"] = "منى" });

        var result = await Save("""{"name":"منى","letters":3,"price":10,"paid":true,"tag":"10 EGP"}""", "ar");

        result.IsSuccess.ShouldBeTrue(Said(result));
        _saved.ShouldBeNull();
    }

    [Fact]
    public async Task A_calculated_value_that_shows_only_in_the_translation_is_not_saved()
    {
        Rules("flash", """{"formula":"upper(name)","visibleWhen":{"match":"All","tests":[{"key":"letters","op":"LessThan","to":["4"]}]}}""");
        Holds("""{"name":"Mona","letters":4}""", new() { ["name"] = "منى" });

        var result = await Save("""{"name":"منى","letters":3,"flash":"منى"}""", "ar");

        result.IsSuccess.ShouldBeTrue(Said(result));
        _saved.ShouldBeNull();
        _arabic.ShouldBeNull();
    }

    [Fact]
    public async Task A_value_that_shows_only_in_the_translation_is_still_not_set()
    {
        Rules("dateline", """{"visibleWhen":{"match":"All","tests":[{"key":"letters","op":"LessThan","to":["4"]}]}}""");
        Holds("""{"name":"Mona","letters":4}""", new() { ["name"] = "منى" });

        Refused(await Save("""{"name":"منى","letters":3,"dateline":"القاهرة"}""", "ar"), "'Dateline' is hidden by a rule of its field.");
    }

    [Fact]
    public async Task The_translation_of_a_value_hidden_only_in_the_translation_stays()
    {
        Rules("dateline", """{"visibleWhen":{"match":"All","tests":[{"key":"letters","op":"GreaterThan","to":["3"]}]}}""");
        Holds("""{"name":"Mona","letters":4,"note":"old","dateline":"Cairo"}""",
            new() { ["name"] = "منى", ["note"] = "قديم", ["dateline"] = "القاهرة" });

        var result = await Save("""{"name":"منى","letters":3,"note":"جديد"}""", "ar");

        result.IsSuccess.ShouldBeTrue(Said(result));
        _saved.ShouldBeNull();
        _arabic!["note"].Value.GetString().ShouldBe("جديد");
        _arabic["dateline"].Value.GetString().ShouldBe("القاهرة");
    }

    [Fact]
    public async Task A_condition_on_a_calculated_value_reads_the_originals_result()
    {
        Rules("kicker", """{"enabledWhen":{"match":"All","tests":[{"key":"letters","op":"AtMost","to":["3"]}]}}""");
        Holds("""{"name":"Mona","letters":4,"kicker":"Old kicker"}""", new() { ["name"] = "منى" });

        Refused(await Save("""{"name":"منى","letters":3,"kicker":"عاجل"}""", "ar"), "'Kicker' is locked until its condition is met.");
    }

    [Fact]
    public async Task A_formula_of_a_newer_DynamicFields_keeps_the_originals_result_under_a_translated_text()
    {
        _field = StoryBlock.Replace("len(name)", "syllables(name)");
        Holds("""{"name":"Mona","letters":2}""", new() { ["name"] = "منى" });

        var result = await Save("""{"name":"منى","letters":1}""", "ar");

        result.IsSuccess.ShouldBeTrue(Said(result));
        _saved.ShouldBeNull();
    }

    [Fact]
    public async Task A_formula_of_a_newer_DynamicFields_takes_the_editors_result_while_no_text_is_translated()
    {
        _field = StoryBlock.Replace("price * 1.5", "vat(price)");
        // The content has an Arabic text, but none of the texts it holds now is translated.
        Holds("""{"price":10,"total":11.4}""", new() { ["kicker"] = "عاجل" });

        var result = await Save("""{"price":20,"total":22.8}""", "ar");

        result.IsSuccess.ShouldBeTrue(Said(result));
        _saved!.Value.GetProperty("price").GetDecimal().ShouldBe(20);
        _saved.Value.GetProperty("total").GetDecimal().ShouldBe(22.8m);
    }

    [Theory]
    [InlineData("""{"name":"Mona","note":"old","byline":"x","breaking":false,"kicker":"Old kicker"}""", "«Byline» تُحسب من قيم أخرى: لا يمكن كتابتها.")]
    [InlineData("""{"name":"Mona","note":"new","byline":"x","breaking":false,"kicker":"Old kicker"}""", "«Byline» تُحسب من قيم أخرى: لا يمكن كتابتها.")]
    [InlineData("""{"name":"Mona","note":"old","byline":"By Mona","breaking":false,"kicker":"x"}""", "«Kicker» مقفلة حتى يتحقق شرطها.")]
    [InlineData("""{"name":"Mona","note":"old","byline":"By Mona","breaking":false,"kicker":"Old kicker","dateline":"x"}""", "«Dateline» مخفية بقاعدة من قواعد حقلها.")]
    public async Task The_refusal_is_in_the_callers_language(string values, string message)
    {
        var before = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = new CultureInfo("ar");
            Refused(await Save(values), message);
        }
        finally { CultureInfo.CurrentUICulture = before; }
    }

    // ───────────── hidden only in the translation ─────────────
    //
    // DynamicFields' editor leaves out what the field's conditions hide, and reads them on the texts it was given. So a
    // value the Arabic texts hide is missing from a save in Arabic, and nobody cleared it.

    /// <summary>Holds on the English name, and not on the Arabic one.</summary>
    private const string WhileMona = """{"match":"All","tests":[{"key":"name","op":"Is","to":["Mona"]}]}""";

    private const string WhileBreaking = """{"match":"All","tests":[{"key":"breaking","op":"Is","to":["true"]}]}""";

    private static Dictionary<string, string> Arabic => new() { ["name"] = "منى", ["note"] = "قديم" };

    [Fact]
    public async Task A_value_hidden_only_in_the_translation_is_not_deleted_by_a_save_in_it()
    {
        Rules("price", $$"""{"visibleWhen":{{WhileMona}}}""");
        Holds("""{"name":"Mona","note":"old","price":10}""", Arabic);

        var result = await Save("""{"name":"منى","note":"جديد"}""", "ar");

        result.IsSuccess.ShouldBeTrue(Said(result));
        // Nothing of the post's own changed, the price included, so Content is not asked to save the content.
        _saved.ShouldBeNull();
        _arabic!["note"].Value.GetString().ShouldBe("جديد");
    }

    [Theory]
    [InlineData("Decimal", false, "10")]
    [InlineData("Boolean", false, "true")]
    [InlineData("Date", false, "\"2026-12-20\"")]
    [InlineData("DateTime", false, "\"2026-12-20T08:30:15Z\"")]
    [InlineData("Url", false, "\"https://example.com/story\"")]
    [InlineData("Choice", false, "\"online\"")]
    [InlineData("Asset", false, "\"6d4f0a57-6a0e-4a43-9a43-0f3a7a1c2b10\"")]
    [InlineData("Integer", true, "[3,5]")]
    [InlineData("Choice", true, """["online","in person"]""")]
    [InlineData("Text", true, """["news","sport"]""")]
    [InlineData("Lookup", false, """{"key":"eg","text":"Egypt","url":"/eg"}""")]
    [InlineData("Lookup", false, """{"key":"giza","text":"Giza","path":[{"key":"eg","text":"Egypt"}]}""")]
    [InlineData("Lookup", true, """[{"key":"eg","text":"Egypt"},{"key":"jo","text":"Jordan"}]""")]
    public async Task A_value_of_any_kind_hidden_only_in_the_translation_stays_as_it_is(string kind, bool multiple, string held)
    {
        Adds(JsonSerializer.Serialize(new { key = "extra", label = "Extra", kind, multiple, rules = new { visibleWhen = Json(WhileMona) } }));
        Holds("""{"name":"Mona","note":"old","extra":HELD}""".Replace("HELD", held), Arabic);

        var result = await Save("""{"name":"منى","note":"جديد"}""", "ar");

        result.IsSuccess.ShouldBeTrue(Said(result));
        _saved.ShouldBeNull();
        _arabic!["note"].Value.GetString().ShouldBe("جديد");
    }

    [Fact]
    public async Task What_the_save_changes_is_saved_with_the_value_it_could_not_see()
    {
        Rules("price", $$"""{"visibleWhen":{{WhileMona}}}""");
        Holds("""{"name":"Mona","price":10}""", Arabic);

        var result = await Save("""{"name":"منى","starts":"2026-12-20","ends":"2026-12-22"}""", "ar");

        result.IsSuccess.ShouldBeTrue(Said(result));
        _saved!.Value.GetProperty("starts").GetString().ShouldBe("2026-12-20");
        _saved.Value.GetProperty("price").GetDecimal().ShouldBe(10);
        _saved.Value.GetProperty("total").GetDecimal().ShouldBe(15);
    }

    [Fact]
    public async Task The_originals_results_are_worked_out_from_the_value_hidden_only_in_the_translation()
    {
        Rules("price", $$"""{"visibleWhen":{{WhileMona}}}""");
        Holds("""{"name":"Mona","note":"old","byline":"By Mona","origin":"Mona","letters":4,"price":10,"total":15,"paid":true,"tag":"10 EGP"}""",
            new() { ["name"] = "منى", ["note"] = "قديم", ["byline"] = "By منى", ["origin"] = "منى" });

        // With no price to read, the editor answers no total, no tag, and not paid.
        var result = await Save("""{"name":"منى","note":"جديد","byline":"By منى","origin":"منى","letters":3,"paid":false}""", "ar");

        result.IsSuccess.ShouldBeTrue(Said(result));
        _saved.ShouldBeNull();
        _arabic!["note"].Value.GetString().ShouldBe("جديد");
    }

    [Fact]
    public async Task A_value_hidden_only_by_the_translations_calculated_result_stays()
    {
        // Four letters show it: Mona has them, منى has three.
        Rules("price", """{"visibleWhen":{"match":"All","tests":[{"key":"letters","op":"GreaterThan","to":["3"]}]}}""");
        Holds("""{"name":"Mona","note":"old","letters":4,"price":10}""", Arabic);

        var result = await Save("""{"name":"منى","note":"جديد","letters":3}""", "ar");

        result.IsSuccess.ShouldBeTrue(Said(result));
        _saved.ShouldBeNull();
    }

    [Fact]
    public async Task A_value_that_shows_with_another_one_hidden_only_in_the_translation_stays_too()
    {
        Rules("price", $$"""{"visibleWhen":{{WhileMona}}}""");
        Adds("""{"key":"fee","label":"Fee","kind":"Integer","rules":{"visibleWhen":{"match":"All","tests":[{"key":"price","op":"IsSet"}]}}}""");
        Holds("""{"name":"Mona","note":"old","price":10,"fee":3}""", Arabic);

        var result = await Save("""{"name":"منى","note":"جديد"}""", "ar");

        result.IsSuccess.ShouldBeTrue(Said(result));
        _saved.ShouldBeNull();
    }

    [Fact]
    public async Task A_value_hidden_by_a_text_that_is_first_translated_in_the_save_stays()
    {
        Rules("price", $$"""{"visibleWhen":{{WhileMona}}}""");
        Holds("""{"name":"Mona","note":"old","price":10}""", new() { ["note"] = "قديم" });

        var result = await Save("""{"name":"منى","note":"قديم"}""", "ar");

        result.IsSuccess.ShouldBeTrue(Said(result));
        _saved.ShouldBeNull();
        _arabic!["name"].Value.GetString().ShouldBe("منى");
    }

    [Fact]
    public async Task A_value_that_unticking_a_box_hides_only_in_the_translation_stays()
    {
        Rules("price", """{"visibleWhen":{"match":"Any","tests":[{"key":"breaking","op":"Is","to":["true"]},{"key":"name","op":"Is","to":["Mona"]}]}}""");
        Holds("""{"name":"Mona","breaking":true,"price":10}""", Arabic);

        var result = await Save("""{"name":"منى","breaking":false}""", "ar");

        result.IsSuccess.ShouldBeTrue(Said(result));
        _saved!.Value.GetProperty("breaking").GetBoolean().ShouldBeFalse();
        _saved.Value.GetProperty("price").GetDecimal().ShouldBe(10);
    }

    [Theory]
    [InlineData("true")] // the box is unticked in this save
    [InlineData("false")] // it was hidden already
    public async Task A_value_hidden_in_both_languages_is_left_out_as_in_a_save_in_the_posts_own(string ticked)
    {
        Rules("price", $$"""{"visibleWhen":{{WhileBreaking}}}""");
        Holds("""{"name":"Mona","note":"old","breaking":TICKED,"price":10}""".Replace("TICKED", ticked), Arabic);

        var result = await Save("""{"name":"منى","note":"جديد","breaking":false}""", "ar");

        result.IsSuccess.ShouldBeTrue(Said(result));
        _saved!.Value.TryGetProperty("price", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task A_value_that_shows_in_the_translation_is_still_cleared_by_leaving_it_out()
    {
        Rules("price", """{"visibleWhen":{"match":"All","tests":[{"key":"name","op":"IsSet"}]}}""");
        Holds("""{"name":"Mona","price":10}""", Arabic);

        var result = await Save("""{"name":"منى"}""", "ar");

        result.IsSuccess.ShouldBeTrue(Said(result));
        _saved!.Value.TryGetProperty("price", out _).ShouldBeFalse();
    }

    [Theory]
    [InlineData("urgent", "true")]
    [InlineData("seats", "12.5")]
    [InlineData("embargo", "\"2026-12-20T08:30:15Z\"")]
    [InlineData("place", """{"key":"eg","text":"Egypt","url":"/eg"}""")]
    [InlineData("desks", """["news","sport"]""")]
    [InlineData("kicker", "\"Old kicker\"")]
    public async Task A_locked_value_hidden_only_in_the_translation_stays_and_does_not_stop_the_save(string key, string held)
    {
        Rules(key, $$"""{"visibleWhen":{{WhileMona}},"enabledWhen":{{WhileBreaking}}}""");
        Holds("""{"name":"Mona","note":"old","KEY":HELD}""".Replace("KEY", key).Replace("HELD", held), Arabic);

        var result = await Save("""{"name":"منى","note":"جديد"}""", "ar");

        result.IsSuccess.ShouldBeTrue(Said(result));
        _saved.ShouldBeNull();
        _arabic!["note"].Value.GetString().ShouldBe("جديد");
    }

    [Fact]
    public async Task The_translation_of_a_locked_text_hidden_only_in_the_translation_stays()
    {
        Rules("kicker", $$"""{"visibleWhen":{{WhileMona}},"enabledWhen":{{WhileBreaking}}}""");
        Holds("""{"name":"Mona","note":"old","kicker":"Old kicker"}""", new() { ["name"] = "منى", ["note"] = "قديم", ["kicker"] = "عاجل" });

        var result = await Save("""{"name":"منى","note":"جديد"}""", "ar");

        result.IsSuccess.ShouldBeTrue(Said(result));
        _arabic!["kicker"].Value.GetString().ShouldBe("عاجل");
    }

    [Fact]
    public async Task A_locked_value_hidden_only_in_the_translation_is_still_not_changed()
    {
        Rules("seats", $$"""{"visibleWhen":{{WhileMona}},"enabledWhen":{{WhileBreaking}}}""");
        Holds("""{"name":"Mona","seats":12.5}""", Arabic);

        Refused(await Save("""{"name":"منى","seats":13}""", "ar"), "'Seats' is locked until its condition is met.");
    }

    [Fact]
    public async Task A_locked_value_that_shows_in_the_translation_is_still_not_cleared_in_it()
    {
        Holds("""{"name":"Mona","seats":12.5}""", Arabic);

        Refused(await Save("""{"name":"منى"}""", "ar"), "'Seats' is locked until its condition is met.");
    }

    [Fact]
    public async Task A_condition_on_a_value_hidden_only_in_the_translation_reads_that_value()
    {
        // Seats are changed only while there is no price. The Arabic editor sees none, but there is one.
        Rules("price", $$"""{"visibleWhen":{{WhileMona}}}""");
        Rules("seats", """{"enabledWhen":{"match":"All","tests":[{"key":"price","op":"IsEmpty"}]}}""");
        Holds("""{"name":"Mona","price":10,"seats":5}""", Arabic);

        Refused(await Save("""{"name":"منى","seats":7}""", "ar"), "'Seats' is locked until its condition is met.");
    }

    /// <summary>A country, a city of it and a district of the city; the city and the district show on the English name.</summary>
    private void AddsAddress(string countryRules)
    {
        Adds("""{"key":"country","label":"Country","kind":"Lookup","lookup":{"key":"geo.countries"},"rules":RULES}""".Replace("RULES", countryRules));
        Adds("""{"key":"district","label":"District","kind":"Lookup","lookup":{"key":"geo.districts","parentProperty":"city"},"rules":{"visibleWhen":WHILE}}""".Replace("WHILE", WhileMona));
        Adds("""{"key":"city","label":"City","kind":"Lookup","lookup":{"key":"geo.cities","parentProperty":"country"},"rules":{"visibleWhen":WHILE}}""".Replace("WHILE", WhileMona));
        Holds("""
            {"name":"Mona","note":"old","country":{"key":"eg","text":"Egypt"},
             "city":{"key":"cairo","text":"Cairo"},"district":{"key":"maadi","text":"Maadi"}}
            """, Arabic);
    }

    [Fact]
    public async Task A_lookup_hidden_only_in_the_translation_stays_under_the_same_parent()
    {
        AddsAddress("{}");

        var result = await Save("""{"name":"منى","note":"جديد","country":{"key":"eg","text":"Egypt"}}""", "ar");

        result.IsSuccess.ShouldBeTrue(Said(result));
        _saved.ShouldBeNull();
    }

    [Theory]
    // Another country is picked: DynamicFields' editor clears the city of the old one, and that city's district.
    [InlineData("{}", """{"name":"منى","note":"قديم","country":{"key":"jo","text":"Jordan"}}""")]
    // So does picking none.
    [InlineData("{}", """{"name":"منى","note":"قديم"}""")]
    // A country hidden in both languages goes, and there is no keeping a city of no country.
    [InlineData("""{"visibleWhen":{"match":"All","tests":[{"key":"breaking","op":"Is","to":["true"]}]}}""", """{"name":"منى","note":"قديم"}""")]
    public async Task A_lookup_hidden_only_in_the_translation_goes_with_the_parent_it_depended_on(string countryRules, string sent)
    {
        AddsAddress(countryRules);

        var result = await Save(sent, "ar");

        result.IsSuccess.ShouldBeTrue(Said(result));
        _saved!.Value.TryGetProperty("city", out _).ShouldBeFalse();
        _saved.Value.TryGetProperty("district", out _).ShouldBeFalse();
    }

    // ───────────── dropped from the field since ─────────────
    //
    // Content can hold a value the content's field version does not define. DynamicFields' editor builds its answer from
    // the field's values, so it leaves that value out, and the studio's own form sends it back as it was shown.

    [Theory]
    [InlineData("\"keep me\"")]
    [InlineData("\"\"")]
    [InlineData("null")]
    [InlineData("12.5")]
    [InlineData("false")]
    [InlineData("""["news","sport"]""")]
    [InlineData("""{"key":"eg","text":"Egypt","url":"/eg"}""")]
    public async Task A_value_the_field_dropped_is_not_deleted_by_a_save(string held)
    {
        Holds("""{"note":"old","legacy":HELD}""".Replace("HELD", held));

        var result = await Save("""{"note":"new"}""");

        result.IsSuccess.ShouldBeTrue(Said(result));
        _saved!.Value.GetProperty("note").GetString().ShouldBe("new");
        _saved.Value.TryGetProperty("legacy", out var kept).ShouldBeTrue();
        JsonElement.DeepEquals(kept, Json(held)).ShouldBeTrue(kept.GetRawText());
    }

    [Theory]
    [InlineData("""{"note":"new","legacy":"keep me"}""")]
    [InlineData("""{"note":"new","legacy":"something else"}""")]
    [InlineData("""{"note":"new","legacy":""}""")]
    [InlineData("""{"note":"new","legacy":null}""")]
    public async Task A_value_the_field_dropped_stays_as_Content_has_it_whatever_is_sent_for_it(string sent)
    {
        Holds("""{"note":"old","legacy":"keep me"}""");

        var result = await Save(sent);

        result.IsSuccess.ShouldBeTrue(Said(result));
        _saved!.Value.GetProperty("note").GetString().ShouldBe("new");
        _saved.Value.GetProperty("legacy").GetString().ShouldBe("keep me");
    }

    [Fact]
    public async Task A_value_the_field_still_has_is_cleared_by_leaving_it_out_beside_one_it_dropped()
    {
        Holds("""{"note":"old","legacy":"keep me"}""");

        var result = await Save("{}");

        result.IsSuccess.ShouldBeTrue(Said(result));
        _saved!.Value.TryGetProperty("note", out _).ShouldBeFalse();
        _saved.Value.GetProperty("legacy").GetString().ShouldBe("keep me");
    }

    [Fact]
    public async Task A_key_that_neither_the_field_nor_Content_has_is_still_refused()
    {
        Holds("""{"note":"old","legacy":"keep me"}""");

        Refused(await Save("""{"note":"new","colour":"red"}"""), "'colour' is not a value of 'block.story'.");
    }

    [Theory]
    [InlineData("""{"note":"جديد"}""")] // DynamicFields' editor
    [InlineData("""{"note":"جديد","legacy":"أبقني"}""")] // the studio's form, which was shown the translation
    public async Task A_save_in_a_translation_that_only_translates_leaves_a_value_the_field_dropped_alone(string sent)
    {
        Holds("""{"note":"old","legacy":"keep me"}""", new() { ["note"] = "قديم", ["legacy"] = "أبقني" });

        var result = await Save(sent, "ar");

        result.IsSuccess.ShouldBeTrue(Said(result));
        // Nothing of the post's own changed, so Content is not asked to save the content.
        _saved.ShouldBeNull();
        _arabic!["note"].Value.GetString().ShouldBe("جديد");
        _arabic["legacy"].Value.GetString().ShouldBe("أبقني");
    }

    [Theory]
    [InlineData("""{"note":"قديم","breaking":true}""")] // DynamicFields' editor
    [InlineData("""{"note":"قديم","breaking":true,"legacy":"أبقني"}""")] // the studio's form, which was shown the translation
    public async Task A_save_in_a_translation_that_changes_the_content_keeps_a_value_the_field_dropped_as_it_is(string sent)
    {
        Holds("""{"note":"old","breaking":false,"legacy":"keep me"}""", new() { ["note"] = "قديم", ["legacy"] = "أبقني" });

        var result = await Save(sent, "ar");

        result.IsSuccess.ShouldBeTrue(Said(result));
        _saved!.Value.GetProperty("breaking").GetBoolean().ShouldBeTrue();
        _saved.Value.GetProperty("note").GetString().ShouldBe("old");
        _saved.Value.GetProperty("legacy").GetString().ShouldBe("keep me");
        _arabic.ShouldBeNull();
    }
}
