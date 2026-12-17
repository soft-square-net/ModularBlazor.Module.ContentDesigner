using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.UseCases;

/// <summary>When DynamicFields' value rules leave a value to the author: its conditions mean here what they mean there.</summary>
public class FieldRulesTests
{
    private static FieldValueInfo Value(string key, string kind, string? rules = null) => new(key, key, kind, false, false, null,
        Rules: rules is null ? null : JsonSerializer.Deserialize<FieldValueRules>(rules, JsonSerializerOptions.Web));

    private static RuleLock? LockOf(string key, string values, params FieldValueInfo[] field)
    {
        using var document = JsonDocument.Parse(values);
        return FieldRules.LockOf(new FieldVersionInfo("block.test", 1, "Thing", field, []), key, document.RootElement);
    }

    [Theory]
    // Yes/no: a box nobody ticked is no.
    [InlineData("Boolean", "Is", "true", "{}", false)]
    [InlineData("Boolean", "Is", "true", """{"other":true}""", true)]
    [InlineData("Boolean", "Is", "false", "{}", true)]
    // Text, whatever its letter case; blanks are empty.
    [InlineData("Text", "IsSet", null, """{"other":"  "}""", false)]
    [InlineData("Text", "IsSet", null, """{"other":"x"}""", true)]
    [InlineData("Text", "IsEmpty", null, "{}", true)]
    [InlineData("Text", "IsEmpty", null, """{"other":"x"}""", false)]
    [InlineData("Text", "Is", "Cairo", """{"other":" cairo "}""", true)]
    [InlineData("Text", "IsNot", "Cairo", """{"other":"Cairo"}""", false)]
    [InlineData("Text", "IsNot", "Cairo", "{}", true)]
    [InlineData("Text", "Contains", "live", """{"other":"Going LIVE now"}""", true)]
    [InlineData("Text", "Contains", "live", """{"other":"Over"}""", false)]
    [InlineData("RichText", "Contains", "live now", """{"other":"<p>live</p><p>now</p>"}""", true)]
    [InlineData("Choice", "Is", "in person", """{"other":"online"}""", false)]
    // Numbers as numbers, dates as dates.
    [InlineData("Integer", "Is", "10.0", """{"other":10}""", true)]
    [InlineData("Integer", "AtLeast", "10", """{"other":10}""", true)]
    [InlineData("Integer", "GreaterThan", "10", """{"other":10}""", false)]
    [InlineData("Decimal", "LessThan", "2.5", """{"other":2.25}""", true)]
    [InlineData("Decimal", "AtMost", "2.5", """{"other":3}""", false)]
    [InlineData("Decimal", "AtMost", "2.5", "{}", false)]
    [InlineData("Date", "GreaterThan", "2026-12-31", """{"other":"2027-01-01"}""", true)]
    [InlineData("Date", "LessThan", "2026-12-31", """{"other":"2027-01-01"}""", false)]
    [InlineData("DateTime", "AtLeast", "2026-12-31", """{"other":"2026-12-31T09:00:00Z"}""", true)]
    [InlineData("DateTime", "LessThan", "2026-12-31", """{"other":"2026-12-31T09:00:00Z"}""", false)]
    // A lookup item by its key, exactly.
    [InlineData("Lookup", "Is", "eg", """{"other":{"key":"eg","text":"Egypt"}}""", true)]
    [InlineData("Lookup", "Is", "EG", """{"other":{"key":"eg","text":"Egypt"}}""", false)]
    public void AValueIsChangedOnlyWhileItsConditionHolds(string kind, string op, string? to, string values, bool holds)
    {
        var rules = JsonSerializer.Serialize(new { enabledWhen = new { tests = new[] { new { key = "other", op, to = to is null ? null : new[] { to } } } } });

        LockOf("text", values, Value("other", kind), Value("text", "Text", rules)).ShouldBe(holds ? null : RuleLock.Locked);
    }

    [Theory]
    [InlineData("All", """{"a":true,"b":false}""", false)]
    [InlineData("All", """{"a":true,"b":true}""", true)]
    [InlineData("Any", """{"a":true,"b":false}""", true)]
    [InlineData("Any", """{"a":false,"b":false}""", false)]
    public void AllOfTheTestsOrAnyOfThem(string match, string values, bool holds)
    {
        var rules = JsonSerializer.Serialize(new { enabledWhen = new { match, tests = new[] { "a", "b" }.Select(key => new { key, op = "Is", to = new[] { "true" } }) } });

        LockOf("text", values, Value("a", "Boolean"), Value("b", "Boolean"), Value("text", "Text", rules)).ShouldBe(holds ? null : RuleLock.Locked);
    }

    [Fact]
    public void AValueIsHiddenWhileItsConditionForShowingDoesNotHold()
    {
        FieldValueInfo[] field = [Value("sale", "Boolean"), Value("discount", "Text", """{"visibleWhen":{"tests":[{"key":"sale","op":"Is","to":["true"]}]}}""")];

        LockOf("discount", """{"sale":false,"discount":"10%"}""", field).ShouldBe(RuleLock.Hidden);
        LockOf("discount", """{"sale":true,"discount":"10%"}""", field).ShouldBeNull();
    }

    [Fact]
    public void AHiddenValueReadsAsEmptyToTheOtherRules()
    {
        FieldValueInfo[] field =
        [
            Value("sale", "Boolean"),
            Value("discount", "Text", """{"visibleWhen":{"tests":[{"key":"sale","op":"Is","to":["true"]}]}}"""),
            Value("terms", "Text", """{"enabledWhen":{"tests":[{"key":"discount","op":"IsSet"}]}}""")
        ];

        LockOf("terms", """{"sale":false,"discount":"10%"}""", field).ShouldBe(RuleLock.Locked);
        LockOf("terms", """{"sale":true,"discount":"10%"}""", field).ShouldBeNull();
    }

    [Fact]
    public void ACalculatedValueIsNeverTypedAndAConditionReadsWhatWasSavedForIt()
    {
        FieldValueInfo[] field =
        [
            Value("total", "Integer", """{"formula":"price * seats"}"""),
            Value("note", "Text", """{"enabledWhen":{"tests":[{"key":"total","op":"GreaterThan","to":["100"]}]}}""")
        ];

        LockOf("total", "{}", field).ShouldBe(RuleLock.Calculated);
        LockOf("note", """{"total":240}""", field).ShouldBeNull();
        LockOf("note", """{"total":40}""", field).ShouldBe(RuleLock.Locked);
    }

    [Fact]
    public void RulesThatOnlyCheckWhatWasTypedLockNothing()
    {
        FieldValueInfo[] field =
        [
            Value("plain", "Text"),
            Value("code", "Text", """{"pattern":"[0-9]+","requiredWhen":{"tests":[{"key":"plain","op":"IsSet"}]}}""")
        ];

        LockOf("plain", "{}", field).ShouldBeNull();
        LockOf("code", """{"plain":"x"}""", field).ShouldBeNull();
        LockOf("nothing", "{}", field).ShouldBeNull();
    }

    [Fact]
    public void RulesThatGoRoundInACircleStillAnswer()
    {
        FieldValueInfo[] field =
        [
            Value("a", "Text", """{"visibleWhen":{"tests":[{"key":"b","op":"IsSet"}]}}"""),
            Value("b", "Text", """{"visibleWhen":{"tests":[{"key":"a","op":"IsSet"}]}}""")
        ];

        LockOf("a", """{"a":"x","b":"y"}""", field).ShouldBeNull();
    }
}
