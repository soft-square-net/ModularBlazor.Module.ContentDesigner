using Microsoft.Extensions.Localization;
using soft.square.net.Share.All.Localization;

namespace soft.square.net.Module.ContentDesigner;

/// <summary>
/// The module's texts, looked up by their English text, with the Arabic in i18n/ar.json (embedded by the Module SDK). It is
/// static, not injected, because the studio's session, edits and names speak to the user too; the localizer reads the
/// UI culture at each lookup, so it follows a language switch.
/// </summary>
public static class ModuleTexts
{
    public static IStringLocalizer L { get; } = new EmbeddedJsonStringLocalizerFactory().Create(typeof(ModuleTexts));
}
