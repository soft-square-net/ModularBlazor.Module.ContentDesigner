using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.SettingsAggregate;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;

/// <summary>One workspace's tenant default (new studio layout plan, S5): the layout to start from (JSON text) and the panes not offered.</summary>
public sealed record StudioLayoutDefaultDto(string Workspace, string? Layout, IReadOnlyList<string> Hidden, string UpdatedBy, DateTimeOffset UpdatedAt)
{
    public static StudioLayoutDefaultDto From(StudioLayoutDefault row) => new(row.Workspace, row.Layout, row.HiddenPanes, row.UpdatedBy, row.UpdatedAt);

    /// <summary>The same with the saver's name in place of their id when <paramref name="names"/> knows it (it is shown, never used as a key).</summary>
    public static StudioLayoutDefaultDto From(StudioLayoutDefault row, IReadOnlyDictionary<string, string> names) =>
        From(row) with { UpdatedBy = names.TryGetValue(row.UpdatedBy, out var name) && !string.IsNullOrWhiteSpace(name) ? name : row.UpdatedBy };
}

/// <summary>Who saved a layout, by name: Organization's members (best effort; whatever it does not give stays an id).</summary>
internal static class SaverNames
{
    public static async Task<IReadOnlyDictionary<string, string>> ForAsync(IOrganizationApi organization, IEnumerable<string> userIds, CancellationToken ct)
    {
        var wanted = userIds.Where(i => !string.IsNullOrEmpty(i)).ToHashSet(StringComparer.Ordinal);
        var found = new Dictionary<string, string>(StringComparer.Ordinal);
        if (wanted.Count == 0) return found;
        foreach (var unit in await organization.ListUnitsAsync(ct))
        {
            foreach (var member in await organization.MembersAsync(unit.Id, ct))
                if (wanted.Contains(member.UserId)) found.TryAdd(member.UserId, member.DisplayName);
            if (found.Count == wanted.Count) break;
        }
        return found;
    }
}

/// <summary>GET /studio-layouts: the tenant's defaults, one per workspace that has one. Any studio user reads them (the studio starts from them).</summary>
public sealed record ListStudioLayoutDefaultsQuery : IQuery<Result<IReadOnlyList<StudioLayoutDefaultDto>>>;

public sealed class ListStudioLayoutDefaultsHandler(IReadRepository<StudioLayoutDefault> defaults, IOrganizationApi organization)
    : IQueryHandler<ListStudioLayoutDefaultsQuery, Result<IReadOnlyList<StudioLayoutDefaultDto>>>
{
    public async ValueTask<Result<IReadOnlyList<StudioLayoutDefaultDto>>> Handle(ListStudioLayoutDefaultsQuery query, CancellationToken ct)
    {
        var rows = await defaults.ListAsync(ct);
        var names = await SaverNames.ForAsync(organization, rows.Select(r => r.UpdatedBy), ct);
        return Result<IReadOnlyList<StudioLayoutDefaultDto>>.Success([.. rows.OrderBy(r => StudioLayoutWorkspaces.All.ToList().IndexOf(r.Workspace)).Select(r => StudioLayoutDefaultDto.From(r, names))]);
    }
}

/// <summary>PUT /studio-layouts/{workspace}: set the default of one workspace (needs <c>contentdesigner.layouts.manage</c>).</summary>
public sealed record SetStudioLayoutDefaultCommand(string Workspace, string? Layout, IReadOnlyList<string>? Hidden) : ICommand<Result<StudioLayoutDefaultDto>>;

public sealed class SetStudioLayoutDefaultHandler(IRepository<StudioLayoutDefault> defaults, IAccessScopes access, DesignRights rights, TimeProvider clock, IOrganizationApi organization)
    : ICommandHandler<SetStudioLayoutDefaultCommand, Result<StudioLayoutDefaultDto>>
{
    public async ValueTask<Result<StudioLayoutDefaultDto>> Handle(SetStudioLayoutDefaultCommand command, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me) return Result<StudioLayoutDefaultDto>.Unauthorized(Texts.T("Sign in first."));
        if (await rights.RequireHeldAsync(ContentDesignerPermissions.LayoutsManage, null, ct) is { IsSuccess: false } refused) return refused.As<StudioLayoutDefaultDto>();
        if (!StudioLayoutWorkspaces.IsValid(command.Workspace))
            return Result<StudioLayoutDefaultDto>.Invalid(new ValidationError(nameof(command.Workspace), Texts.T("The workspace is writer, editor, designer or admin.")));
        try
        {
            var row = (await defaults.ListAsync(ct)).FirstOrDefault(r => r.Workspace == command.Workspace);
            if (row is null) await defaults.AddAsync(row = StudioLayoutDefault.Create(command.Workspace, command.Layout, command.Hidden, me, clock.GetUtcNow()), ct);
            else
            {
                row.Set(command.Layout, command.Hidden, me, clock.GetUtcNow());
                await defaults.UpdateAsync(row, ct);
            }
            return StudioLayoutDefaultDto.From(row, await SaverNames.ForAsync(organization, [row.UpdatedBy], ct));
        }
        catch (DomainException e)
        {
            return Result<StudioLayoutDefaultDto>.Invalid(new ValidationError(nameof(command.Layout), e.Message));
        }
    }
}

/// <summary>DELETE /studio-layouts/{workspace}: back to the built-in layout for the workspace (needs <c>contentdesigner.layouts.manage</c>). Idempotent.</summary>
public sealed record RestoreStudioLayoutDefaultCommand(string Workspace) : ICommand<Result>;

public sealed class RestoreStudioLayoutDefaultHandler(IRepository<StudioLayoutDefault> defaults, IAccessScopes access, DesignRights rights)
    : ICommandHandler<RestoreStudioLayoutDefaultCommand, Result>
{
    public async ValueTask<Result> Handle(RestoreStudioLayoutDefaultCommand command, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 }) return Result.Unauthorized(Texts.T("Sign in first."));
        if (await rights.RequireHeldAsync(ContentDesignerPermissions.LayoutsManage, null, ct) is { IsSuccess: false } refused) return refused;
        if (!StudioLayoutWorkspaces.IsValid(command.Workspace))
            return Result.Invalid(new ValidationError(nameof(command.Workspace), Texts.T("The workspace is writer, editor, designer or admin.")));
        if ((await defaults.ListAsync(ct)).FirstOrDefault(r => r.Workspace == command.Workspace) is { } row) await defaults.DeleteAsync(row, ct);
        return Result.Success();
    }
}
