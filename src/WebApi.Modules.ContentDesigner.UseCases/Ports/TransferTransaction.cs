namespace soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

/// <summary>
/// One database transaction around several saves: an import adds block templates (for their ids) and then the design or
/// template that names them, and keeps all of it or none. <paramref name="work"/> reads what it changes itself: it may be
/// run again when the database asks for a retry.
/// </summary>
public interface ITransferTransaction
{
    Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken ct);
}
