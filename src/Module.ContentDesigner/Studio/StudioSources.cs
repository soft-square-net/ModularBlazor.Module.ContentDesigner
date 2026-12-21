using System.Text.Json;
using soft.square.net.ContentDesigner.Rendering.Model;
using soft.square.net.DynamicFields.Rendering.Host;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>
/// The files a block of the canvas shows through a DynamicFields display. The display draws a picture only from a file
/// it is given (<see cref="RenderSources.Files"/>), so each file id the block's values hold (itself and the blocks inside
/// it) gets Storage's short-lived link from <see cref="StudioAssetLinks"/>, which asks again before it expires.
/// </summary>
public static class StudioSources
{
    public static RenderSources? Of(RenderBlock block, StudioAssetLinks? links)
    {
        if (links is null) return null;
        var files = new Dictionary<string, RenderFile>(StringComparer.Ordinal);
        Collect(block, links, files);
        return files.Count == 0 ? null : new RenderSources { Files = files };
    }

    private static void Collect(RenderBlock block, StudioAssetLinks links, Dictionary<string, RenderFile> files)
    {
        Walk(block.Content, links, files);
        foreach (var child in block.Children ?? []) Collect(child, links, files);
    }

    private static void Walk(JsonElement value, StudioAssetLinks links, Dictionary<string, RenderFile> files)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.String:
                if (value.GetString() is { Length: 36 } id && !files.ContainsKey(id) && links.Resolve(id) is { } asset)
                    files[id] = new RenderFile(asset.Url);
                break;
            case JsonValueKind.Object:
                foreach (var property in value.EnumerateObject()) Walk(property.Value, links, files);
                break;
            case JsonValueKind.Array:
                foreach (var item in value.EnumerateArray()) Walk(item, links, files);
                break;
        }
    }
}
