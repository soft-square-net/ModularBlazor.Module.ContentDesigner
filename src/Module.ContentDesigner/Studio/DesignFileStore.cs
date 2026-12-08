using System.Net;
using System.Text;
using System.Text.Json;
using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>A design file in Files (Storage): its id and what the picker said of it.</summary>
public sealed record StoredDesignFile(string Id, string Name, long Size);

/// <summary>
/// Design files live in Files (Module.Storage), like every file the platform writes for the user: an export is saved
/// with Storage's save-to-folder dialog and an import picks a file with Storage's file picker, then reads it through
/// Storage's API with the user's rights. This module never opens a file on the device or downloads one to it. Storage's
/// dialogs are a contract by id and JSON shape (StorageDialogs), so nothing here references Storage's assemblies.
/// </summary>
public static class DesignFileStore
{
    /// <summary>Storage's file picker: <c>{ accept, multiple }</c> → <c>{ ids, files: [{ id, name, size, … }] }</c>.</summary>
    public const string PickDialog = "Module.Storage/pick-files";

    /// <summary>Storage's save-to-folder dialog: <c>{ name, text, contentType }</c> → <c>{ id, name, folderId, replaced, … }</c>.</summary>
    public const string SaveDialog = "Module.Storage/save-file";

    public const string ContentType = "application/json";

    /// <summary>What the picker offers: design files are JSON.</summary>
    public static readonly string[] Accept = [".json", ContentType];

    /// <summary>Whether design files can be imported here (Storage installed, and its picker the user's to open).</summary>
    public static bool CanPick(IModuleDialogs dialogs) => dialogs.IsAvailable(PickDialog);

    /// <summary>Whether design files can be exported here.</summary>
    public static bool CanSave(IModuleDialogs dialogs) => dialogs.IsAvailable(SaveDialog);

    /// <summary>The save dialog's parameters: the export as the file's text, under its suggested name.</summary>
    public static object SaveParameters(DesignExportDto export, string name) =>
        new { name, text = DesignFiles.Text(export), contentType = ContentType };

    /// <summary>
    /// Saves the export into Files: the user chooses the folder and the name (a taken name asks first). The saved
    /// file's name, or null when the user cancelled.
    /// </summary>
    public static async Task<string?> SaveAsync(IModuleDialogs dialogs, DesignExportDto export, string name, string title)
    {
        var result = await dialogs.ShowAsync(SaveDialog, SaveParameters(export, name),
            new DialogOptions { Title = title, MaxWidth = "720px", CloseOnOverlayClick = false });
        return result.Canceled ? null : SavedName(result.Data) ?? name;
    }

    /// <summary>The name Storage saved the file under (the user may have changed it).</summary>
    public static string? SavedName(JsonElement? data) =>
        data is { ValueKind: JsonValueKind.Object } answer && answer.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String
            ? name.GetString()
            : null;

    /// <summary>Lets the user choose one design file in Files; null when cancelled.</summary>
    public static async Task<StoredDesignFile?> PickAsync(IModuleDialogs dialogs, string title)
    {
        var result = await dialogs.ShowAsync(PickDialog, new { multiple = false, accept = Accept },
            new DialogOptions { Title = title, MaxWidth = "720px" });
        return result.Canceled ? null : Picked(result.Data);
    }

    /// <summary>The file the picker answered (<c>files[0]</c>), or null.</summary>
    public static StoredDesignFile? Picked(JsonElement? data)
    {
        if (data is not { ValueKind: JsonValueKind.Object } answer
            || !answer.TryGetProperty("files", out var files) || files.ValueKind != JsonValueKind.Array) return null;
        foreach (var file in files.EnumerateArray())
        {
            if (file.ValueKind != JsonValueKind.Object || !file.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String
                || id.GetString() is not { Length: > 0 } fileId) continue;
            var name = file.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() ?? "" : "";
            var size = file.TryGetProperty("size", out var s) && s.TryGetInt64(out var bytes) ? bytes : 0;
            return new StoredDesignFile(fileId, name, size);
        }
        return null;
    }

    /// <summary>The answer of a read: the file's text, or why it could not be read (in the user's words).</summary>
    public sealed record ReadResult(string? Text, string? Refused);

    /// <summary>
    /// Reads the picked file through Storage's API (<c>GET /api/storage/items/{id}/content</c>) on the gateway client,
    /// so Storage checks that the user may read it. Larger than <see cref="DesignFiles.MaxBytes"/> is refused unread.
    /// </summary>
    public static async Task<ReadResult> ReadAsync(HttpClient gateway, StoredDesignFile file, CancellationToken ct = default)
    {
        if (file.Size > DesignFiles.MaxBytes) return new(null, TooLarge());
        if (!Guid.TryParse(file.Id, out var id)) return new(null, L["This is not a file in Files."]);
        using var response = await gateway.GetAsync($"api/storage/items/{id:D}/content", HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
            return new(null, response.StatusCode switch
            {
                HttpStatusCode.Forbidden => L["You may not read this file in Files."],
                HttpStatusCode.NotFound => L["The file is no longer in Files."],
                HttpStatusCode.Gone => L["The file was withdrawn in Files."],
                _ => L["Files could not give the file ({0}).", (int)response.StatusCode]
            });
        if (response.Content.Headers.ContentLength > DesignFiles.MaxBytes) return new(null, TooLarge());
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > DesignFiles.MaxBytes) return new(null, TooLarge());
            buffer.Write(chunk, 0, read);
        }
        return new(Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length), null);
    }

    private static string TooLarge() => L["The file is larger than {0} MB.", DesignFiles.MaxBytes / (1024 * 1024)];
}
