using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.UseCases;

/// <summary>E4: one content's unsaved values, checked by DynamicFields' validate-node.</summary>
public class CheckNodeHandlerTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly IFieldsApi _fields = Substitute.For<IFieldsApi>();

    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    private void Answers(params ContentIssue[] issues) =>
        _fields.ValidateNodeAsync("block.heading", 1, Arg.Any<JsonElement>(), Arg.Any<JsonElement>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ContentIssue>?>(issues));

    [Fact]
    public async Task The_findings_come_back_as_the_checks_content_findings_of_that_node()
    {
        Answers(new ContentIssue("/content/text", "Text is required."), new ContentIssue("/content/image", "Replace it.", Warning: true));

        var result = await new CheckNodeHandler(_fields).Handle(new CheckNodeQuery("block.heading", 1, Json(new { }), null, "n-1"), Ct);

        result.IsSuccess.ShouldBeTrue(string.Join("; ", result.Errors));
        result.Value.Problems.ShouldBe(
        [
            new DesignProblem(null, ProblemSeverity.Error, "content", "/content/text", "Text is required.", "n-1"),
            new DesignProblem(null, ProblemSeverity.Warning, "content", "/content/image", "Replace it.", "n-1")
        ]);
    }

    [Fact]
    public async Task A_style_not_sent_is_checked_as_an_empty_one()
    {
        Answers();

        await new CheckNodeHandler(_fields).Handle(new CheckNodeQuery("block.heading", 1, Json(new { text = "Hi" })), Ct);

        await _fields.Received(1).ValidateNodeAsync("block.heading", 1,
            Arg.Is<JsonElement>(c => c.GetProperty("text").GetString() == "Hi"),
            Arg.Is<JsonElement>(s => s.ValueKind == JsonValueKind.Object && !s.EnumerateObject().Any()), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task An_unpublished_field_version_is_not_found()
    {
        _fields.ValidateNodeAsync(default!, default, default, default, default)
            .ReturnsForAnyArgs(Task.FromResult<IReadOnlyList<ContentIssue>?>(null));

        var result = await new CheckNodeHandler(_fields).Handle(new CheckNodeQuery("block.gone", 9, Json(new { })), Ct);

        result.Status.ShouldBe(Ardalis.Result.ResultStatus.NotFound);
    }

    [Theory]
    [InlineData("", "{}")]
    [InlineData("block.heading", "[]")]
    public async Task A_request_without_a_field_or_a_values_object_is_invalid(string field, string values)
    {
        var result = await new CheckNodeHandler(_fields).Handle(new CheckNodeQuery(field, 1, JsonDocument.Parse(values).RootElement), Ct);

        result.Status.ShouldBe(Ardalis.Result.ResultStatus.Invalid);
        await _fields.DidNotReceiveWithAnyArgs().ValidateNodeAsync(default!, default, default, default, default);
    }
}
