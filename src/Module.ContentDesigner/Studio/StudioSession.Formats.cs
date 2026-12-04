using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>
/// The Personalized Formatter in the studio: the formats suggested for the post (ranked for the current view's device),
/// a preview of the post in one of them, and applying one. Applying a format is a design edit like any other (one undo
/// step, saved with the draft, published with Publish): the published page is then the post through that display. The
/// arrangement stays in the views, so "Use my arrangement" brings it back.
/// </summary>
public sealed partial class StudioSession
{
    /// <summary>The device the formats are ranked for: the current view's (AMP counts as mobile).</summary>
    public string FormatDevice => View switch
    {
        Studio.Views.Desktop => "desktop",
        Studio.Views.Tablet => "tablet",
        _ => "mobile"
    };

    /// <summary>The formats suggested for the post, best first; null when they could not be read (the error says why).</summary>
    public async Task<FormatSuggestions?> SuggestFormatsAsync()
    {
        FormatSuggestions? result = null;
        await RunAsync(async api => result = await api.SuggestFormatsAsync(PostId, FormatDevice), toast: false);
        return result;
    }

    /// <summary>The post shown in a format (or its own arrangement, for null), over the unsaved views.</summary>
    public async Task<PreviewDto?> PreviewFormatAsync(string? format, bool amp = false)
    {
        if (Views is null) return null;
        PreviewDto? result = null;
        var views = Views with { Format = format };
        await RunAsync(async api => result = await api.PreviewDesignAsync(PostId,
            new PreviewRequest { Amp = amp, Culture = Culture, Views = StudioJson.ToApi(views) }), toast: false);
        return result;
    }

    /// <summary>Shows the post in a format (null: its own arrangement again). One undo step; saved with the draft.</summary>
    public bool ApplyFormat(string? format) =>
        Edit(views => views.Format == format ? views : views with { Format = format });
}
