using System.Globalization;
using System.Net;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.ModularBlazor.Abstractions.Shell;
using soft.square.net.Module.ContentDesigner.Panels;
using soft.square.net.Share.All;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>
/// The dialogs a test's catalog holds: which are available, what each provides and its title, what was shown, and an
/// answer a test sets.
/// </summary>
internal sealed class EditorDialogs : IModuleDialogs
{
    public const string Media = "Module.Media/edit-image";

    private readonly List<ModuleDialogInfo> _dialogs = [];

    public List<(string Id, JsonElement Parameters)> Shown { get; } = [];
    public Func<JsonElement, DialogResult> Answer { get; set; } = _ => DialogResult.Cancel();

    /// <summary>Adds a dialog to the catalog.</summary>
    public EditorDialogs With(string id, string? title = null, params string[] provides)
    {
        _dialogs.Add(new ModuleDialogInfo(id, title, provides));
        return this;
    }

    /// <summary>DynamicFields' editor, as it is today (no capability) or once it declares <c>editor:content</c>.</summary>
    public EditorDialogs WithDynamicFields(bool declared = false) => declared
        ? With(NodeEditorKeys.Dialog, "Edit content", EditorCapabilities.Content, EditorCapabilities.ReadOnly)
        : With(NodeEditorKeys.Dialog);

    public Task<DialogResult> ShowAsync(string dialogId, object? parameters = null, DialogOptions? options = null, CancellationToken cancellationToken = default)
    {
        var json = DialogResult.ToJson(parameters) ?? default;
        Shown.Add((dialogId, json));
        return Task.FromResult(Answer(json));
    }

    public bool IsAvailable(string dialogId) => _dialogs.Any(d => d.Id == dialogId);

    public IReadOnlyList<ModuleDialogInfo> FindProviders(string capability) =>
        [.. _dialogs.Where(d => d.Provides?.Contains(capability) == true)];
}

/// <summary>
/// P28, the resolver: the field's own editor dialog when the catalog has it, else DynamicFields' editor; its title; and
/// whether it opens read only or refuses to (Q13 a, Q14 a). The canvas (E2) and Properties share it.
/// </summary>
public partial class ValueEditingTests
{
    [Fact]
    public async Task Without_a_dialog_of_its_own_a_content_opens_DynamicFields_editor()
    {
        var session = await Opened(new Api());

        var dialog = session.EditorDialogOf(new EditorDialogs().WithDynamicFields(), Image)!;

        dialog.Id.ShouldBe(NodeEditorKeys.Dialog);
        dialog.Custom.ShouldBeFalse();
        dialog.SupportsReadOnly.ShouldBeTrue();
        dialog.Title.ShouldBeNull(); // DynamicFields' editor declares no editor:content yet
    }

    [Fact]
    public async Task The_fields_own_dialog_wins_when_the_catalog_has_it()
    {
        var session = await Opened(new Api { ImageDialog = EditorDialogs.Media });
        var dialogs = new EditorDialogs().WithDynamicFields()
            .With(EditorDialogs.Media, "Edit image", EditorCapabilities.Content, EditorCapabilities.ReadOnly);

        var dialog = session.EditorDialogOf(dialogs, Image)!;

        dialog.Id.ShouldBe(EditorDialogs.Media);
        dialog.Title.ShouldBe("Edit image");
        dialog.Custom.ShouldBeTrue();
        dialog.SupportsReadOnly.ShouldBeTrue();
        session.EditorDialogOf(dialogs, Heading)!.Id.ShouldBe(NodeEditorKeys.Dialog); // a field without one
    }

    [Fact]
    public async Task A_fields_dialog_the_catalog_lacks_falls_back_to_DynamicFields_editor()
    {
        var session = await Opened(new Api { ImageDialog = EditorDialogs.Media });

        session.EditorDialogOf(new EditorDialogs().WithDynamicFields(), Image)!.Id.ShouldBe(NodeEditorKeys.Dialog);
        session.EditorDialogOf(new EditorDialogs(), Image).ShouldBeNull();
    }

    [Fact]
    public async Task A_fields_dialog_that_declares_no_read_only_cannot_open_read_only()
    {
        var session = await Opened(new Api { ImageDialog = EditorDialogs.Media });

        var dialog = session.EditorDialogOf(new EditorDialogs().With(EditorDialogs.Media, "Edit image", EditorCapabilities.Content), Image)!;
        dialog.SupportsReadOnly.ShouldBeFalse();

        // Not even listed as an editor:content provider: no title, and no read only either.
        var bare = session.EditorDialogOf(new EditorDialogs().With(EditorDialogs.Media), Image)!;
        bare.Id.ShouldBe(EditorDialogs.Media);
        bare.Title.ShouldBeNull();
        bare.SupportsReadOnly.ShouldBeFalse();
    }

    [Fact]
    public async Task The_canvas_opens_the_fields_own_dialog_with_every_run_time_parameter_and_saves_its_answer()
    {
        var api = new Api { ImageDialog = EditorDialogs.Media };
        var session = await Opened(api);
        var dialogs = new EditorDialogs { Answer = _ => Saved("From the image editor") }.WithDynamicFields()
            .With(EditorDialogs.Media, "Edit image", EditorCapabilities.Content, EditorCapabilities.ReadOnly);
        session.PickNode(ImagePart, "n-2-img", null, "image");

        (await session.ActivateAsync(dialogs, ImagePart)).ShouldBe(ActivateKind.Values);

        var (id, parameters) = dialogs.Shown.ShouldHaveSingleItem();
        id.ShouldBe(EditorDialogs.Media);
        foreach (var name in new[] { "field", "version", "content", "style", "nodeId", "postId", "culture", "focus", "readOnly", "reason", "richTextReadOnly" })
            parameters.TryGetProperty(name, out _).ShouldBeTrue(name);
        parameters.GetProperty("postId").GetString().ShouldBe("7");
        parameters.GetProperty("culture").GetString().ShouldBe("ar");
        parameters.GetProperty("focus").GetString().ShouldBe("image");
        api.ValueEdits.ShouldHaveSingleItem().GetProperty("values").GetProperty("caption").GetString().ShouldBe("From the image editor");
    }

    [Fact]
    public async Task A_read_only_content_opens_a_capable_fields_dialog_read_only()
    {
        var api = new Api { ImageDialog = EditorDialogs.Media, CanArrange = false };
        var session = await Opened(api);
        var dialogs = new EditorDialogs { Answer = _ => Saved("Sneaky") }
            .With(EditorDialogs.Media, "Edit image", EditorCapabilities.Content, EditorCapabilities.ReadOnly);

        (await session.OpenValueEditorAsync(dialogs, Image)).ShouldBeFalse();

        var parameters = dialogs.Shown.ShouldHaveSingleItem().Parameters;
        parameters.GetProperty("readOnly").GetBoolean().ShouldBeTrue();
        parameters.GetProperty("reason").GetString().ShouldBe("The post is read only now: you may not change it.");
        api.ValueEdits.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_read_only_content_never_opens_a_fields_dialog_that_cannot_be_read_only()
    {
        var api = new Api { ImageDialog = EditorDialogs.Media, CanArrange = false };
        var session = await Opened(api);
        var dialogs = new EditorDialogs { Answer = _ => Saved("Sneaky") }.With(EditorDialogs.Media, "Edit image", EditorCapabilities.Content);

        (await session.OpenValueEditorAsync(dialogs, Image)).ShouldBeFalse();

        dialogs.Shown.ShouldBeEmpty();
        _toasts.ShouldHaveSingleItem().ShouldBe("The post is read only now: you may not change it.");
        api.ValueEdits.ShouldBeEmpty();
    }

    // ───────────── the button's state ─────────────

    [Fact]
    public async Task The_button_is_labelled_with_the_dialogs_title_or_Open_the_editor()
    {
        var session = await Opened(new Api { ImageDialog = EditorDialogs.Media });

        session.EditorButtonOf(new EditorDialogs().WithDynamicFields(), Heading)!.Label.ShouldBe("Open the editor");
        session.EditorButtonOf(new EditorDialogs().WithDynamicFields(declared: true), Heading)!.Label.ShouldBe("Edit content");
        session.EditorButtonOf(new EditorDialogs().With(EditorDialogs.Media, "Edit image", EditorCapabilities.Content), Image)!.Label.ShouldBe("Edit image");
        session.EditorButtonOf(new EditorDialogs(), Heading).ShouldBeNull();
    }

    [Fact]
    public async Task The_button_is_localized_Arabic_by_default()
    {
        var session = await Opened(new Api());
        var before = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = new CultureInfo("ar");
            session.EditorButtonOf(new EditorDialogs().WithDynamicFields(), Heading)!.Label.ShouldBe("فتح المحرر");
            session.EditorButtonOf(new EditorDialogs().WithDynamicFields(declared: true), Heading)!.Label.ShouldBe("تحرير المحتوى");
        }
        finally
        {
            CultureInfo.CurrentUICulture = before;
        }
    }

    [Fact]
    public async Task An_editable_content_has_an_enabled_button_without_a_reason()
    {
        var session = await Opened(new Api());

        var button = session.EditorButtonOf(new EditorDialogs().WithDynamicFields(), Image)!;

        button.Disabled.ShouldBeFalse();
        button.ReadOnly.ShouldBeFalse();
        button.Reason.ShouldBeNull();
    }

    [Fact]
    public async Task Anothers_lock_keeps_the_button_enabled_and_opens_read_only()
    {
        var session = await Opened(new Api { ImageLock = new { holderId = "w2", holderName = "Sara", expiresAt = Start.AddMinutes(30), mine = false } });

        var button = session.EditorButtonOf(new EditorDialogs().WithDynamicFields(), Image)!;

        button.Disabled.ShouldBeFalse();
        button.ReadOnly.ShouldBeTrue();
        button.Reason!.ShouldContain("Sara");
    }

    [Fact]
    public async Task Contents_refusal_keeps_the_button_enabled_and_opens_read_only()
    {
        var session = await Opened(new Api { ValuesAnswer = HttpStatusCode.Forbidden });
        await session.OpenValueEditorAsync(new EditorDialogs { Answer = _ => Saved("Mine") }.WithDynamicFields(), Image);

        var button = session.EditorButtonOf(new EditorDialogs().WithDynamicFields(), Image)!;

        button.Disabled.ShouldBeFalse();
        button.ReadOnly.ShouldBeTrue();
        button.Reason.ShouldBe("Content does not let you change this content.");
    }

    [Fact]
    public async Task A_fields_dialog_without_read_only_disables_the_button_with_the_reason()
    {
        var session = await Opened(new Api { ImageDialog = EditorDialogs.Media, CanArrange = false });

        var button = session.EditorButtonOf(new EditorDialogs().With(EditorDialogs.Media, "Edit image", EditorCapabilities.Content), Image)!;

        button.Disabled.ShouldBeTrue();
        button.ReadOnly.ShouldBeFalse();
        button.Reason.ShouldBe("The post is read only now: you may not change it.");
    }
}

/// <summary>P28 in Properties: the button under DynamicFields' inline editor, as the user sees and uses it.</summary>
public sealed class EditorButtonTests : BunitContext
{
    private const string Image = "22222222-2222-2222-2222-222222222222";

    private sealed class Panels : IStudioPanels
    {
        private static readonly ShellContribution NodeEditor =
            new("Module.DynamicFields:" + NodeEditorKeys.PanelId, "studio-panel", "Values", "DynamicFields.NodeEditor");

        public IReadOnlyList<ShellContribution> For(string studio, IEnumerable<string>? contextKeys = null) =>
            studio == NodeEditorKeys.Studio ? [NodeEditor] : [];

        public ShellContribution? Find(string id) => id == NodeEditor.Id ? NodeEditor : null;

#pragma warning disable CS0067 // the catalog never changes in a test
        public event Action? Changed;
#pragma warning restore CS0067
    }

    private sealed class Context : IPageContext
    {
        private readonly Dictionary<string, string> _values = [];
        public IReadOnlyDictionary<string, string> Values => _values;
        public string? Get(string key) => _values.GetValueOrDefault(key);
        public void Set(string key, string value) { _values[key] = value; Changed?.Invoke(); }
        public void Clear(string key) { if (_values.Remove(key)) Changed?.Invoke(); }
        public event Action? Changed;
    }

    private readonly EditorDialogs _dialogs = new();

    public EditorButtonTests()
    {
        Services.AddSingleton<IStudioPanels>(new Panels());
        Services.AddSingleton<IPageContext>(new Context());
        Services.AddSingleton<IModuleDialogs>(_dialogs);
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private async Task<IRenderedComponent<ValueEditorHost>> Host(ValueEditingTests.Api api)
    {
        var session = await new ValueEditingTests().Opened(api);
        return Render<ValueEditorHost>(p => p.Add(h => h.Session, session).Add(h => h.ContentId, Image));
    }

    [Fact]
    public async Task One_full_width_button_opens_DynamicFields_editor_and_saves_its_answer()
    {
        _dialogs.WithDynamicFields().Answer = _ => DialogResult.Ok(new { content = new { image = "asset-2", caption = "Saved" }, style = new { } });
        var api = new ValueEditingTests.Api();
        var host = await Host(api);

        var button = host.Find("button.cd-node-editor__open");
        button.ClassList.ShouldContain("cd-pg__wide-button");
        button.TextContent.ShouldBe("Open the editor");
        button.HasAttribute("disabled").ShouldBeFalse();
        button.GetAttribute("data-dialog").ShouldBe(NodeEditorKeys.Dialog);

        await button.ClickAsync(new());

        _dialogs.Shown.ShouldHaveSingleItem().Id.ShouldBe(NodeEditorKeys.Dialog);
        api.ValueEdits.ShouldHaveSingleItem().GetProperty("values").GetProperty("caption").GetString().ShouldBe("Saved");
    }

    [Fact]
    public async Task The_fields_own_dialog_labels_the_button()
    {
        _dialogs.WithDynamicFields().With(EditorDialogs.Media, "Edit image", EditorCapabilities.Content, EditorCapabilities.ReadOnly);
        var host = await Host(new ValueEditingTests.Api { ImageDialog = EditorDialogs.Media });

        var button = host.Find("button.cd-node-editor__open");
        button.TextContent.ShouldBe("Edit image");
        button.GetAttribute("data-dialog").ShouldBe(EditorDialogs.Media);
    }

    [Fact]
    public async Task A_read_only_content_keeps_the_button_enabled_and_opens_the_dialog_read_only()
    {
        _dialogs.WithDynamicFields();
        var api = new ValueEditingTests.Api { CanArrange = false };
        var host = await Host(api);

        var button = host.Find("button.cd-node-editor__open");
        button.HasAttribute("disabled").ShouldBeFalse();
        button.GetAttribute("title")!.ShouldContain("The post is read only now");
        button.HasAttribute("aria-describedby").ShouldBeFalse();

        await button.ClickAsync(new());

        _dialogs.Shown.ShouldHaveSingleItem().Parameters.GetProperty("readOnly").GetBoolean().ShouldBeTrue();
        api.ValueEdits.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_fields_dialog_without_read_only_disables_the_button_described_by_the_reason()
    {
        _dialogs.WithDynamicFields().With(EditorDialogs.Media, "Edit image", EditorCapabilities.Content);
        var host = await Host(new ValueEditingTests.Api { ImageDialog = EditorDialogs.Media, CanArrange = false });

        var button = host.Find("button.cd-node-editor__open");
        button.HasAttribute("disabled").ShouldBeTrue();
        var reason = host.Find("#" + button.GetAttribute("aria-describedby"));
        reason.TextContent.ShouldBe("The post is read only now: you may not change it.");
    }

    [Fact]
    public async Task Without_an_editor_dialog_there_is_no_button()
    {
        var host = await Host(new ValueEditingTests.Api());

        host.FindAll("button.cd-node-editor__open").ShouldBeEmpty();
    }
}
