using System.Globalization;
using System.Net;
using System.Reflection;
using System.Text;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.ModularBlazor.Abstractions.Lookups;
using soft.square.net.ModularBlazor.Abstractions.MudTail;
using soft.square.net.ModularBlazor.Abstractions.Shell;
using soft.square.net.Module.ContentDesigner.Dialogs;
using soft.square.net.Module.ContentDesigner.Studio;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>
/// Template library L2, the three dialogs: the picker lists one kind's templates through the lookup and closes with a
/// PickerResult; the apply window is built from the dry run and applies on Confirm; the save dialog sends the Arabic and
/// English texts and the tags. Each opens right to left in Arabic and refuses a user without its permission.
/// </summary>
public sealed class TemplateLibraryDialogTests : BunitContext
{
    private const int PostId = 7;
    private readonly CultureInfo _culture = CultureInfo.CurrentUICulture;
    private readonly Gateway _gateway = new();
    private readonly Lookups _lookups = new();
    private readonly Permissions _permissions = new();

    public TemplateLibraryDialogTests()
    {
        CultureInfo.CurrentUICulture = new CultureInfo("ar");
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<IHttpClientFactory>(_gateway);
        Services.AddSingleton<ILookupService>(_lookups);
        Services.AddSingleton<IUserPermissions>(_permissions);
        Services.AddSingleton(sp => new MudTailRuntime(sp.GetRequiredService<Microsoft.JSInterop.IJSRuntime>()));
    }

    protected override ValueTask DisposeAsyncCore()
    {
        CultureInfo.CurrentUICulture = _culture;
        return base.DisposeAsyncCore();
    }

    // ---- the dialogs' contract ----

    [Fact]
    public void The_dialogs_declare_their_ids_capability_and_permissions()
    {
        static ClientDialogAttribute Of<T>() => typeof(T).GetCustomAttribute<ClientDialogAttribute>()!;

        var pick = Of<PickPostTemplateDialog>();
        pick.Id.ShouldBe("Module.ContentDesigner/pick-post-template");
        pick.Provides.ShouldBe(["picker:post-template"]);
        pick.Permissions.ShouldBe(["contentdesigner.read"]);
        pick.Title.ShouldBe("اختر قالب منشور"); // Arabic first: the host shows the attribute's title as it is

        var apply = Of<ApplyPostTemplateWindow>();
        apply.Id.ShouldBe("Module.ContentDesigner/apply-post-template");
        apply.Window.ShouldBeTrue();
        apply.Provides.ShouldBeEmpty();
        apply.Permissions.ShouldBe(["contentdesigner.arrange"]);

        var save = Of<SavePostTemplateDialog>();
        save.Id.ShouldBe("Module.ContentDesigner/save-post-template");
        save.Permissions.ShouldBe(["contentdesigner.templates"]);
    }

    // ---- pick-post-template ----

    [Fact]
    public void The_picker_lists_the_kinds_templates_through_the_lookup_right_to_left()
    {
        var dialog = new Reference(new PickerParameters(Values: ["post.news"]));

        var cut = Render<PickPostTemplateDialog>(p => p.AddCascadingValue<IDialogReference>(dialog));

        cut.WaitForAssertion(() => cut.FindAll("[role=option]").Count.ShouldBe(2));
        cut.Find(".cd-tlib").GetAttribute("dir").ShouldBe("rtl");
        var (key, query) = _lookups.Searches.First(s => s.Key == TemplateLibrary.TemplatesLookup);
        query.Parent.ShouldBe("post.news");
        query.Take.ShouldBe(20);
        // Arabic text first, as the lookup sends it; the description and the tags from its columns.
        cut.Markup.ShouldContain("قراءة طويلة");
        cut.Markup.ShouldContain("صفحة هادئة");
        cut.Markup.ShouldContain("تحقيق");
        // Tag chips from the tags lookup.
        _lookups.Searches.ShouldContain(s => s.Key == TemplateLibrary.TagsLookup);
    }

    [Fact]
    public void A_tag_chip_filters_on_the_server()
    {
        var cut = Render<PickPostTemplateDialog>(p => p.AddCascadingValue<IDialogReference>(new Reference(new PickerParameters(Values: ["post.news"]))));
        cut.WaitForAssertion(() => cut.FindAll(".cd-tlib__chips button").Count.ShouldBe(3));

        cut.FindAll(".cd-tlib__chips button").Single(b => b.TextContent == "تحقيق").Click();

        cut.WaitForAssertion(() => _lookups.Searches.Last().Query.Filters.ShouldNotBeNull());
        _lookups.Searches.Last().Query.Filters!.Single().ShouldBe(new LookupFilter("Tags", "contains", "|تحقيق|"));
    }

    [Fact]
    public void Choosing_closes_with_a_picker_result()
    {
        var dialog = new Reference(new PickerParameters(Values: ["post.news"]));
        var cut = Render<PickPostTemplateDialog>(p => p.AddCascadingValue<IDialogReference>(dialog));
        cut.WaitForAssertion(() => cut.FindAll("[role=option]").Count.ShouldBe(2));

        cut.FindAll("[role=option]")[0].Click();
        cut.FindAll("button").Single(b => b.TextContent == "اختر").Click();

        var result = dialog.Closed.ShouldBeOfType<PickerResult>();
        result.Ids.ShouldBe(["4"]);
        result.Items[0].Text.ShouldBe("قراءة طويلة");
        result.Items[0].ThumbnailUrl.ShouldBe("/api/storage/items/abc/content");
        result.Items[0].Detail.ShouldBe("صفحة هادئة");
    }

    [Fact]
    public void The_picker_refuses_a_user_without_read()
    {
        _permissions.Held.Clear();

        var cut = Render<PickPostTemplateDialog>(p => p.AddCascadingValue<IDialogReference>(new Reference(new PickerParameters())));

        cut.Find("[role=alert]").TextContent.ShouldContain("contentdesigner.read");
        _lookups.Searches.ShouldBeEmpty();
        cut.FindAll("button").Single(b => b.TextContent == "اختر").HasAttribute("disabled").ShouldBeTrue();
    }

    // ---- apply-post-template ----

    [Fact]
    public void The_apply_window_is_built_from_the_dry_run_and_applies_on_confirm()
    {
        var dialog = new Reference(new ApplyParameters(PostId, 4, Version: 3));

        var cut = Render<ApplyPostTemplateWindow>(p => p.AddCascadingValue<IDialogReference>(dialog));

        cut.WaitForAssertion(() => cut.FindAll("tbody tr").Count.ShouldBe(1));
        cut.Find(".cd-tlib").GetAttribute("dir").ShouldBe("rtl");
        _gateway.Asked.ShouldBe([$"POST api/contentdesigner/posts/{PostId}/design/apply-template?dryRun=true"]);
        _gateway.Bodies[0].ShouldContain("\"version\":3");
        _gateway.Bodies[0].ShouldContain("\"templateId\":4");
        cut.Markup.ShouldContain("block.image");
        cut.Markup.ShouldContain("side-by-side");
        cut.Markup.ShouldContain("افتراضي"); // the display's Arabic title

        cut.FindAll("button").Single(b => b.TextContent == "طبّق القالب").Click();

        cut.WaitForAssertion(() => dialog.Closed.ShouldNotBeNull());
        _gateway.Asked[1].ShouldBe($"POST api/contentdesigner/posts/{PostId}/design/apply-template?dryRun=false");
        _gateway.Bodies[1].ShouldContain("\"version\":3"); // the version the dry run answered
        var answer = dialog.Closed.ShouldBeOfType<ApplyAnswer>();
        answer.Applied.ShouldBeTrue();
        answer.Version.ShouldBe(4);
        answer.Views.ShouldBe(["mobile"]);
    }

    [Fact]
    public void Without_applyOnConfirm_the_window_only_confirms()
    {
        var dialog = new Reference(new ApplyParameters(PostId, 4, Version: 3, ApplyOnConfirm: false));
        var cut = Render<ApplyPostTemplateWindow>(p => p.AddCascadingValue<IDialogReference>(dialog));
        cut.WaitForAssertion(() => cut.FindAll("tbody tr").Count.ShouldBe(1));

        cut.FindAll("button").Single(b => b.TextContent == "طبّق القالب").Click();

        cut.WaitForAssertion(() => dialog.Closed.ShouldNotBeNull());
        _gateway.Asked.Count.ShouldBe(1); // the dry run only
        dialog.Closed.ShouldBeOfType<ApplyAnswer>().Applied.ShouldBeFalse();
    }

    [Fact]
    public void The_apply_window_refuses_a_user_without_arrange()
    {
        _permissions.Held.Remove(TemplateLibrary.ArrangePermission);

        var cut = Render<ApplyPostTemplateWindow>(p => p.AddCascadingValue<IDialogReference>(new Reference(new ApplyParameters(PostId, 4, 3))));

        cut.Find("[role=alert]").TextContent.ShouldContain("contentdesigner.arrange");
        _gateway.Asked.ShouldBeEmpty();
    }

    // ---- save-post-template ----

    [Fact]
    public void Saving_sends_the_titles_descriptions_and_tags()
    {
        var dialog = new Reference(new SaveParameters(PostId, new Dictionary<string, string> { ["ar"] = "قراءة طويلة" }));
        var cut = Render<SavePostTemplateDialog>(p => p.AddCascadingValue<IDialogReference>(dialog));
        cut.Find(".cd-tlib").GetAttribute("dir").ShouldBe("rtl");

        cut.Find("#cd-tsave-en").Change("Long read");
        cut.Find("#cd-tsave-dar").Change("صفحة هادئة");
        cut.Find("#cd-tsave-tags").Change("تحقيق، Long Read");
        cut.Find("form").Submit();

        cut.WaitForAssertion(() => dialog.Closed.ShouldNotBeNull());
        _gateway.Asked.ShouldBe([$"POST api/contentdesigner/posts/{PostId}/design/save-as-template"]);
        var body = JsonDocument.Parse(_gateway.Bodies[0]).RootElement;
        body.GetProperty("name").GetString().ShouldBe("Long read");
        body.GetProperty("nameAr").GetString().ShouldBe("قراءة طويلة");
        body.GetProperty("descriptionAr").GetString().ShouldBe("صفحة هادئة");
        body.GetProperty("tags").EnumerateArray().Select(t => t.GetString()).ShouldBe(["تحقيق", "long-read"]);
        dialog.Closed.ShouldBeOfType<DocumentTemplateDto>().Id.ShouldBe(12);
    }

    [Fact]
    public void Saving_needs_a_title_and_the_templates_permission()
    {
        var cut = Render<SavePostTemplateDialog>(p => p.AddCascadingValue<IDialogReference>(new Reference(new SaveParameters(PostId))));
        cut.Find("button[type=submit]").HasAttribute("disabled").ShouldBeTrue();

        _permissions.Held.Remove(TemplateLibrary.TemplatesPermission);
        var refused = Render<SavePostTemplateDialog>(p => p.AddCascadingValue<IDialogReference>(new Reference(new SaveParameters(PostId))));

        refused.Find("[role=alert]").TextContent.ShouldContain("contentdesigner.templates");
    }

    [Fact]
    public void English_opens_left_to_right_and_picks_English_texts()
    {
        CultureInfo.CurrentUICulture = new CultureInfo("en");

        TemplateLibrary.Dir.ShouldBe("ltr");
        TemplateLibrary.Pick(new Dictionary<string, string> { ["ar"] = "قراءة", ["en"] = "Read" }).ShouldBe("Read");
        CultureInfo.CurrentUICulture = new CultureInfo("ar");
        TemplateLibrary.Dir.ShouldBe("rtl");
        TemplateLibrary.Pick(new Dictionary<string, string> { ["ar"] = "قراءة", ["en"] = "Read" }).ShouldBe("قراءة");
        TemplateLibrary.Pick(new Dictionary<string, string> { ["en"] = "Read" }).ShouldBe("Read");
    }

    // ---- fakes ----

    private sealed class Reference(object? parameters) : IDialogReference
    {
        public string Id => "test";
        public JsonElement? Parameters => DialogResult.ToJson(parameters);
        public object? Closed { get; private set; }
        public bool Canceled { get; private set; }

        public T? GetParameters<T>() => Parameters is { } json ? json.Deserialize<T>(JsonSerializerOptions.Web) : default;
        public void Close(object? data = null) => Closed = data;
        public void Cancel() => Canceled = true;
    }

    private sealed class Permissions : IUserPermissions
    {
        public HashSet<string> Held { get; } = [TemplateLibrary.ReadPermission, TemplateLibrary.ArrangePermission, TemplateLibrary.TemplatesPermission];
        public bool IsLoaded => true;
        public bool Has(string permission) => Held.Contains(permission);
        public bool HasAny(IEnumerable<string> permissions) => permissions.Any(Held.Contains);
#pragma warning disable CS0067
        public event Action? Changed;
#pragma warning restore CS0067
    }

    private sealed class Lookups : ILookupService
    {
        public List<(string Key, LookupQuery Query)> Searches { get; } = [];

        public Task<IReadOnlyList<LookupDescriptor>> CatalogAsync(bool refresh = false, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<LookupDescriptor>>([]);
        public Task<LookupDescriptor?> FindAsync(string key, CancellationToken ct = default) => Task.FromResult<LookupDescriptor?>(null);
        public Task<IReadOnlyList<LookupItem>> ResolveAsync(string key, IReadOnlyCollection<string> keys, IReadOnlyList<LookupFilter>? filters = null, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<LookupItem>>([]);

        public Task<LookupPage> SearchAsync(string key, LookupQuery query, CancellationToken ct = default)
        {
            Searches.Add((key, query));
            if (key == TemplateLibrary.TagsLookup)
                return Task.FromResult(new LookupPage([new LookupItem("long-read", "long-read"), new LookupItem("تحقيق", "تحقيق")], false));
            return Task.FromResult(new LookupPage(
            [
                new LookupItem("4", "قراءة طويلة")
                {
                    Extra = new Dictionary<string, string?>
                    {
                        ["Kind"] = "post.news", ["IsDefault"] = "true", ["Tags"] = "|long-read|تحقيق|", ["Description"] = "صفحة هادئة",
                        ["DescriptionEn"] = "A quiet page", ["PreviewUrl"] = "/api/storage/items/abc/content", ["Origin"] = "mine"
                    }
                },
                new LookupItem("5", "عاجل") { Extra = new Dictionary<string, string?> { ["Kind"] = "post.news", ["Tags"] = "", ["Origin"] = "starter" } }
            ], false));
        }
    }

    /// <summary>The gateway: the dry run, the apply and the save of post 7.</summary>
    private sealed class Gateway : HttpMessageHandler, IHttpClientFactory
    {
        public List<string> Asked { get; } = [];
        public List<string> Bodies { get; } = [];

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false) { BaseAddress = new Uri("http://gateway.localhost/") };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!.PathAndQuery.TrimStart('/');
            lock (Asked) Asked.Add($"{request.Method} {url}");
            Bodies.Add(request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct));
            object? answer = url switch
            {
                _ when url.EndsWith("apply-template?dryRun=true", StringComparison.Ordinal) => Design(3, preview: true),
                _ when url.EndsWith("apply-template?dryRun=false", StringComparison.Ordinal) => Design(4, preview: false),
                _ when url.EndsWith("save-as-template", StringComparison.Ordinal) => new DocumentTemplateDto
                {
                    Id = 12, Name = "Long read", Kind = "post.news", KindVersion = 2, Tags = ["تحقيق", "long-read"],
                    Titles = new Dictionary<string, string> { ["ar"] = "قراءة طويلة", ["en"] = "Long read" }
                },
                _ => null
            };
            if (answer is null) return new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("") };
            var status = url.EndsWith("save-as-template", StringComparison.Ordinal) ? HttpStatusCode.Created : HttpStatusCode.OK;
            return new HttpResponseMessage(status)
            {
                Content = new StringContent(JsonSerializer.Serialize(answer, answer.GetType()), Encoding.UTF8, "application/json")
            };
        }

        private static PostDesignDto Design(int version, bool preview) => new()
        {
            Id = 1, PostId = PostId, PublicId = "pub-7", Kind = "post.news", KindVersion = 2, Version = version, BasedOnTemplateId = 4,
            Preview = preview
                ? new ApplyTemplatePreview
                {
                    TemplateId = 4, TemplateName = "Long read",
                    TemplateTitles = new Dictionary<string, string> { ["ar"] = "قراءة طويلة", ["en"] = "Long read" },
                    DisplaysKnown = true,
                    Views =
                    [
                        new TemplateViewChange { View = "mobile", Applied = true, Changed = true, Changes = 3 },
                        new TemplateViewChange { View = "tablet", Applied = true, Changed = false, InheritsFrom = "mobile", InheritsFromBefore = "mobile" },
                        new TemplateViewChange { View = "desktop", Applied = false },
                        new TemplateViewChange { View = "amp", Applied = false }
                    ],
                    Fields =
                    [
                        new TemplateFieldDisplay
                        {
                            View = "mobile", Part = "content:img", Field = "block.image", Display = "default", DisplayBefore = "side-by-side",
                            Placed = false, Changed = true, Published = true, Exists = true,
                            Title = new Dictionary<string, string> { ["ar"] = "افتراضي", ["en"] = "Default" }
                        }
                    ]
                }
                : null
        };
    }
}
