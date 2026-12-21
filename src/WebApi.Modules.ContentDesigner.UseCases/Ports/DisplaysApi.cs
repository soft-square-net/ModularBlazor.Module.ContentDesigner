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

    /// <summary>The displays named, and the child displays they use, as a bundle (<c>POST /displays/export</c>).</summary>
    Task<DisplayExportAnswer> ExportAsync(IReadOnlyList<DisplayName> displays, CancellationToken ct);

    /// <summary>
    /// Plans (<paramref name="dryRun"/>) or imports a bundle, all or nothing (<c>POST /displays/import</c>, which needs
    /// <c>dynamicfields.displays</c>).
    /// </summary>
    Task<IReadOnlyList<DisplayImportAnswer>> ImportAsync(System.Text.Json.JsonElement bundle, bool dryRun, IReadOnlyList<DisplayName> replace,
        IReadOnlyList<DisplayVersion> expected, CancellationToken ct);

    /// <summary>Removes a display an import just created, when the rest of the import could not be saved.</summary>
    Task DeleteAsync(string field, string key, int version, CancellationToken ct);

    /// <summary>
    /// The published displays that serve these field versions (<c>POST /displays/resolve</c>): for each one asked, the
    /// display, or null when the field has none of that key (the caller then uses DynamicFields' starter display). What
    /// DynamicFields does not answer (down, or a caller it refuses) is left out. The published page's renderer reads them
    /// to find the value each overridden node shows.
    /// </summary>
    Task<IReadOnlyDictionary<DisplayRef, soft.square.net.DynamicFields.Rendering.Model.ResolvedDisplay?>> ResolveAsync(
        IReadOnlyCollection<DisplayRef> displays, CancellationToken ct) =>
        Task.FromResult<IReadOnlyDictionary<DisplayRef, soft.square.net.DynamicFields.Rendering.Model.ResolvedDisplay?>>(
            new Dictionary<DisplayRef, soft.square.net.DynamicFields.Rendering.Model.ResolvedDisplay?>());

    /// <summary>
    /// As <see cref="ResolveAsync"/>, for a caller that must know the answer: a failure or a refusal is thrown
    /// (<see cref="ExternalApiException"/>). A display that is not in the answer is none, as are all of them when there is
    /// no DynamicFields (404).
    /// </summary>
    Task<IReadOnlyDictionary<DisplayRef, soft.square.net.DynamicFields.Rendering.Model.ResolvedDisplay?>> ReadAsync(
        IReadOnlyCollection<DisplayRef> displays, CancellationToken ct) => ResolveAsync(displays, ct);
}

/// <summary>A display of one field version, by key.</summary>
public sealed record DisplayRef(string Field, int Version, string Key);

/// <summary>A display named by field and key, as DynamicFields' bundle routes take it.</summary>
public sealed record DisplayName(string Field, string Key);

/// <summary>A display the export left out: <c>not-found</c> or <c>not-published</c>.</summary>
public sealed record DisplayNotExported(string Field, string Key, string Reason);

/// <summary>DynamicFields' export: its <c>dynamicfields.displays</c> bundle as it sent it, and what it left out.</summary>
public sealed record DisplayExportAnswer(System.Text.Json.JsonElement Bundle, IReadOnlyList<DisplayNotExported> Missing);

/// <summary>
/// One display of an import (DynamicFields' <c>DisplayImportItem</c>): <c>create</c>, <c>same</c>, <c>keep</c>,
/// <c>replace</c> or <c>blocked</c>; its version before (-1: none) or, once applied, after.
/// </summary>
public sealed record DisplayImportAnswer(string Field, string Key, string Action, int Version, bool Publish = false, bool Collision = false,
    string? Message = null);

/// <summary>The version a preview showed for a display (-1: none).</summary>
public sealed record DisplayVersion(string Field, string Key, int Version);

/// <summary>One of a field's displays: its key, its title per language, and whether a revision of it is published.</summary>
public sealed record DisplayInfo(string Key, IReadOnlyDictionary<string, string> Title, bool Published);
