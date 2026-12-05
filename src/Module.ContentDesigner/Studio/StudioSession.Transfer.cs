using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>A display an import wrote.</summary>
public sealed record ImportedDisplay(string Field, string Key);

/// <summary>Design files (X1): the draft as a file, and what an import left behind, read again.</summary>
public sealed partial class StudioSession
{
    /// <summary>The draft as a file, unsaved edits saved first; null when it failed.</summary>
    public async Task<DesignExportDto?> ExportDesignAsync()
    {
        // Someone who may only read exports the stored draft.
        if (!Locked && !await SavedFirstAsync()) return null;
        DesignExportDto? export = null;
        await RunAsync(async api => export = await api.ExportPostDesignAsync(PostId));
        return export;
    }

    /// <summary>
    /// After an import: the templates again, the displays it wrote, and (into this post) the imported draft, with the
    /// draft before it one Undo away.
    /// </summary>
    public Task<bool> TakeImportAsync(IReadOnlyList<ImportedDisplay> displays, bool designChanged) => RunAsync(async api =>
    {
        await LoadBlockTemplatesAsync(api);
        Templates = await api.ListDocumentTemplatesAsync(Workspace!.Post.Kind);
        foreach (var display in displays) DisplaySaved?.Invoke(display.Field, display.Key);
        if (!designChanged) return;
        var workspace = await api.GetWorkspaceAsync(PostId, Culture);
        Accept(workspace);
        if (workspace.Design is { } design) TakeDesign(design, clearHistory: false);
        RaiseSaved();
    });

    /// <summary>Shows a failure that was not an API call's.</summary>
    internal void Fail(string message) => _ = _toast(message, "error");
}
