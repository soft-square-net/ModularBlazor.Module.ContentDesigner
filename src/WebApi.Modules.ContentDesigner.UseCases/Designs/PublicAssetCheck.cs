using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Publishing;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;

/// <summary>A file value of a post: its Storage id, the node it is in (null: the post's own values), the value's key and a JSON Pointer to it.</summary>
public sealed record AssetUse(string Id, string? NodeId, string Property, string Path);

/// <summary>
/// The rule "every file a post shows is public": the page shows a file at its public address
/// (<c>ContentDesigner:AssetUrlTemplate</c>, <c>/api/storage/public/{tenant}/{id}</c>), which answers only for a file in a
/// public Storage folder. A file in a private folder (or deleted) would be a broken picture for every reader, with no
/// warning, so it is an error: the studio's Check shows it and the publish check (<see cref="DesignPublishCheck"/>) stops
/// Content's publish with it. Both use this class, so they never disagree.
/// <para>Whether a file is public is asked as a reader who is not signed in (<see cref="IPublicAssetsApi"/>), so the answer
/// is the same for a writer who cannot open the folder. Only Storage file ids (GUIDs) are asked, at most
/// <see cref="MaxAsked"/> per post. An address template that is not a gateway path (a CDN) is not checked.</para>
/// </summary>
public sealed class PublicAssetCheck(IPublicAssetsApi api, IOptions<ContentDesignerOptions> options, ITenantContext tenant)
{
    /// <summary>The design problem's code and the publish finding's rule.</summary>
    public const string Rule = "asset-private";

    /// <summary>The most files one check asks about; the rest are not checked.</summary>
    public const int MaxAsked = 40;

    /// <summary>
    /// The file values of a document (the post's own and every block's, at any depth), each use once: the keys the field
    /// versions declare as <c>Asset</c> values, a single id or a list of them.
    /// </summary>
    public static IReadOnlyList<AssetUse> Uses(JsonElement document, PostFields postFields)
    {
        var uses = new List<AssetUse>();
        if (postFields.Kind is { } kind)
            Collect(PostDocuments.Root(document), AssetKeys(kind), null, "/content", uses);

        void Walk(JsonElement node, string at, int depth)
        {
            if (depth > 16) return;
            var index = 0;
            foreach (var child in PostDocuments.Children(node))
            {
                var path = $"{at}/children/{index.ToString(CultureInfo.InvariantCulture)}";
                if (postFields.Block(PostDocuments.Str(child, "schemaId") ?? "", PostDocuments.Int(child, "schemaVersion")) is { } field &&
                    child.TryGetProperty("content", out var content))
                    Collect(content, AssetKeys(field), PostDocuments.Str(child, "nodeId"), path + "/content", uses);
                Walk(child, path, depth + 1);
                index++;
            }
        }
        Walk(document, "", 0);
        return uses;
    }

    private static IEnumerable<string> AssetKeys(FieldVersionInfo field) => field.Values.Where(v => v.Kind == "Asset").Select(v => v.Key);

    private static void Collect(JsonElement content, IEnumerable<string> keys, string? nodeId, string at, List<AssetUse> uses)
    {
        if (content.ValueKind != JsonValueKind.Object) return;
        foreach (var key in keys)
        {
            if (!content.TryGetProperty(key, out var value)) continue;
            var path = $"{at}/{key}";
            if (value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } id) uses.Add(new(id, nodeId, key, path));
            else if (value.ValueKind == JsonValueKind.Array)
            {
                var i = 0;
                foreach (var item in value.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 } each)
                        uses.Add(new(each, nodeId, key, $"{path}/{i.ToString(CultureInfo.InvariantCulture)}"));
                    i++;
                }
            }
        }
    }

    /// <summary>The page's address of a file, relative to the gateway; null when the template is not a gateway path.</summary>
    public string? AddressOf(string id)
    {
        var template = PublicAddresses.ForTenant(options.Value.AssetUrlTemplate, tenant);
        return template.StartsWith('/') && !template.StartsWith("//", StringComparison.Ordinal)
            ? template.Replace("{id}", Uri.EscapeDataString(id), StringComparison.Ordinal)
            : null;
    }

    /// <summary>Each file use with what a reader gets at its address. Uses that are not Storage ids, or not checked, are left out.</summary>
    public async Task<IReadOnlyList<(AssetUse Use, AssetReach Reach)>> FindAsync(JsonElement document, PostFields postFields, CancellationToken ct)
    {
        var uses = Uses(document, postFields).Where(u => Guid.TryParse(u.Id, out var g) && g != Guid.Empty).ToList();
        if (uses.Count == 0 || AddressOf(uses[0].Id) is null) return [];
        var reach = new Dictionary<string, AssetReach>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in uses.Select(u => u.Id).Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxAsked))
            reach[id] = await api.ReachAsync(AddressOf(id)!, ct);
        return [.. uses.Where(u => reach.ContainsKey(u.Id)).Select(u => (u, reach[u.Id]))];
    }

    /// <summary>The studio's problems: an error for each file readers would not see, one warning when Storage did not answer.</summary>
    public async Task<IReadOnlyList<DesignProblem>> ProblemsAsync(ContentPost post, PostFields postFields, CancellationToken ct)
    {
        var found = await FindAsync(post.Document, postFields, ct);
        var problems = found.Where(f => f.Reach == AssetReach.NotPublic)
            .Select(f => new DesignProblem(null, ProblemSeverity.Error, Rule, f.Use.Path, Message(f.Use) + " " + Fix(), f.Use.NodeId))
            .ToList();
        if (found.Any(f => f.Reach == AssetReach.Unknown))
            problems.Add(new DesignProblem(null, ProblemSeverity.Warning, Rule, "",
                Texts.T("Storage did not answer, so whether the post's images are public was not checked.")));
        return problems;
    }

    /// <summary>The publish check's findings; throws when Storage did not answer, so publishing waits instead of going on unchecked.</summary>
    public async Task<IReadOnlyList<PublishFinding>> FindingsAsync(JsonElement document, PostFields postFields, CancellationToken ct)
    {
        var found = await FindAsync(document, postFields, ct);
        if (found.Any(f => f.Reach == AssetReach.Unknown))
            throw new InvalidOperationException("Storage did not answer whether the post's files are public.");
        return [.. found.Where(f => f.Reach == AssetReach.NotPublic).Select(f =>
            new PublishFinding(Rule, PublishCheckLevel.Blocks, Message(f.Use) + " " + Fix())
            {
                Fix = Fix(),
                Where = new PublishFindingWhere(f.Use.NodeId, f.Use.Property),
            })];
    }

    public static string Message(AssetUse use) =>
        Texts.T("The image in '{0}' is in a private folder (or was deleted): readers would see a broken picture.", use.Property);

    public static string Fix() => Texts.T("Move the file to a public folder in Storage, or pick another one.");
}
