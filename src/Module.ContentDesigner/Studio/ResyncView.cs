using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>
/// The re-sync window's model (independent views, V4): the 3-way comparison of an Own view with its base (the base when
/// the view was copied, the base now, the view) as a checklist of the base's changes. Every change starts picked except a
/// conflict (the view changed the same thing since). Applying takes only the picked ones. Through the open studio's
/// session when there is one (one undo step there), else straight through the API (one revision).
/// </summary>
public sealed class ResyncView
{
    /// <summary>The dialog's id: <c>{ postId: number, view: "mobile" | "tablet" | "desktop" | "amp" }</c>.</summary>
    public const string Dialog = "Module.ContentDesigner/resync-view";

    /// <summary>The window's title as the host shows it: Arabic, the designer's default; callers pass their own.</summary>
    public const string ArabicTitle = "مزامنة مع الأساس";

    /// <summary>The window's title in the UI's language.</summary>
    public static string Title(string view) => L["Re-sync {0} with its base", Views.Label(view)];

    private readonly int _postId;
    private readonly Func<ContentDesignerClient> _api;
    private readonly StudioSession? _session;
    private readonly HashSet<string> _picked = new(StringComparer.Ordinal);

    public ResyncView(int postId, string view, Func<ContentDesignerClient> api, StudioSession? session)
    {
        _postId = postId;
        View = view;
        _api = api;
        _session = session;
    }

    /// <summary>The view's key ("Desktop").</summary>
    public string View { get; }

    /// <summary>The comparison, once read.</summary>
    public ViewResync? Compare { get; private set; }

    /// <summary>The base's view key, once read.</summary>
    public string? Base => Compare?.Base is { } kind ? kind.ToString() : null;

    public IReadOnlyCollection<string> Picked => _picked;

    public bool IsPicked(string id) => _picked.Contains(id);

    public void Pick(string id, bool on)
    {
        if (on) _picked.Add(id);
        else _picked.Remove(id);
    }

    /// <summary>Picks every change, or none.</summary>
    public void PickAll(bool on)
    {
        _picked.Clear();
        if (on && Compare is { } compare) foreach (var change in compare.Changes) _picked.Add(change.Id);
    }

    /// <summary>The key of a view as the route names it ("desktop") or as the model does ("Desktop"); null when it names none.</summary>
    public static string? ViewOf(string? key) =>
        key is null ? null : Views.All.FirstOrDefault(v => string.Equals(v, key, StringComparison.OrdinalIgnoreCase));

    /// <summary>Reads the comparison (the studio saves unsaved edits first) and picks every change that is not a conflict.</summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        ViewResync? compare;
        if (_session is not null)
        {
            compare = await _session.CompareWithBaseAsync(View);
            if (compare is null) throw new InvalidOperationException(_session.Error ?? L["The view could not be compared with its base."]);
        }
        else
        {
            compare = await _api().CompareViewWithBaseAsync(_postId, Views.Device(View), ct);
        }
        Compare = compare;
        _picked.Clear();
        foreach (var change in compare.Changes.Where(c => !c.Conflict)) _picked.Add(change.Id);
    }

    /// <summary>
    /// Takes the picked changes (in the comparison's order) and the base's version now. With none picked, the view only
    /// remembers that version: the base's changes so far are declined. Returns whether it applied.
    /// </summary>
    public async Task<bool> ApplyAsync(CancellationToken ct = default)
    {
        if (Compare is not { } compare) return false;
        IReadOnlyList<string> ids = [.. compare.Changes.Select(c => c.Id).Where(_picked.Contains)];
        if (_session is not null) return await _session.ResyncViewAsync(View, ids);
        var api = _api();
        var design = await api.GetDesignAsync(_postId, ct);
        await api.ResyncViewAsync(_postId, Views.Device(View), new ResyncRequest { Version = design.Version, Changes = [.. ids] }, ct);
        return true;
    }
}
