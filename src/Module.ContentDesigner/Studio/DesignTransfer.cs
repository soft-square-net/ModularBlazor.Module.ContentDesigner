using System.Text;
using System.Text.Json;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>Design files in the UI (X1): the name a saved file is offered, and how the import's preview is worded.</summary>
public static class DesignFiles
{
    /// <summary>The largest file the API reads (2 MB).</summary>
    public const int MaxBytes = 2 * 1024 * 1024;

    /// <summary>The id of the import dialog.</summary>
    public const string ImportDialog = "Module.ContentDesigner/import-design";

    /// <summary>"Front page.template.json": the name without what a file system refuses.</summary>
    public static string FileName(string? name, string type)
    {
        var clean = new StringBuilder();
        foreach (var c in name ?? "")
            clean.Append(char.IsControl(c) || "\\/:*?\"<>|".Contains(c) ? '-' : c);
        var stem = clean.ToString().Trim(' ', '.', '-');
        if (stem.Length > 80) stem = stem[..80].TrimEnd(' ', '.', '-');
        return $"{(stem.Length == 0 ? "design" : stem)}.{type}.json";
    }

    /// <summary>The text of the file saved in Files.</summary>
    public static string Text(DesignExportDto export) =>
        JsonSerializer.Serialize(export.File, new JsonSerializerOptions { WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    /// <summary>What an export left out, in words; null when it took everything.</summary>
    public static string? Missing(DesignExportDto export) => export.MissingDisplays.Count == 0
        ? null
        : L["Exported without these displays (publish them, or check your rights): {0}",
            string.Join(", ", export.MissingDisplays.Select(m => $"{m.Field}/{m.Key}"))];

    public static string Area(string area) => area switch
    {
        "file" => L["File"],
        "target" => L["Written to"],
        "part" => L["Arrangement"],
        "display" => L["Display"],
        "block-template" => L["Block template"],
        _ => area
    };

    public static string Action(string action) => action switch
    {
        "create" => L["New"],
        "update" => L["Updated"],
        "same" => L["Already here"],
        "keep" => L["Yours is kept"],
        "replace" => L["Replaced"],
        "copy" => L["Added as a copy"],
        "unplaced" => L["Unplaced"],
        "blocked" => L["Blocked"],
        _ => action
    };

    /// <summary>What the item is: its field and key, with the view it is in.</summary>
    public static string Item(DesignImportItem item) =>
        item.Area == "display" && item.Field is { Length: > 0 } field ? $"{field}/{item.Key}" : item.Key;
}

/// <summary>
/// One import, as the dialog walks it: a file is read, previewed (nothing saved), the collisions are chosen (each choice
/// previews again), then it is applied as previewed. <paramref name="postId"/> null imports a document template.
/// </summary>
public sealed class DesignImport(Func<ContentDesignerClient> api, int? postId, Func<Exception, string> describe)
{
    private JsonElement? _file;
    private readonly HashSet<(string Field, string Key)> _displays = [];
    private readonly HashSet<string> _blocks = new(StringComparer.Ordinal);

    public int? PostId => postId;
    public DesignImportDto? Preview { get; private set; }
    public string? Error { get; private set; }
    public bool Busy { get; private set; }
    public bool ReplaceTemplate { get; private set; }
    public string? Name { get; private set; }
    public bool CanApply => !Busy && Preview is { CanApply: true };

    public bool Replaces(DesignImportItem item) => _displays.Contains((item.Field ?? "", item.Key));
    public bool Copies(DesignImportItem item) => _blocks.Contains(item.Key);

    /// <summary>Takes the picked file's text and previews it.</summary>
    public async Task LoadAsync(string text)
    {
        _file = null;
        Preview = null;
        _displays.Clear();
        _blocks.Clear();
        (ReplaceTemplate, Name, Error) = (false, null, null);
        if (Encoding.UTF8.GetByteCount(text) > DesignFiles.MaxBytes)
        {
            Refuse(L["The file is larger than {0} MB.", DesignFiles.MaxBytes / (1024 * 1024)]);
            return;
        }
        try
        {
            using var json = JsonDocument.Parse(text.TrimStart('\uFEFF'));
            if (json.RootElement.ValueKind == JsonValueKind.Object) _file = json.RootElement.Clone();
        }
        catch (JsonException) { }
        if (_file is null)
        {
            Refuse(L["This is not a design file."]);
            return;
        }
        await PreviewAsync();
    }

    /// <summary>Shows why nothing can be imported.</summary>
    public void Refuse(string why) => (_file, Preview, Error) = (null, null, why);

    public Task SetReplaceAsync(DesignImportItem display, bool replace)
    {
        var key = (display.Field ?? "", display.Key);
        if (replace) _displays.Add(key); else _displays.Remove(key);
        return PreviewAsync();
    }

    public Task SetCopyAsync(DesignImportItem block, bool copy)
    {
        if (copy) _blocks.Add(block.Key); else _blocks.Remove(block.Key);
        return PreviewAsync();
    }

    public Task SetReplaceTemplateAsync(bool replace)
    {
        ReplaceTemplate = replace;
        return PreviewAsync();
    }

    public Task SetNameAsync(string? name)
    {
        Name = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        return PreviewAsync();
    }

    private ImportRequest Request(string? stamp) => new()
    {
        File = _file!.Value,
        Target = new DesignImportTarget { PostId = postId },
        Choices = new DesignImportChoices
        {
            ReplaceDisplays = [.. _displays.Select(d => new DisplayName { Field = d.Field, Key = d.Key })],
            CopyBlockTemplates = [.. _blocks],
            ReplaceTemplate = ReplaceTemplate,
            Name = Name
        },
        Stamp = stamp
    };

    /// <summary>What the import would do with the choices as they are.</summary>
    public async Task PreviewAsync()
    {
        if (_file is null) return;
        Busy = true;
        Error = null;
        try { Preview = await api().PreviewDesignImportAsync(Request(null)); }
        catch (Exception e)
        {
            Preview = null;
            Error = describe(e);
        }
        finally { Busy = false; }
    }

    /// <summary>
    /// Applies the previewed import: all of it, or nothing. When something changed since the preview (409) it previews
    /// again and says so; the answer is null until it is applied.
    /// </summary>
    public async Task<DesignImportDto?> ApplyAsync()
    {
        if (!CanApply || _file is null) return null;
        Busy = true;
        Error = null;
        try { return await api().ImportDesignFileAsync(Request(Preview!.Stamp)); }
        catch (ContentDesignerApiException e) when (e.StatusCode == 409)
        {
            await PreviewAsync();
            Error ??= L["Something changed since the preview. Check what would happen now, then import again."];
            return null;
        }
        catch (Exception e)
        {
            Error = describe(e);
            return null;
        }
        finally { Busy = false; }
    }
}
