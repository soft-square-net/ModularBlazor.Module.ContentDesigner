using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Localization;
using soft.square.net.Module.ContentDesigner.WidgetsDesigner.Api;
using soft.square.net.ModularBlazor.Abstractions;

namespace soft.square.net.Module.ContentDesigner.WidgetsDesigner.Panels;

/// <summary>What the pane and the editor share: the texts and the Widgets API client on the gateway.</summary>
public abstract class DesignerComponentBase : ComponentBase
{
    [Inject] protected IHttpClientFactory HttpClients { get; set; } = default!;
    [Inject] protected IStringLocalizerFactory Texts { get; set; } = default!;

    private IStringLocalizer? _l;

    /// <summary>This package's texts: its embedded i18n/{culture}.json, found by the host's localizer. Keys are the English texts.</summary>
    protected IStringLocalizer L => _l ??= Texts.Create(typeof(DesignerComponentBase));

    protected WidgetsApi Api => new(HttpClients.CreateClient(HttpClientNames.WebApi));

    protected static string Language => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;

    protected string AreaName(string area) => area switch
    {
        "post.sidebar" => L["Sidebar of the post"],
        "post.after-body" => L["After the post body (related list)"],
        _ => area,
    };
}
