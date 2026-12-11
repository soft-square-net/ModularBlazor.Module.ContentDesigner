using System.Text.Json;
using Microsoft.AspNetCore.Components;
using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.ContentDesigner.Rendering;
using soft.square.net.ContentDesigner.Rendering.Model;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;
using RenderDocument = soft.square.net.ContentDesigner.Rendering.Model.RenderDocument;
using RenderBlock = soft.square.net.ContentDesigner.Rendering.Model.RenderBlock;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>
/// The pictures of the Contents and Toolbox tiles: a content, or a block template applied to one, rendered alone by the
/// page renderer (<see cref="RenderMapping.Preview"/>), as the canvas and the published page draw it. Nothing is
/// captured or stored: a tile is the real render, scaled down, so it follows every edit.
/// </summary>
public static class StudioThumbs
{
    private static readonly JsonElement NoStyle = JsonDocument.Parse("{}").RootElement.Clone();

    /// <summary>The block of a content (the post's own contents, at any depth); null when the document has none.</summary>
    public static RenderBlock? Block(RenderDocument document, string contentId) => Find(document.Contents, contentId);

    private static RenderBlock? Find(IReadOnlyList<RenderBlock>? blocks, string contentId)
    {
        foreach (var block in blocks ?? [])
        {
            if (string.Equals(block.Id, contentId, StringComparison.OrdinalIgnoreCase)) return block;
            if (Find(block.Children, contentId) is { } child) return child;
        }
        return null;
    }

    /// <summary>A content alone; null when the document does not have it.</summary>
    public static PageModel? Content(RenderDocument? document, string contentId) =>
        document is not null && Block(document, contentId) is { } block ? RenderMapping.Preview(document, block) : null;

    /// <summary>
    /// A block template applied to a block of its field: the selected content when it is one, else the post's first, with
    /// the template's own values when it keeps some. A template of a field the post has no block of, with no values of its
    /// own, has no picture (null).
    /// </summary>
    public static PageModel? Template(RenderDocument? document, BlockTemplateDto template, string? selectedContentId = null)
    {
        if (document is null) return null;
        var sample = (selectedContentId is { } selected && Block(document, selected) is { } chosen && chosen.FieldKey == template.FieldKey ? chosen : null)
            ?? First(document.Contents, template.FieldKey);
        if (template.Content is { ValueKind: JsonValueKind.Object } own)
            sample = sample is null
                ? new RenderBlock("template-" + template.Id, "template-" + template.Id, template.FieldKey, 1, own, NoStyle)
                : sample with { Content = own };
        if (sample is null) return null;
        var applied = new RenderBlockTemplate(template.PartOrder, template.HiddenParts,
            template.Tokens is null ? null : new Dictionary<string, string>(template.Tokens));
        return RenderMapping.Preview(document, sample, applied);
    }

    private static RenderBlock? First(IReadOnlyList<RenderBlock>? blocks, string fieldKey)
    {
        foreach (var block in blocks ?? [])
        {
            if (block.FieldKey == fieldKey) return block;
            if (First(block.Children, fieldKey) is { } child) return child;
        }
        return null;
    }
}

/// <summary>
/// A studio panel that shows tiles: it keeps the Storage links of the files its pictures show (as the canvas does), and
/// renders again when one arrives.
/// </summary>
public abstract class ThumbPanelBase : StudioPanelBase
{
    [Inject] protected IHttpClientFactory HttpClients { get; set; } = default!;

    private StudioAssetLinks? _links;

    /// <summary>The render settings of the pictures.</summary>
    protected RenderSettings ThumbSettings { get; private set; } = new();

    protected override void OnInitialized()
    {
        base.OnInitialized();
        _links = new StudioAssetLinks(StudioAssetLinks.FromStorage(() => HttpClients.CreateClient(HttpClientNames.WebApi)));
        _links.Changed += OnLinksChanged;
        ThumbSettings = AdPreviews.With(RenderMapping.Settings(HttpClients.CreateClient(HttpClientNames.WebApi).BaseAddress, _links), () => Session?.View ?? Views.Mobile);
    }

    private void OnLinksChanged() => _ = InvokeAsync(StateHasChanged);

    public override void Dispose()
    {
        if (_links is not null)
        {
            _links.Changed -= OnLinksChanged;
            _links.Dispose();
        }
        base.Dispose();
    }
}
