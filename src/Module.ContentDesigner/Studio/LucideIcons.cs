using Microsoft.JSInterop;
using soft.square.net.ModularBlazor.Abstractions.MudTail;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>
/// The studio's icons. They are MudTail's: a pane or a button names a real Lucide icon ("list-tree"), and the markup comes
/// from MudTail's <c>getIconSvg</c>, so every module draws the same icon. MudTail's own set is a small curated map under
/// alias names, so the studio registers the Lucide icons MudTail lacks once, with <c>registerIcons</c>, when the studio opens
/// (<see cref="EnsureAsync"/>). Razor draws synchronously, so the markup is fetched once per name and kept; an icon MudTail
/// does not know (a pane from another module) gets <see cref="Default"/>, never nothing. The markup of the registered icons
/// is Lucide's (1.70, ISC licence).
/// </summary>
public static class LucideIcons
{
    /// <summary>The neutral icon of a pane or command whose icon MudTail does not know.</summary>
    public const string Default = "square-dashed";

    // Lucide icons MudTail's curated map has no entry for (or only under another name). Registered once, only when missing.
    private static readonly Dictionary<string, string> Extras = new(StringComparer.Ordinal)
    {
        ["trash-2"] = "<path d='M10 11v6'/><path d='M14 11v6'/><path d='M19 6v14a2 2 0 0 1-2 2H7a2 2 0 0 1-2-2V6'/><path d='M3 6h18'/><path d='M8 6V4a2 2 0 0 1 2-2h4a2 2 0 0 1 2 2v2'/>",
        ["layout-grid"] = "<rect width='7' height='7' x='3' y='3' rx='1'/><rect width='7' height='7' x='14' y='3' rx='1'/><rect width='7' height='7' x='14' y='14' rx='1'/><rect width='7' height='7' x='3' y='14' rx='1'/>",
        ["layout-template"] = "<rect width='18' height='7' x='3' y='3' rx='1'/><rect width='9' height='7' x='3' y='14' rx='1'/><rect width='5' height='7' x='16' y='14' rx='1'/>",
        ["library"] = "<path d='m16 6 4 14'/><path d='M12 6v14'/><path d='M8 8v12'/><path d='M4 4v16'/>",
        ["chevron-right"] = "<path d='m9 18 6-6-6-6'/>",
        ["chevron-down"] = "<path d='m6 9 6 6 6-6'/>",
        ["code"] = "<path d='m16 18 6-6-6-6'/><path d='m8 6-6 6 6 6'/>",
        ["layers"] = "<path d='M12.83 2.18a2 2 0 0 0-1.66 0L2.6 6.08a1 1 0 0 0 0 1.83l8.58 3.91a2 2 0 0 0 1.66 0l8.58-3.9a1 1 0 0 0 0-1.83z'/><path d='M2 12a1 1 0 0 0 .58.91l8.6 3.91a2 2 0 0 0 1.65 0l8.58-3.9A1 1 0 0 0 22 12'/><path d='M2 17a1 1 0 0 0 .58.91l8.6 3.91a2 2 0 0 0 1.65 0l8.58-3.9A1 1 0 0 0 22 17'/>",
        ["list-tree"] = "<path d='M8 5h13'/><path d='M13 12h8'/><path d='M13 19h8'/><path d='M3 10a2 2 0 0 0 2 2h3'/><path d='M3 5v12a2 2 0 0 0 2 2h3'/>",
        ["shapes"] = "<path d='M8.3 10a.7.7 0 0 1-.626-1.079L11.4 3a.7.7 0 0 1 1.198-.043L16.3 8.9a.7.7 0 0 1-.572 1.1Z'/><rect x='3' y='14' width='7' height='7' rx='1'/><circle cx='17.5' cy='17.5' r='3.5'/>",
        ["folder-tree"] = "<path d='M20 10a1 1 0 0 0 1-1V6a1 1 0 0 0-1-1h-2.5a1 1 0 0 1-.8-.4l-.9-1.2A1 1 0 0 0 15 3h-2a1 1 0 0 0-1 1v5a1 1 0 0 0 1 1Z'/><path d='M20 21a1 1 0 0 0 1-1v-3a1 1 0 0 0-1-1h-2.9a1 1 0 0 1-.88-.55l-.42-.85a1 1 0 0 0-.92-.6H13a1 1 0 0 0-1 1v5a1 1 0 0 0 1 1Z'/><path d='M3 5a2 2 0 0 0 2 2h3'/><path d='M3 3v13a2 2 0 0 0 2 2h3'/>",
        ["sliders-horizontal"] = "<path d='M10 5H3'/><path d='M12 19H3'/><path d='M14 3v4'/><path d='M16 17v4'/><path d='M21 12h-9'/><path d='M21 19h-5'/><path d='M21 5h-7'/><path d='M8 10v4'/><path d='M8 12H3'/>",
        ["braces"] = "<path d='M8 3H7a2 2 0 0 0-2 2v5a2 2 0 0 1-2 2 2 2 0 0 1 2 2v5c0 1.1.9 2 2 2h1'/><path d='M16 21h1a2 2 0 0 0 2-2v-5c0-1.1.9-2 2-2a2 2 0 0 1-2-2V5a2 2 0 0 0-2-2h-1'/>",
        ["workflow"] = "<rect width='8' height='8' x='3' y='3' rx='2'/><path d='M7 11v4a2 2 0 0 0 2 2h4'/><rect width='8' height='8' x='13' y='13' rx='2'/>",
        ["circle-alert"] = "<circle cx='12' cy='12' r='10'/><line x1='12' x2='12' y1='8' y2='12'/><line x1='12' x2='12.01' y1='16' y2='16'/>",
        ["activity"] = "<path d='M22 12h-2.48a2 2 0 0 0-1.93 1.46l-2.35 8.36a.25.25 0 0 1-.48 0L9.24 2.18a.25.25 0 0 0-.48 0l-2.35 8.36A2 2 0 0 1 4.49 12H2'/>",
        ["arrow-left"] = "<path d='m12 19-7-7 7-7'/><path d='M19 12H5'/>",
        ["undo-2"] = "<path d='M9 14 4 9l5-5'/><path d='M4 9h10.5a5.5 5.5 0 0 1 5.5 5.5a5.5 5.5 0 0 1-5.5 5.5H11'/>",
        ["redo-2"] = "<path d='m15 14 5-5-5-5'/><path d='M20 9H9.5A5.5 5.5 0 0 0 4 14.5A5.5 5.5 0 0 0 9.5 20H13'/>",
        ["rotate-ccw"] = "<path d='M3 12a9 9 0 1 0 9-9 9.75 9.75 0 0 0-6.74 2.74L3 8'/><path d='M3 3v5h5'/>",
        // The view tabs' device icons (icons-only tabs in the new studio's toolbar)
        ["smartphone"] = "<rect width='14' height='20' x='5' y='2' rx='2' ry='2'/><path d='M12 18h.01'/>",
        ["tablet"] = "<rect width='16' height='20' x='4' y='2' rx='2' ry='2'/><line x1='12' x2='12.01' y1='18' y2='18'/>",
        ["monitor"] = "<rect width='20' height='14' x='2' y='3' rx='2'/><line x1='8' x2='16' y1='21' y2='21'/><line x1='12' x2='12' y1='17' y2='21'/>",
        ["zap"] = "<path d='M4 14a1 1 0 0 1-.78-1.63l9.9-10.2a.5.5 0 0 1 .86.46l-1.92 6.02A1 1 0 0 0 13 10h7a1 1 0 0 1 .78 1.63l-9.9 10.2a.5.5 0 0 1-.86-.46l1.92-6.02A1 1 0 0 0 11 14z'/>",
        // S4 (the Writer workspace)
        ["list-checks"] = "<path d='m3 17 2 2 4-4'/><path d='m3 7 2 2 4-4'/><path d='M13 6h8'/><path d='M13 12h8'/><path d='M13 18h8'/>",
        ["italic"] = "<line x1='19' x2='10' y1='4' y2='4'/><line x1='14' x2='5' y1='20' y2='20'/><line x1='15' x2='9' y1='4' y2='20'/>",
        ["heading"] = "<path d='M6 12h12'/><path d='M6 20V4'/><path d='M18 20V4'/>",
        ["list"] = "<path d='M3 5h.01'/><path d='M3 12h.01'/><path d='M3 19h.01'/><path d='M8 5h13'/><path d='M8 12h13'/><path d='M8 19h13'/>",
        ["plus"] = "<path d='M5 12h14'/><path d='M12 5v14'/>",
        ["lock"] = "<rect width='18' height='11' x='3' y='11' rx='2' ry='2'/><path d='M7 11V7a5 5 0 0 1 10 0v4'/>",
        ["circle"] = "<circle cx='12' cy='12' r='10'/>",
        ["triangle-alert"] = "<path d='m21.73 18-8-14a2 2 0 0 0-3.48 0l-8 14A2 2 0 0 0 4 21h16a2 2 0 0 0 1.73-3'/><path d='M12 9v4'/><path d='M12 17h.01'/>",
        ["check"] = "<path d='M20 6 9 17l-5-5'/>",
        ["circle-check"] = "<circle cx='12' cy='12' r='10'/><path d='m16 9-5.5 5.5L8 12'/>",
        ["save"] = "<path d='M15.2 3a2 2 0 0 1 1.4.6l3.8 3.8a2 2 0 0 1 .6 1.4V19a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2z'/><path d='M17 21v-7a1 1 0 0 0-1-1H8a1 1 0 0 0-1 1v7'/><path d='M7 3v4a1 1 0 0 0 1 1h7'/>",
        ["send"] = "<path d='M14.536 21.686a.5.5 0 0 0 .937-.024l6.5-19a.496.496 0 0 0-.635-.635l-19 6.5a.5.5 0 0 0-.024.937l7.93 3.18a2 2 0 0 1 1.112 1.11z'/><path d='m21.854 2.147-10.94 10.939'/>",
        ["refresh-cw"] = "<path d='M3 12a9 9 0 0 1 9-9 9.75 9.75 0 0 1 6.74 2.74L21 8'/><path d='M21 3v5h-5'/><path d='M21 12a9 9 0 0 1-9 9 9.75 9.75 0 0 1-6.74-2.74L3 16'/><path d='M8 16H3v5'/>",
        ["eye"] = "<path d='M2.062 12.348a1 1 0 0 1 0-.696 10.75 10.75 0 0 1 19.876 0 1 1 0 0 1 0 .696 10.75 10.75 0 0 1-19.876 0'/><circle cx='12' cy='12' r='3'/>",
        ["eye-off"] = "<path d='M10.733 5.076a10.744 10.744 0 0 1 11.205 6.575 1 1 0 0 1 0 .696 10.747 10.747 0 0 1-1.444 2.49'/><path d='M14.084 14.158a3 3 0 0 1-4.242-4.242'/><path d='M17.479 17.499a10.75 10.75 0 0 1-15.417-5.151 1 1 0 0 1 0-.696 10.75 10.75 0 0 1 4.446-5.143'/><path d='m2 2 20 20'/>",
        ["link"] = "<path d='M10 13a5 5 0 0 0 7.54.54l3-3a5 5 0 0 0-7.07-7.07l-1.72 1.71'/><path d='M14 11a5 5 0 0 0-7.54-.54l-3 3a5 5 0 0 0 7.07 7.07l1.71-1.71'/>",
        ["git-fork"] = "<circle cx='12' cy='18' r='3'/><circle cx='6' cy='6' r='3'/><circle cx='18' cy='6' r='3'/><path d='M18 9v2c0 .6-.4 1-1 1H7c-.6 0-1-.4-1-1V9'/><path d='M12 12v3'/>",
        ["refresh-ccw"] = "<path d='M21 12a9 9 0 0 0-9-9 9.75 9.75 0 0 0-6.74 2.74L3 8'/><path d='M3 3v5h5'/><path d='M3 12a9 9 0 0 0 9 9 9.75 9.75 0 0 0 6.74-2.74L21 16'/><path d='M16 16h5v5'/>",
        ["layout-dashboard"] = "<rect width='7' height='9' x='3' y='3' rx='1'/><rect width='7' height='5' x='14' y='3' rx='1'/><rect width='7' height='9' x='14' y='12' rx='1'/><rect width='7' height='5' x='3' y='16' rx='1'/>",
        ["image"] = "<rect width='18' height='18' x='3' y='3' rx='2' ry='2'/><circle cx='9' cy='9' r='2'/><path d='m21 15-3.086-3.086a2 2 0 0 0-2.828 0L6 21'/>",
        ["type"] = "<path d='M12 4v16'/><path d='M4 7V5a1 1 0 0 1 1-1h14a1 1 0 0 1 1 1v2'/><path d='M9 20h6'/>",
        ["paint-bucket"] = "<path d='m19 11-8-8-8.6 8.6a2 2 0 0 0 0 2.8l5.2 5.2c.8.8 2 .8 2.8 0L19 11Z'/><path d='m5 2 5 5'/><path d='M2 13h15'/><path d='M22 20a2 2 0 1 1-4 0c0-1.6 1.7-2.4 2-4 .3 1.6 2 2.4 2 4Z'/>",
        ["baseline"] = "<path d='M4 20h16'/><path d='m6 16 6-12 6 12'/><path d='M8 12h8'/>",
        ["a-large-small"] = "<path d='M21 14h-5'/><path d='M16 16v-3.5a2.5 2.5 0 0 1 5 0V16'/><path d='M4.5 13h6'/><path d='m3 16 4.5-9 4.5 9'/>",
        ["move-vertical"] = "<path d='M12 2v20'/><path d='m8 18 4 4 4-4'/><path d='m8 6 4-4 4 4'/>",
        ["rows-2"] = "<rect width='18' height='18' x='3' y='3' rx='2'/><path d='M3 12h18'/>",
        ["paintbrush"] = "<path d='m14.622 17.897-10.68-2.913'/><path d='M18.376 2.622a1 1 0 1 1 3.002 3.002L17.36 9.643a.5.5 0 0 0 0 .707l.944.944a2.41 2.41 0 0 1 0 3.408l-.944.944a.5.5 0 0 1-.707 0L8.354 7.348a.5.5 0 0 1 0-.707l.944-.944a2.41 2.41 0 0 1 3.408 0l.944.944a.5.5 0 0 0 .707 0z'/><path d='M9 8c-1.804 2.71-3.97 3.46-6.583 3.948a.507.507 0 0 0-.302.819l7.32 8.883a1 1 0 0 0 1.185.204C12.735 20.405 16 16.792 16 15'/>",
        ["history"] = "<path d='M3 12a9 9 0 1 0 9-9 9.75 9.75 0 0 0-6.74 2.74L3 8'/><path d='M3 3v5h5'/><path d='M12 7v5l4 2'/>",
        ["file-code-2"] = "<path d='M4 12.15V4a2 2 0 0 1 2-2h8a2.4 2.4 0 0 1 1.706.706l3.588 3.588A2.4 2.4 0 0 1 20 8v12a2 2 0 0 1-2 2h-3.35'/><path d='M14 2v5a1 1 0 0 0 1 1h5'/><path d='m5 16-3 3 3 3'/><path d='m9 22 3-3-3-3'/>",
        ["x"] = "<path d='M18 6 6 18'/><path d='m6 6 12 12'/>",
        ["bold"] = "<path d='M6 12h9a4 4 0 010 8H7a1 1 0 01-1-1V5a1 1 0 011-1h7a4 4 0 010 8'/>",
        ["align-left"] = "<path d='M21 5H3'/><path d='M15 12H3'/><path d='M17 19H3'/>",
        ["align-center"] = "<path d='M21 5H3'/><path d='M17 12H7'/><path d='M19 19H5'/>",
        ["align-right"] = "<path d='M21 5H3'/><path d='M21 12H9'/><path d='M21 19H7'/>",
        ["stretch-horizontal"] = "<rect width='20' height='6' x='2' y='4' rx='2'/><rect width='20' height='6' x='2' y='14' rx='2'/>",
        ["move-horizontal"] = "<path d='m18 8 4 4-4 4'/><path d='M2 12h20'/><path d='m6 8-4 4 4 4'/>",
        ["eraser"] = "<path d='M21 21H8a2 2 0 0 1-1.42-.587l-3.994-3.999a2 2 0 0 1 0-2.828l10-10a2 2 0 0 1 2.829 0l5.999 6a2 2 0 0 1 0 2.828L12.834 21'/><path d='m5.082 11.09 8.828 8.828'/>",
        ["ellipsis"] = "<circle cx='12' cy='12' r='1'/><circle cx='19' cy='12' r='1'/><circle cx='5' cy='12' r='1'/>",
        ["palette"] = "<path d='M12 22a1 1 0 0 1 0-20 10 9 0 0 1 10 9 5 5 0 0 1-5 5h-2.25a1.75 1.75 0 0 0-1.4 2.8l.3.4a1.75 1.75 0 0 1-1.4 2.8z'/><circle cx='13.5' cy='6.5' r='.5' fill='currentColor'/><circle cx='17.5' cy='10.5' r='.5' fill='currentColor'/><circle cx='6.5' cy='12.5' r='.5' fill='currentColor'/><circle cx='8.5' cy='7.5' r='.5' fill='currentColor'/>",
        ["sparkles"] = "<path d='M11.017 2.814a1 1 0 0 1 1.966 0l1.051 5.558a2 2 0 0 0 1.594 1.594l5.558 1.051a1 1 0 0 1 0 1.966l-5.558 1.051a2 2 0 0 0-1.594 1.594l-1.051 5.558a1 1 0 0 1-1.966 0l-1.051-5.558a2 2 0 0 0-1.594-1.594l-5.558-1.051a1 1 0 0 1 0-1.966l5.558-1.051a2 2 0 0 0 1.594-1.594z'/><path d='M20 2v4'/><path d='M22 4h-4'/><circle cx='4' cy='20' r='2'/>",
        ["search-check"] = "<path d='m8 11 2 2 4-4'/><circle cx='11' cy='11' r='8'/><path d='m21 21-4.3-4.3'/>",
        ["settings-2"] = "<path d='M20 7h-9'/><path d='M14 17H5'/><circle cx='17' cy='17' r='3'/><circle cx='7' cy='7' r='3'/>",
        ["search"] = "<path d='m21 21-4.34-4.34'/><circle cx='11' cy='11' r='8'/>",
        ["focus"] = "<circle cx='12' cy='12' r='3'/><path d='M3 7V5a2 2 0 0 1 2-2h2'/><path d='M17 3h2a2 2 0 0 1 2 2v2'/><path d='M21 17v2a2 2 0 0 1-2 2h-2'/><path d='M7 21H5a2 2 0 0 1-2-2v-2'/>",
        ["maximize"] = "<path d='M8 3H5a2 2 0 0 0-2 2v3'/><path d='M21 8V5a2 2 0 0 0-2-2h-3'/><path d='M3 16v3a2 2 0 0 0 2 2h3'/><path d='M16 21h3a2 2 0 0 0 2-2v-3'/>",
        ["minimize"] = "<path d='M8 3v3a2 2 0 0 1-2 2H3'/><path d='M21 8h-3a2 2 0 0 1-2-2V3'/><path d='M3 16h3a2 2 0 0 1 2 2v3'/><path d='M16 21v-3a2 2 0 0 1 2-2h3'/>",
        ["square-dashed"] = "<path d='M5 3a2 2 0 0 0-2 2'/><path d='M19 3a2 2 0 0 1 2 2'/><path d='M21 19a2 2 0 0 1-2 2'/><path d='M5 21a2 2 0 0 1-2-2'/><path d='M9 3h1'/><path d='M9 21h1'/><path d='M14 3h1'/><path d='M14 21h1'/><path d='M3 9v1'/><path d='M21 9v1'/><path d='M3 14v1'/><path d='M21 14v1'/>",
        // Studio design v1: the Writer / Designer switch, the Insert group and the structure tree's part icons.
        ["pencil"] = "<path d='M21.174 6.812a1 1 0 0 0-3.986-3.987L3.842 16.174a2 2 0 0 0-.5.83l-1.321 4.352a.5.5 0 0 0 .623.622l4.353-1.32a2 2 0 0 0 .83-.497z'/><path d='m15 5 4 4'/>",
        ["megaphone"] = "<path d='m3 11 18-5v12L3 14v-3z'/><path d='M11.6 16.8a3 3 0 1 1-5.8-1.6'/>",
        ["square-plus"] = "<rect width='18' height='18' x='3' y='3' rx='2'/><path d='M8 12h8'/><path d='M12 8v8'/>",
        ["quote"] = "<path d='M16 3a2 2 0 0 0-2 2v6a2 2 0 0 0 2 2 1 1 0 0 1 1 1v1a2 2 0 0 1-2 2 1 1 0 0 0-1 1v2a1 1 0 0 0 1 1 6 6 0 0 0 6-6V5a2 2 0 0 0-2-2z'/><path d='M5 3a2 2 0 0 0-2 2v6a2 2 0 0 0 2 2 1 1 0 0 1 1 1v1a2 2 0 0 1-2 2 1 1 0 0 0-1 1v2a1 1 0 0 0 1 1 6 6 0 0 0 6-6V5a2 2 0 0 0-2-2z'/>",
        ["images"] = "<path d='M18 22H4a2 2 0 0 1-2-2V6'/><path d='m22 13-1.296-1.296a2.41 2.41 0 0 0-3.408 0L11 18'/><circle cx='12' cy='8' r='2'/><rect width='16' height='16' x='6' y='2' rx='2'/>",
        ["message-square"] = "<path d='M21 15a2 2 0 0 1-2 2H7l-4 4V5a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2z'/>",
        ["text"] = "<path d='M17 6.1H3'/><path d='M21 12.1H3'/><path d='M15.1 18H3'/>",
        ["columns-2"] = "<rect width='18' height='18' x='3' y='3' rx='2'/><path d='M12 3v18'/>",
        ["panel-right"] = "<rect width='18' height='18' x='3' y='3' rx='2'/><path d='M15 3v18'/>",
    };

    private static readonly IconCache Shared = new();

    /// <summary>
    /// Registers the studio's extra icons with MudTail (once) and fetches the markup of those and of <paramref name="names"/>
    /// (a pane's icon, from any module) so <see cref="Svg"/> can draw them. Safe to call again; only new names cost a call.
    /// Without MudTail nothing is fetched and <see cref="Svg"/> answers "".
    /// </summary>
    public static Task EnsureAsync(MudTailRuntime mudTail, IEnumerable<string?>? names = null) => Shared.EnsureAsync(mudTail, names);

    /// <summary>
    /// The markup of an icon at <paramref name="size"/> px: MudTail's, or <see cref="Default"/>'s when the name is empty or
    /// unknown. "" only before <see cref="EnsureAsync"/> has run (or without MudTail).
    /// </summary>
    public static string Svg(string? name, int size = 16) => Shared.Svg(name, size);

    /// <summary>The alignment icon for a start, center or end alignment: the start side is the right in right-to-left text.</summary>
    public static string Align(string value, bool rtl) => value switch
    {
        "center" => "align-center",
        "end" => rtl ? "align-left" : "align-right",
        _ => rtl ? "align-right" : "align-left",
    };

    /// <summary>True when the culture reads right to left (the studio's default is Arabic).</summary>
    public static bool Rtl => System.Globalization.CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft;

    /// <summary>Test seam: puts in the given markup (name -> svg at 24 px).</summary>
    internal static void Reset(IDictionary<string, string>? svgs = null) => Shared.Reset(svgs);

    internal static IReadOnlyDictionary<string, string> ExtraMarkup => Extras;
}

/// <summary>What was fetched from MudTail: the markup by name, the names it does not know, and whether the extras were registered.</summary>
internal sealed class IconCache
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, string> _svgs = new(StringComparer.Ordinal); // name -> markup at 24 px
    private readonly HashSet<string> _unknown = new(StringComparer.Ordinal);
    private bool _registered;

    public async Task EnsureAsync(MudTailRuntime mudTail, IEnumerable<string?>? names)
    {
        if (await mudTail.GetAsync() is not { } runtime) return;
        await _gate.WaitAsync();
        try
        {
            if (!_registered)
            {
                var missing = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var (name, markup) in LucideIcons.ExtraMarkup)
                    if (!await runtime.InvokeAsync<bool>("hasIcon", name)) missing[name] = markup;
                if (missing.Count > 0) await runtime.InvokeVoidAsync("registerIcons", missing);
                _registered = true;
            }

            foreach (var name in LucideIcons.ExtraMarkup.Keys.Concat(names ?? []).Append(LucideIcons.Default))
            {
                if (string.IsNullOrEmpty(name) || Known(name)) continue;
                if (await runtime.InvokeAsync<bool>("hasIcon", name)) { var svg = await runtime.InvokeAsync<string>("getIconSvg", name, 24); lock (_svgs) _svgs[name] = svg; }
                else lock (_svgs) _unknown.Add(name);
            }
        }
        finally { _gate.Release(); }
    }

    private bool Known(string name) { lock (_svgs) return _svgs.ContainsKey(name) || _unknown.Contains(name); }

    public string Svg(string? name, int size)
    {
        string? svg;
        lock (_svgs)
            if (name is null || !_svgs.TryGetValue(name, out svg)) _svgs.TryGetValue(LucideIcons.Default, out svg);
        return svg is null ? "" : svg.Replace("width=\"24\" height=\"24\"", $"width=\"{size}\" height=\"{size}\"", StringComparison.Ordinal);
    }

    public void Reset(IDictionary<string, string>? svgs)
    {
        lock (_svgs) { _svgs.Clear(); _unknown.Clear(); _registered = false; if (svgs is not null) foreach (var (k, v) in svgs) _svgs[k] = v; }
    }

}
