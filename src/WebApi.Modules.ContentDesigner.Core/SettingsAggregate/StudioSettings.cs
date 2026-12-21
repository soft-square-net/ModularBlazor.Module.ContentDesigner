namespace soft.square.net.WebApi.Modules.ContentDesigner.Core.SettingsAggregate;

/// <summary>What the tenant's «الاستوديو الجديد» setting may say (new studio layout plan, S1).</summary>
public static class NewStudioModes
{
    /// <summary>The new studio is not offered: the lists open the classic one.</summary>
    public const string Off = "off";

    /// <summary>The new studio is offered and opens for everyone who has not chosen the classic one.</summary>
    public const string On = "on";

    /// <summary>The new studio is offered, and is the default only for users who have not used the classic studio yet.</summary>
    public const string NewUsers = "new-users";

    public static readonly IReadOnlyList<string> All = [Off, On, NewUsers];

    public static bool IsValid(string? mode) => mode is Off or On or NewUsers;
}

/// <summary>
/// The tenant's studio setting: one row per tenant. A tenant without a row is an existing tenant from before the setting
/// existed, and has it <see cref="NewStudioModes.Off"/>; a tenant created after gets a row with
/// <see cref="NewStudioModes.On"/> (decision 2 of the new studio layout plan).
/// </summary>
public sealed class StudioSettings : AggregateRoot<int>, ITenantOwned
{
    private StudioSettings() { } // EF Core

    public string TenantId { get; set; } = "";

    public string NewStudio { get; private set; } = NewStudioModes.Off;

    /// <summary>
    /// Whether published pages draw their blocks through the DynamicFields displays kept with each design
    /// (<c>PostDesign.PublishedDisplays</c>), as the studio's canvas does; off: ContentDesigner's block renderers. Off for
    /// every tenant until it is switched on (views on published pages, phase 3).
    /// </summary>
    public bool DrawDisplays { get; private set; }

    public string UpdatedBy { get; private set; } = "";

    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>What a tenant without a row has.</summary>
    public const string DefaultMode = NewStudioModes.Off;

    public static StudioSettings Create(string newStudio, string by, DateTimeOffset now)
    {
        var settings = new StudioSettings();
        settings.Set(newStudio, by, now);
        return settings;
    }

    public void Set(string newStudio, string by, DateTimeOffset now)
    {
        if (!NewStudioModes.IsValid(newStudio)) throw new DomainException(Texts.T("The new studio setting is off, on or new-users."));
        if (string.IsNullOrWhiteSpace(by)) throw new DomainException(Texts.T("A setting needs the user who changed it."));
        NewStudio = newStudio;
        UpdatedBy = by;
        UpdatedAt = now;
    }

    public void SetDrawDisplays(bool draw, string by, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(by)) throw new DomainException(Texts.T("A setting needs the user who changed it."));
        DrawDisplays = draw;
        UpdatedBy = by;
        UpdatedAt = now;
    }
}
