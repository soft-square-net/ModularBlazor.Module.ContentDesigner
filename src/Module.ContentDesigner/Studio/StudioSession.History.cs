using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Studio;

// The design's history (R2): its revisions, what changed between two of them (or a revision and the draft), and a
// restore that makes an earlier revision the new draft.
public sealed partial class StudioSession
{
    /// <summary>The design's revisions as last read, the newest first (one page).</summary>
    public IReadOnlyList<DesignRevisionDto> Revisions { get; private set; } = [];

    /// <summary>How many revisions the server keeps for the design.</summary>
    public int RevisionTotal { get; private set; }

    /// <summary>The design version <see cref="Revisions"/> was read at: a newer design means the list is out of date.</summary>
    public int? RevisionsReadAt { get; private set; }

    public bool HistoryStale => Design is not null && RevisionsReadAt != Design.Version;

    /// <summary>Reads the newest revisions (a page of <paramref name="take"/>).</summary>
    public Task<bool> LoadHistoryAsync(int take = 50) => RunAsync(async api =>
    {
        if (Design is null) return;
        var version = Design.Version;
        var page = await api.ListDesignRevisionsAsync(PostId, 1, take);
        Revisions = [.. page.Items];
        RevisionTotal = page.Total;
        RevisionsReadAt = version;
    }, toast: false);

    /// <summary>
    /// What changed between two states of the design: a revision number, <c>draft</c> or <c>published</c> (null on
    /// either side takes the server's default). Null when it could not be read (the error is in <see cref="Error"/>).
    /// </summary>
    public async Task<DesignDiffDto?> DiffAsync(string? from, string? to)
    {
        DesignDiffDto? diff = null;
        await RunAsync(async api => diff = await api.DiffDesignAsync(PostId, from, to), toast: false);
        return diff;
    }

    /// <summary>
    /// Makes an earlier revision the draft, as a new revision; unsaved edits are saved first, so they stay in the history.
    /// The published design is untouched until the next Publish.
    /// </summary>
    public async Task<bool> RestoreRevisionAsync(int number)
    {
        if (Locked || !await SavedFirstAsync()) return false;
        var restored = await RunAsync(async api =>
        {
            var design = await api.RestoreDesignRevisionAsync(PostId, number, new RestoreRequest { Version = Design!.Version });
            TakeDesign(design, clearHistory: false); // Undo goes back to the draft before the restore
            await _toast(L["Revision {0} is the draft now. Publish to show it.", number], "success");
            RaiseSaved();
        });
        if (restored) await LoadHistoryAsync();
        return restored;
    }
}
