namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>
/// The stylesheet that shows the layout read only on the Writer's canvas (Studio layout plan, S4): every region and ad slot is
/// outlined and carries a small badge with the reason ("locked by the designer"). Nothing is hidden, and the content inside stays
/// as editable as the writer's own rights make it. The badge is drawn by CSS from the reason given, so the page markup is
/// the same as the designer's.
/// </summary>
public static class WriterLock
{
    /// <summary>The selectors of what is locked: the regions (sections, rows, columns) and the ad slots.</summary>
    public const string Regions = ".cd-canvas [data-block-id^=\"region:\"]";
    public const string AdSlots = ".cd-canvas [data-ad-slot], .cd-canvas [data-block-type=\"ad\"], .cd-canvas [data-block-type=\"ad-slot\"]";

    public static string Css(string reason)
    {
        var text = ProblemTargets.Escape(reason);
        return $$"""
            {{Regions}}, {{AdSlots}} { position: relative; cursor: default; outline: 1px dashed var(--mud-palette-lines-default, #9e9e9e); outline-offset: -2px; }
            {{Regions}}::after, {{AdSlots.Replace(", ", "::after, ")}}::after { content: "{{text}}"; position: absolute; inset-block-start: 0; inset-inline-end: 0; z-index: 2;
              padding: 0 6px; font-size: 11px; line-height: 18px; pointer-events: none; border-radius: 0 0 0 4px;
              background: var(--mud-palette-background-gray, #eee); color: var(--mud-palette-text-secondary, #555); }
            """;
    }
}
