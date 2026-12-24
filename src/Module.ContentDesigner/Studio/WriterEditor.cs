using System.Text.Json;
using soft.square.net.ModularBlazor.Abstractions;
using static soft.square.net.Module.ContentDesigner.ModuleTexts;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>What the Writer opens DynamicFields' editor on: a field at a version, with the values and the style it starts from.</summary>
public sealed record WriterValues(string Field, int Version, JsonElement Content, JsonElement Style, int PostId, bool RichTextReadOnly = false)
{
    public static JsonElement Nothing { get; } = JsonSerializer.SerializeToElement(new { });

    internal object Parameters() => new
    {
        field = Field, version = Version, content = Content, style = Style, postId = PostId.ToString(System.Globalization.CultureInfo.InvariantCulture),
        richTextReadOnly = RichTextReadOnly ? true : (bool?)null
    };
}

/// <summary>Opens the editor and saves its answer. The dialog closes before the save, so a refused one opens it again with what was typed.</summary>
public static class WriterEditor
{
    /// <param name="save">Null when saved, else why not. The answer's field version may be newer than the one asked for.</param>
    /// <returns>Whether something was saved; false when the user cancelled.</returns>
    public static async Task<bool> EditAsync(IModuleDialogs dialogs, WriterValues values, Func<WriterValues, Task<string?>> save)
    {
        DialogOptions? options = null;
        while (true)
        {
            var result = await dialogs.ShowAsync(NodeEditorKeys.Dialog, values.Parameters(), options);
            if (result.Canceled || result.Data is not { ValueKind: JsonValueKind.Object } data
                || !data.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Object) return false;
            values = values with
            {
                Version = data.TryGetProperty("version", out var v) && v.TryGetInt32(out var version) && version > 0 ? version : values.Version,
                Content = content,
                Style = data.TryGetProperty("style", out var s) && s.ValueKind == JsonValueKind.Object ? s : values.Style
            };
            if (await save(values) is not { } refusal) return true;
            options = new DialogOptions { Title = L["Not saved: {0}", refusal], CloseOnOverlayClick = false };
        }
    }
}
