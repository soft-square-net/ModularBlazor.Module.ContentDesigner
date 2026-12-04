using System.Text.Json.Nodes;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

/// <summary>
/// What a display draft holds when this module writes one (DynamicFields' <c>DisplayDraft</c>): its title per language,
/// its trees (<c>{ default, mobile?, tablet?, desktop?, amp? }</c>, each a display node as JSON) and the field versions it fits.
/// </summary>
public sealed record DisplayDraftSpec(IReadOnlyDictionary<string, string> Title, JsonObject Trees, string? Fits = null);

/// <summary>
/// DynamicFields' displays (<c>/api/dynamicfields/fields/{key}/displays</c>), through the gateway as the caller. Writing a
/// draft needs DynamicFields' <c>dynamicfields.displays</c> right.
/// </summary>
public interface IDisplaysApi
{
    /// <summary>The display's version (what a draft save names), or null when the field has no display by that key.</summary>
    Task<int?> VersionAsync(string field, string key, CancellationToken ct);

    /// <summary>
    /// Saves the display's draft (<paramref name="version"/> 0 creates the display). DynamicFields checks it; a refused
    /// draft throws <see cref="ExternalApiException"/> with its reasons.
    /// </summary>
    Task SaveDraftAsync(string field, string key, int version, DisplayDraftSpec draft, CancellationToken ct);

    /// <summary>
    /// The field's displays (<c>GET /fields/{key}/displays</c>): key, title per language, and whether one is published.
    /// Empty when the field has none or DynamicFields can't be reached (the caller then offers the starter formats).
    /// </summary>
    Task<IReadOnlyList<DisplayInfo>> ListAsync(string field, CancellationToken ct);
}

/// <summary>One of a field's displays: its key, its title per language, and whether a revision of it is published.</summary>
public sealed record DisplayInfo(string Key, IReadOnlyDictionary<string, string> Title, bool Published);
