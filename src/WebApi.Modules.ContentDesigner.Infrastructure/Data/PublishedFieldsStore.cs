using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.Infrastructure.Data;

/// <summary>
/// <see cref="IPublishedFieldsStore"/> over the module's context. The design is read again, and its one changed column
/// is written on the condition that its version is still the one just read. Nothing stays tracked: the backfill goes on
/// to other designs, and a write that lost its race would otherwise be tried again with theirs.
/// </summary>
public sealed class PublishedFieldsStore(ContentDesignerDbContext db) : IPublishedFieldsStore
{
    public async Task<bool> TryKeepAsync(int designId, int publishedVersion, IReadOnlyList<JsonElement> fields, CancellationToken ct)
    {
        var design = await db.PostDesigns.FirstOrDefaultAsync(d => d.Id == designId, ct);
        if (design is null) return false;
        try
        {
            if (design.Published is null || design.PublishedVersion != publishedVersion) return false;
            design.KeepFields(fields);
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }
        finally
        {
            db.Entry(design).State = EntityState.Detached;
        }
    }
}
