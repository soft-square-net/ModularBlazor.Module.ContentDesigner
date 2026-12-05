using Microsoft.Extensions.Logging;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Behaviors;

/// <summary>
/// After a command that changed a post's design (<see cref="IChangesDesign"/>) succeeds, drops the revisions the settings
/// no longer keep (<see cref="DesignRevisionRetention"/>). The change is saved by then: a failed pruning is logged and
/// tried again after the next change, never answered.
/// </summary>
public sealed class DesignRevisionRetentionBehavior<TMessage, TResponse>(DesignRevisionRetention retention, ILoggerFactory loggers)
    : IPipelineBehavior<TMessage, TResponse>
    where TMessage : notnull, IMessage
{
    public async ValueTask<TResponse> Handle(TMessage message, MessageHandlerDelegate<TMessage, TResponse> next, CancellationToken cancellationToken)
    {
        var response = await next(message, cancellationToken);
        if (message is IChangesDesign && response is Result<PostDesignDto> { IsSuccess: true, Value: { } design })
        {
            try { await retention.PruneAsync(design.Id, cancellationToken); }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                loggers.CreateLogger("soft.square.net.WebApi.Modules.ContentDesigner.UseCases")
                    .LogWarning(e, "Could not drop the old revisions of the design of post {PostId}", design.PostId);
            }
        }
        return response;
    }
}
