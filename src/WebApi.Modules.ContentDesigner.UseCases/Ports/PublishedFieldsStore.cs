namespace soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

/// <summary>Writes the field versions kept with a published design, for the field rules backfill.</summary>
public interface IPublishedFieldsStore
{
    /// <summary>
    /// Keeps <paramref name="fields"/> with the design and writes nothing else of it. False, with nothing written, when
    /// the design is gone, is not at publication <paramref name="publishedVersion"/> any more, or somebody else saved
    /// it at that moment.
    /// </summary>
    Task<bool> TryKeepAsync(int designId, int publishedVersion, IReadOnlyList<JsonElement> fields, CancellationToken ct);
}
