using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.Web.Designs;

/// <summary>GET /kinds: the post kinds (DynamicFields' published root post fields) with their URL prefixes.</summary>
public sealed class Kinds : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapGet("/kinds", HandleAsync)
            .RequirePermission(ContentDesignerPermissions.Read)
            .WithName("ContentDesigner_ListPostKinds")
            .WithSummary("The post kinds a template or design can be for: DynamicFields' root post fields, with their URL prefixes.");

    private static async Task<Results<Ok<IReadOnlyList<PostKindInfo>>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new ListPostKindsQuery(), ct)).ToOkResult();
}

/// <summary>GET /units: the Organization units' names, for the studio's unit filters.</summary>
public sealed class Units : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapGet("/units", HandleAsync)
            .RequirePermission(ContentDesignerPermissions.Read)
            .WithName("ContentDesigner_ListUnits")
            .WithSummary("The Organization units' names, for filters; empty when Organization is not there or does not answer the caller.");

    private static async Task<Results<Ok<IReadOnlyList<UnitName>>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new ListUnitNamesQuery(), ct)).ToOkResult();
}

/// <summary>GET /posts/{postId}/rights: what the caller may do with the post's design now.</summary>
public sealed class Rights : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapGet("/posts/{postId:int}/rights", HandleAsync)
            .RequirePermission(ContentDesignerPermissions.Read)
            .WithName("ContentDesigner_GetPostRights")
            .WithSummary("What the caller may do with the post's design now: arrange and publish on its unit, press or categories (a shift's rights come and go).");

    private static async Task<Results<Ok<PostRightsDto>, ProblemHttpResult>> HandleAsync(int postId, ISender sender, CancellationToken ct) =>
        (await sender.Send(new GetPostRightsQuery(postId), ct)).ToOkResult();
}

/// <summary>GET /studio-settings: the tenant's «الاستوديو الجديد» setting (off, on, new-users).</summary>
public sealed class GetStudioSettings : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapGet("/studio-settings", HandleAsync)
            .RequirePermission(ContentDesignerPermissions.Read)
            .WithName("ContentDesigner_GetStudioSettings")
            .WithSummary("The tenant's new studio setting: off (the classic studio only), on (the new studio for everyone who has not chosen the classic one) or new-users (the default for users who have not used the classic studio yet). drawDisplays: published pages draw their blocks through the DynamicFields displays kept with each design (off by default).");

    private static async Task<Results<Ok<StudioSettingsDto>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new GetStudioSettingsQuery(), ct)).ToOkResult();
}

/// <summary>PUT /studio-settings: change the setting (needs contentdesigner.layouts.manage).</summary>
public sealed class SetStudioSettings : IEndpoint
{
    public sealed record SettingsRequest(string? NewStudio = null, bool? DrawDisplays = null);

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapPut("/studio-settings", HandleAsync)
            .RequirePermission(ContentDesignerPermissions.LayoutsManage, PlatformPermissions.GrantsManage)
            .WithName("ContentDesigner_SetStudioSettings")
            .WithSummary("Set the tenant's new studio setting (newStudio: off, on or new-users) or whether published pages draw their blocks through DynamicFields displays (drawDisplays); what is not sent stays as it is. Needs contentdesigner.layouts.manage.");

    private static async Task<Results<Ok<StudioSettingsDto>, ProblemHttpResult>> HandleAsync(SettingsRequest request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new SetStudioSettingsCommand(request.NewStudio, request.DrawDisplays), ct)).ToOkResult();
}

/// <summary>GET /studio-layouts: the tenant's default layouts, one per workspace that has one (new studio layout plan, S5).</summary>
public sealed class ListStudioLayoutDefaults : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapGet("/studio-layouts", HandleAsync)
            .RequirePermission(ContentDesignerPermissions.Read)
            .WithName("ContentDesigner_ListStudioLayoutDefaults")
            .WithSummary("The tenant's default studio layout for each workspace (writer, editor, designer, admin) that has one: the layout to start from and the panes the tenant does not offer. A user's own saved layout wins over it.");

    private static async Task<Results<Ok<IReadOnlyList<StudioLayoutDefaultDto>>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new ListStudioLayoutDefaultsQuery(), ct)).ToOkResult();
}

/// <summary>PUT /studio-layouts/{workspace}: set a workspace's default (needs contentdesigner.layouts.manage).</summary>
public sealed class SetStudioLayoutDefault : IEndpoint
{
    public sealed record LayoutDefaultRequest(string? Layout, IReadOnlyList<string>? Hidden);

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapPut("/studio-layouts/{workspace}", HandleAsync)
            .RequirePermission(ContentDesignerPermissions.LayoutsManage, PlatformPermissions.GrantsManage)
            .WithName("ContentDesigner_SetStudioLayoutDefault")
            .WithSummary("Set the tenant's default layout for a workspace: a dock layout (JSON text, optional) and the panes not offered. At most 16 KiB. Needs contentdesigner.layouts.manage.");

    private static async Task<Results<Ok<StudioLayoutDefaultDto>, ProblemHttpResult>> HandleAsync(string workspace, LayoutDefaultRequest request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new SetStudioLayoutDefaultCommand(workspace, request.Layout, request.Hidden), ct)).ToOkResult();
}

/// <summary>DELETE /studio-layouts/{workspace}: back to the built-in layout (needs contentdesigner.layouts.manage).</summary>
public sealed class RestoreStudioLayoutDefault : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapDelete("/studio-layouts/{workspace}", HandleAsync)
            .RequirePermission(ContentDesignerPermissions.LayoutsManage, PlatformPermissions.GrantsManage)
            .WithName("ContentDesigner_RestoreStudioLayoutDefault")
            .WithSummary("Remove the tenant's default for a workspace, so the studio starts from the built-in layout. Needs contentdesigner.layouts.manage.");

    private static async Task<Results<NoContent, ProblemHttpResult>> HandleAsync(string workspace, ISender sender, CancellationToken ct) =>
        (await sender.Send(new RestoreStudioLayoutDefaultCommand(workspace), ct)).ToNoContentResult();
}
