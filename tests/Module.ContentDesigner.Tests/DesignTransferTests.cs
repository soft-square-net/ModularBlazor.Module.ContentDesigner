using System.Net;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>Design files in the UI (X1): the import's preview, choices and apply, and the studio's export.</summary>
public class DesignTransferTests
{
    private sealed class Api : HttpMessageHandler
    {
        public List<(string Method, string Path, string? Body)> Calls { get; } = [];
        public HttpStatusCode Apply { get; set; } = HttpStatusCode.OK;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.PathAndQuery;
            Calls.Add((request.Method.Method, path, request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken)));
            return path switch
            {
                "/api/contentdesigner/design-files/preview" => Json(HttpStatusCode.OK, Answer(applied: false)),
                "/api/contentdesigner/design-files/import" when Apply == HttpStatusCode.OK => Json(HttpStatusCode.OK, Answer(applied: true)),
                "/api/contentdesigner/design-files/import" => Json(Apply, """{ "title": "Conflict", "status": 409 }"""),
                "/api/contentdesigner/posts/7/design" when request.Method == HttpMethod.Put =>
                    Json(HttpStatusCode.OK, """{ "id": 1, "postId": 7, "publicId": "p", "kind": "post.news", "kindVersion": 2, "version": 2, "draft": { } }"""),
                "/api/contentdesigner/posts/7/design/export" => Json(HttpStatusCode.OK,
                    """{ "file": { "format": "contentdesigner.design", "formatVersion": 1, "name": "أخبار" }, "missingDisplays": [ { "field": "block.text", "key": "card", "reason": "not-published" } ] }"""),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound)
            };
        }

        private static string Answer(bool applied) => $$"""
            { "canApply": true, "applied": {{(applied ? "true" : "false")}}, "stamp": "S1", "type": "template", "name": "Front", "kind": "post.news",
              "items": [ { "area": "display", "key": "card", "field": "block.text", "action": "keep", "collision": true },
                         { "area": "part", "key": "prop:x", "view": "amp", "action": "unplaced" } ] }
            """;

        private static HttpResponseMessage Json(HttpStatusCode status, string json) => new(status)
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
        };
    }

    private static (DesignImport Import, Api Api) Open(int? postId = null)
    {
        var api = new Api();
        var client = new ContentDesignerClient(new HttpClient(api) { BaseAddress = new Uri("http://localhost/") });
        return (new DesignImport(() => client, postId, e => e.Message), api);
    }

    private const string File = "﻿{ \"format\": \"contentdesigner.design\", \"formatVersion\": 1 }";

    [Fact]
    public async Task A_picked_file_is_previewed_and_each_choice_previews_again()
    {
        var (import, api) = Open();

        await import.LoadAsync(File);
        import.CanApply.ShouldBeTrue();
        await import.SetReplaceAsync(import.Preview!.Items.First(), true);
        await import.SetNameAsync("  Front page ");

        api.Calls.Select(c => c.Path).Distinct().ShouldBe(["/api/contentdesigner/design-files/preview"]);
        api.Calls.Count.ShouldBe(3);
        api.Calls[2].Body!.ShouldContain("\"replaceDisplays\":[{\"field\":\"block.text\",\"key\":\"card\"}]");
        api.Calls[2].Body!.ShouldContain("\"name\":\"Front page\"");
        api.Calls[2].Body!.ShouldContain("\"format\":\"contentdesigner.design\"");
    }

    [Fact]
    public async Task The_import_is_applied_with_the_stamp_of_the_preview()
    {
        var (import, api) = Open(postId: 7);
        await import.LoadAsync(File);

        var result = await import.ApplyAsync();

        result!.Applied.ShouldBeTrue();
        api.Calls[^1].Path.ShouldBe("/api/contentdesigner/design-files/import");
        api.Calls[^1].Body!.ShouldContain("\"stamp\":\"S1\"");
        api.Calls[^1].Body!.ShouldContain("\"postId\":7");
    }

    [Fact]
    public async Task A_stale_preview_is_read_again_and_nothing_counts_as_imported()
    {
        var (import, api) = Open();
        await import.LoadAsync(File);
        api.Apply = HttpStatusCode.Conflict;

        (await import.ApplyAsync()).ShouldBeNull();

        api.Calls[^1].Path.ShouldBe("/api/contentdesigner/design-files/preview");
        import.Error.ShouldNotBeNull();
        import.CanApply.ShouldBeTrue();
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[1]")]
    public async Task What_is_not_a_design_file_is_refused_without_asking_the_server(string text)
    {
        var (import, api) = Open();

        await import.LoadAsync(text);

        import.Error.ShouldNotBeNull();
        import.CanApply.ShouldBeFalse();
        api.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_studio_exports_the_saved_draft_and_says_what_stayed_behind()
    {
        var api = new Api();
        var client = new ContentDesignerClient(new HttpClient(api) { BaseAddress = new Uri("http://localhost/") });
        var session = new StudioSession(7, () => client, e => e.Message, (_, _) => ValueTask.CompletedTask);
        var empty = new DViews(new DView([new DRegion("body", "Section")], []), DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile));
        session.TakeDesign(new PostDesignDto { PostId = 7, Version = 1, Draft = StudioJson.ToApi(empty) }, clearHistory: true);
        session.Edit(v => v with { Format = "full-visual" }).ShouldBeTrue();

        var export = await session.ExportDesignAsync();

        api.Calls.Select(c => c.Method).ShouldBe(["PUT", "GET"]);
        DesignFiles.Text(export!).ShouldContain("أخبار");
        DesignFiles.Missing(export!)!.ShouldContain("block.text/card");
    }

    [Theory]
    [InlineData("Front: a/b?", "template", "Front- a-b.template.json")]
    [InlineData("  ", "design", "design.design.json")]
    [InlineData("صفحة أولى", "design", "صفحة أولى.design.json")]
    public void A_download_gets_a_name_a_file_system_takes(string name, string type, string expected) =>
        DesignFiles.FileName(name, type).ShouldBe(expected);
}
