using System.Net;
using System.Text;
using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.Share.All;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>
/// Design files go through Files (research #26, Q12): an export is saved with Storage's save-to-folder dialog, an import
/// picks with Storage's file picker and reads the file through Storage's API. Nothing reads or writes the device.
/// </summary>
public class DesignFileStoreTests
{
    /// <summary>A dialog catalog: the dialogs installed, and what the one shown answers.</summary>
    private sealed class Dialogs(object? answer, params string[] installed) : IModuleDialogs
    {
        public string? Shown { get; private set; }
        public JsonElement Parameters { get; private set; }

        public Task<DialogResult> ShowAsync(string dialogId, object? parameters = null, DialogOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            Shown = dialogId;
            Parameters = JsonSerializer.SerializeToElement(parameters);
            return Task.FromResult(answer is null ? DialogResult.Cancel() : DialogResult.Ok(answer));
        }

        public bool IsAvailable(string dialogId) => installed.Contains(dialogId);

        public IReadOnlyList<ModuleDialogInfo> FindProviders(string capability) => [];
    }

    /// <summary>Storage's content route on the gateway.</summary>
    private sealed class Storage(HttpStatusCode status, byte[]? body = null) : HttpMessageHandler
    {
        public string? Asked { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Asked = request.RequestUri!.PathAndQuery;
            return Task.FromResult(new HttpResponseMessage(status) { Content = new ByteArrayContent(body ?? []) });
        }

        public HttpClient Client => new(this) { BaseAddress = new Uri("http://gateway.test/") };
    }

    private static readonly DesignExportDto Export = new()
    {
        File = JsonDocument.Parse("""{ "format": "contentdesigner.design", "formatVersion": 1, "name": "الصفحة الأولى" }""").RootElement,
        MissingDisplays = []
    };

    private const string FileId = "0b4e7f3a-8f8e-4c43-9a51-6d2d1b3f1c11";

    [Fact]
    public void Import_and_export_need_storage_dialogs()
    {
        var none = new Dialogs(null);
        DesignFileStore.CanPick(none).ShouldBeFalse();
        DesignFileStore.CanSave(none).ShouldBeFalse();

        var storage = new Dialogs(null, DesignFileStore.PickDialog, DesignFileStore.SaveDialog);
        DesignFileStore.CanPick(storage).ShouldBeTrue();
        DesignFileStore.CanSave(storage).ShouldBeTrue();
    }

    [Fact]
    public async Task Export_hands_the_file_text_to_storages_save_dialog_and_answers_the_saved_name()
    {
        var dialogs = new Dialogs(new { id = FileId, name = "Front (mine).template.json", folderId = "f", replaced = true });

        var saved = await DesignFileStore.SaveAsync(dialogs, Export, "Front.template.json", "Save");

        saved.ShouldBe("Front (mine).template.json");
        dialogs.Shown.ShouldBe("Module.Storage/save-file");
        dialogs.Parameters.GetProperty("name").GetString().ShouldBe("Front.template.json");
        dialogs.Parameters.GetProperty("contentType").GetString().ShouldBe("application/json");
        // The format is unchanged: the same text a download had.
        dialogs.Parameters.GetProperty("text").GetString().ShouldBe(DesignFiles.Text(Export));
        JsonDocument.Parse(dialogs.Parameters.GetProperty("text").GetString()!).RootElement.GetProperty("name").GetString().ShouldBe("الصفحة الأولى");
    }

    [Fact]
    public async Task A_cancelled_save_saves_nothing()
    {
        (await DesignFileStore.SaveAsync(new Dialogs(null), Export, "a.design.json", "Save")).ShouldBeNull();
    }

    [Fact]
    public async Task Import_asks_storages_picker_for_one_json_file()
    {
        var dialogs = new Dialogs(new { ids = new[] { FileId }, files = new[] { new { id = FileId, name = "Front.template.json", size = 120L } } });

        var file = await DesignFileStore.PickAsync(dialogs, "Choose");

        file.ShouldBe(new StoredDesignFile(FileId, "Front.template.json", 120));
        dialogs.Shown.ShouldBe("Module.Storage/pick-files");
        dialogs.Parameters.GetProperty("multiple").GetBoolean().ShouldBeFalse();
        dialogs.Parameters.GetProperty("accept").EnumerateArray().Select(a => a.GetString()).ShouldBe([".json", "application/json"]);
    }

    [Fact]
    public void A_picker_answer_without_files_is_no_file()
    {
        DesignFileStore.Picked(null).ShouldBeNull();
        DesignFileStore.Picked(JsonSerializer.SerializeToElement(new { ids = new[] { FileId } })).ShouldBeNull();
        DesignFileStore.Picked(JsonSerializer.SerializeToElement(new { files = new[] { new { name = "x" } } })).ShouldBeNull();
    }

    [Fact]
    public async Task The_file_is_read_through_storages_api()
    {
        var text = "﻿{ \"format\": \"contentdesigner.design\" }";
        var storage = new Storage(HttpStatusCode.OK, Encoding.UTF8.GetBytes(text));

        var read = await DesignFileStore.ReadAsync(storage.Client, new StoredDesignFile(FileId, "a.json", 40));

        storage.Asked.ShouldBe($"/api/storage/items/{FileId}/content");
        read.Refused.ShouldBeNull();
        read.Text.ShouldNotBeNull().TrimStart('﻿').ShouldBe("{ \"format\": \"contentdesigner.design\" }");
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "You may not read this file in Files.")]
    [InlineData(HttpStatusCode.NotFound, "The file is no longer in Files.")]
    [InlineData(HttpStatusCode.Gone, "The file was withdrawn in Files.")]
    [InlineData(HttpStatusCode.InternalServerError, "Files could not give the file (500).")]
    public async Task Storages_refusal_is_said(HttpStatusCode status, string said)
    {
        var read = await DesignFileStore.ReadAsync(new Storage(status).Client, new StoredDesignFile(FileId, "a.json", 10));

        read.Text.ShouldBeNull();
        read.Refused.ShouldBe(said);
    }

    [Fact]
    public async Task A_file_larger_than_the_api_reads_is_refused()
    {
        var unread = new Storage(HttpStatusCode.OK);
        (await DesignFileStore.ReadAsync(unread.Client, new StoredDesignFile(FileId, "big.json", DesignFiles.MaxBytes + 1))).Refused
            .ShouldBe("The file is larger than 2 MB.");
        unread.Asked.ShouldBeNull(); // refused on the picker's size, unread

        var grown = new Storage(HttpStatusCode.OK, new byte[DesignFiles.MaxBytes + 1]);
        (await DesignFileStore.ReadAsync(grown.Client, new StoredDesignFile(FileId, "big.json", 10))).Refused
            .ShouldBe("The file is larger than 2 MB.");
    }

    [Fact]
    public async Task An_id_that_is_not_storages_is_not_asked()
    {
        var storage = new Storage(HttpStatusCode.OK);

        (await DesignFileStore.ReadAsync(storage.Client, new StoredDesignFile("../admin", "a.json", 1))).Refused.ShouldBe("This is not a file in Files.");
        storage.Asked.ShouldBeNull();
    }

    [Fact]
    public void No_module_code_saves_to_or_reads_from_the_device()
    {
        var src = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../src/Module.ContentDesigner"));
        Directory.Exists(src).ShouldBeTrue(src);
        var files = Directory.EnumerateFiles(src, "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".razor") || f.EndsWith(".cs") || f.EndsWith(".js"))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));
        foreach (var file in files)
        {
            var code = File.ReadAllText(file);
            code.ShouldNotContain("<InputFile", customMessage: file);
            code.ShouldNotContain("URL.createObjectURL", customMessage: file);
            code.ShouldNotContain("contentDesigner.download", customMessage: file);
            code.ShouldNotContain("showSaveFilePicker", customMessage: file);
            code.ShouldNotContain("showOpenFilePicker", customMessage: file);
        }
    }
}
