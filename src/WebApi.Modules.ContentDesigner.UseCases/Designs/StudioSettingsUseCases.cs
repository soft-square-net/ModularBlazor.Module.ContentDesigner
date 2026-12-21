using soft.square.net.WebApi.Modules.ContentDesigner.Core.SettingsAggregate;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;

/// <summary>
/// The tenant's studio setting: <c>newStudio</c> is <c>off</c>, <c>on</c> or <c>new-users</c> (<see cref="NewStudioModes"/>).
/// A tenant that never set it has <c>off</c>, unless it was created after the setting existed (then <c>on</c>).
/// <c>drawDisplays</c>: published pages draw their blocks through the DynamicFields displays kept with each design
/// (<see cref="StudioSettings.DrawDisplays"/>); off by default.
/// </summary>
public sealed record StudioSettingsDto(string NewStudio, bool DrawDisplays)
{
    public static StudioSettingsDto From(StudioSettings? settings) =>
        new(settings?.NewStudio ?? StudioSettings.DefaultMode, settings?.DrawDisplays ?? false);
}

/// <summary>GET /studio-settings: what the lists and the studio ask to choose between the classic and the new studio.</summary>
public sealed record GetStudioSettingsQuery : IQuery<Result<StudioSettingsDto>>;

public sealed class GetStudioSettingsHandler(IReadRepository<StudioSettings> settings) : IQueryHandler<GetStudioSettingsQuery, Result<StudioSettingsDto>>
{
    public async ValueTask<Result<StudioSettingsDto>> Handle(GetStudioSettingsQuery query, CancellationToken ct) =>
        StudioSettingsDto.From(await settings.FirstOrDefaultAsync(new StudioSettingsSpec(), ct));
}

/// <summary>
/// PUT /studio-settings: change the tenant's «الاستوديو الجديد» setting, or whether its published pages draw blocks
/// through displays (needs <c>contentdesigner.layouts.manage</c>). What is not sent (null) stays as it is.
/// </summary>
public sealed record SetStudioSettingsCommand(string? NewStudio, bool? DrawDisplays = null) : ICommand<Result<StudioSettingsDto>>;

public sealed class SetStudioSettingsHandler(IRepository<StudioSettings> settings, IAccessScopes access, DesignRights rights, TimeProvider clock)
    : ICommandHandler<SetStudioSettingsCommand, Result<StudioSettingsDto>>
{
    public async ValueTask<Result<StudioSettingsDto>> Handle(SetStudioSettingsCommand command, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me) return Result<StudioSettingsDto>.Unauthorized(Texts.T("Sign in first."));
        if (await rights.RequireHeldAsync(ContentDesignerPermissions.LayoutsManage, null, ct) is { IsSuccess: false } refused) return refused.As<StudioSettingsDto>();
        if (command.NewStudio is null ? command.DrawDisplays is null : !NewStudioModes.IsValid(command.NewStudio))
            return Result<StudioSettingsDto>.Invalid(new ValidationError(nameof(command.NewStudio), Texts.T("The new studio setting is off, on or new-users.")));
        var row = await settings.FirstOrDefaultAsync(new StudioSettingsSpec(), ct);
        var added = row is null;
        row ??= StudioSettings.Create(command.NewStudio ?? StudioSettings.DefaultMode, me, clock.GetUtcNow());
        if (command.NewStudio is { } mode) row.Set(mode, me, clock.GetUtcNow());
        if (command.DrawDisplays is { } draw) row.SetDrawDisplays(draw, me, clock.GetUtcNow());
        if (added) await settings.AddAsync(row, ct);
        else await settings.UpdateAsync(row, ct);
        return StudioSettingsDto.From(row);
    }
}

/// <summary>The tenant's one settings row (the tenant filter picks the tenant).</summary>
public sealed class StudioSettingsSpec : Specification<StudioSettings>
{
    public StudioSettingsSpec() => Query.Take(1);
}
