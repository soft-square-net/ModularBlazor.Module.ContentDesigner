using soft.square.net.WebApi.Modules.ContentDesigner.Core;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.Designs;

namespace soft.square.net.WebApi.Modules.ContentDesigner.Core.TemplateAggregate;

/// <summary>
/// A block template: how one block field (<c>block.video</c>, ...) looks in one view. The order of its inner parts (the
/// field's value keys: caption before credit, ...), the ones it hides, its style tokens, and optionally a content (a
/// DynamicFields node as JSON: <c>{ field, fieldVersion, content, style }</c>) for a block that brings its values along.
/// </summary>
public sealed class BlockTemplate : AggregateRoot<int>, ITenantOwned
{
    public const int NameMaxLength = 200;
    public const int FieldKeyMaxLength = 100;
    public const int MaxParts = 50;
    public const int ContentMaxLength = 64 * 1024;

    private BlockTemplate() { } // EF Core

    public string TenantId { get; set; } = "";
    public string Name { get; private set; } = "";
    public string FieldKey { get; private set; } = "";
    public ViewKind View { get; private set; }
    public IReadOnlyList<string> PartOrder { get; private set; } = [];
    public IReadOnlyList<string> HiddenParts { get; private set; } = [];
    public IReadOnlyDictionary<string, string> Tokens { get; private set; } = StyleTokens.Empty;

    /// <summary>The block's content as a JSON node, or null.</summary>
    public string? ContentJson { get; private set; }

    /// <summary>
    /// Where the one-time migration to displays (Displays D2) took the template: <c>display:{key}</c> (a draft display
    /// of its field) or <c>overrides</c> (folded into the one placement that used it); null while it is not migrated.
    /// The row itself is kept, so the migration can be undone.
    /// </summary>
    public string? MigratedTo { get; private set; }

    public DateTimeOffset? MigratedAt { get; private set; }

    /// <summary>What the migration changed (JSON), so <see cref="Unmigrate"/> can put it back; null while not migrated.</summary>
    public string? MigrationJson { get; private set; }

    public const int MigratedToMaxLength = 100;
    public const int MigrationMaxLength = 256 * 1024;

    public string CreatedBy { get; private set; } = "";
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public int Version { get; private set; }

    public static BlockTemplate Create(string name, string fieldKey, ViewKind view, IReadOnlyList<string>? partOrder,
        IReadOnlyList<string>? hiddenParts, IReadOnlyDictionary<string, string>? tokens, string? contentJson, string by, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(by)) throw new DomainException(Texts.T("A template needs its author."));
        if (string.IsNullOrWhiteSpace(fieldKey) || fieldKey.Length > FieldKeyMaxLength) throw new DomainException(Texts.T("A block template is for a block field (its key)."));
        var template = new BlockTemplate { FieldKey = fieldKey, View = view, CreatedBy = by, CreatedAt = now, UpdatedAt = now };
        template.Set(name, partOrder, hiddenParts, tokens, contentJson);
        return template;
    }

    public void Edit(string name, IReadOnlyList<string>? partOrder, IReadOnlyList<string>? hiddenParts,
        IReadOnlyDictionary<string, string>? tokens, string? contentJson, DateTimeOffset now)
    {
        Set(name, partOrder, hiddenParts, tokens, contentJson);
        UpdatedAt = now;
        Version++;
    }

    /// <summary>Records where the migration took the template and what it changed (the way back).</summary>
    public void Migrate(string to, string? changes, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(to) || to.Length > MigratedToMaxLength) throw new DomainException(Texts.T("A migrated block template names where it went."));
        if (changes is { Length: > MigrationMaxLength }) throw new DomainException(Texts.T("A block template's migration record is at most {0} KB.", MigrationMaxLength / 1024));
        MigratedTo = to;
        MigrationJson = changes;
        MigratedAt = now;
    }

    /// <summary>Forgets the migration (after its changes were put back): the template counts as not migrated again.</summary>
    public void Unmigrate()
    {
        MigratedTo = null;
        MigrationJson = null;
        MigratedAt = null;
    }

    private void Set(string name, IReadOnlyList<string>? partOrder, IReadOnlyList<string>? hiddenParts,
        IReadOnlyDictionary<string, string>? tokens, string? contentJson)
    {
        Name = Names.Checked(name, NameMaxLength, "A block template");
        PartOrder = Keys(partOrder, "The part order");
        HiddenParts = Keys(hiddenParts, "The hidden parts");
        Tokens = StyleTokens.Checked(tokens, "A block template");
        if (contentJson is { Length: > ContentMaxLength }) throw new DomainException(Texts.T("A block template's content is at most {0} KB.", ContentMaxLength / 1024));
        if (contentJson is not null)
        {
            try
            {
                using var json = System.Text.Json.JsonDocument.Parse(contentJson);
                if (json.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object ||
                    !json.RootElement.TryGetProperty("field", out var field) || field.GetString() != FieldKey)
                    throw new DomainException(Texts.T("A block template's content is a node of '{0}'.", FieldKey));
            }
            catch (System.Text.Json.JsonException) { throw new DomainException(Texts.T("A block template's content is JSON.")); }
        }
        ContentJson = contentJson;
    }

    private static IReadOnlyList<string> Keys(IReadOnlyList<string>? keys, string what)
    {
        if (keys is null || keys.Count == 0) return [];
        if (keys.Count > MaxParts) throw new DomainException(Texts.T("{0} has at most {1} keys.", what, MaxParts));
        if (keys.Any(k => string.IsNullOrWhiteSpace(k) || k.Length > PartRef.MaxKeyLength)) throw new DomainException(Texts.T("{0} holds value keys.", what));
        if (keys.Distinct(StringComparer.Ordinal).Count() != keys.Count) throw new DomainException(Texts.T("{0} names a key twice.", what));
        return [.. keys];
    }
}
