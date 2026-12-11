using System.Globalization;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>How the History panel words a design's revisions and their changes, in the UI's language.</summary>
public static class HistoryText
{
    /// <summary>What made a revision.</summary>
    public static string Kind(string kind) => kind switch
    {
        "created" => L["Made"],
        "saved" => L["Saved"],
        "template" => L["Template applied"],
        "published" => L["Published"],
        "restored" => L["Restored"],
        "imported" => L["Imported from a file"],
        "forked" => L["Copied to its own design"],
        "linked" => L["Linked"],
        "resynced" => L["Re-synced"],
        _ => kind
    };

    /// <summary>A view of the diff by its key (mobile, tablet, desktop, amp).</summary>
    public static string View(string key) =>
        key.Length == 0 ? key : Views.Label(char.ToUpperInvariant(key[0]) + key[1..].ToLowerInvariant());

    /// <summary>"Revision 3 · Saved"; with the restored one for a restore.</summary>
    public static string Revision(DesignRevisionDto revision) => revision.RestoredFrom is { } from
        ? L["Revision {0} · restored from {1}", revision.Number, from]
        : L["Revision {0} · {1}", revision.Number, Kind(revision.Kind)];

    /// <summary>One side of a diff: a revision, the draft or the published design.</summary>
    public static string Side(DesignSideDto side) => side.Source switch
    {
        "draft" => L["the draft"],
        "published" => L["the published design"],
        _ => L["revision {0}", side.Revision ?? 0]
    };

    /// <summary>The format line of a diff: the format before and after (null: the post's own arrangement).</summary>
    public static string Format(string? before, string? after) =>
        L["Format: {0} → {1}", before ?? L["the arrangement"], after ?? L["the arrangement"]];

    /// <summary>One change as a sentence: what, then what happened.</summary>
    public static string Describe(StudioSession? session, DesignChange change)
    {
        var what = Subject(session, change);
        return change.Op switch
        {
            "added" => L["{0} added", what] + At(null, change.To),
            "removed" => L["{0} removed", what],
            "moved" => L["{0} moved", what] + At(change.From, change.To),
            "hidden" => L["{0} hidden", what],
            "shown" => L["{0} shown again", what],
            "changed" => Changed(what, change),
            _ => $"{what}: {change.Op}"
        };
    }

    private static string Changed(string what, DesignChange change) => change.Property switch
    {
        "span" => L["{0}: span {1} → {2}", what, change.Before ?? L["auto"], change.After ?? L["auto"]],
        "display" => L["{0}: display {1} → {2}", what, change.Before ?? L["default"], change.After ?? L["default"]],
        "blockTemplate" => L["{0}: block template {1} → {2}", what, change.Before ?? L["none"], change.After ?? L["none"]],
        "kind" => L["{0}: {1} → {2}", what, Region(change.Before), Region(change.After)],
        "inherits" => L["The view: inherits {0} → {1}", Inherits(change.Before), Inherits(change.After)],
        "tokens" => L["{0}: style {1}", what, string.Join(", ", (change.Tokens ?? []).Select(Token))],
        _ => $"{what}: {change.Property}"
    };

    /// <summary>"width: wide → full"; an added token has no before, a removed one no after.</summary>
    public static string Token(TokenChange token) =>
        $"{StudioText.Token(token.Token)}: {token.Before ?? L["unset"]} → {token.After ?? L["unset"]}";

    private static string Inherits(string? view) => view is null ? L["its own design"] : View(view);

    private static string Region(string? kind) =>
        kind is null ? "" : StudioText.RegionKind(char.ToUpperInvariant(kind[0]) + kind[1..]);

    private static string Subject(StudioSession? session, DesignChange change) => change.Target switch
    {
        "region" => L["Region {0}", change.Id],
        "node" => L["{0}, node {1}", Part(session, change.Id), change.Node ?? ""],
        "view" => L["The view"],
        _ => Part(session, change.Id)
    };

    private static string Part(StudioSession? session, string part) => session is null ? part : StudioText.Title(session, part);

    /// <summary>" (from “main”, place 2 to “side”, place 1)": places count from 1 for people.</summary>
    private static string At(DesignPosition? from, DesignPosition? to)
    {
        if (to is null) return "";
        return from is null
            ? " " + L["(in {0})", Place(to)]
            : " " + L["(from {0} to {1})", Place(from), Place(to)];
    }

    private static string Place(DesignPosition place) => place.Parent is null
        ? L["the top, place {0}", (place.Index + 1).ToString(CultureInfo.CurrentCulture)]
        : L["{0}, place {1}", place.Parent, (place.Index + 1).ToString(CultureInfo.CurrentCulture)];
}
