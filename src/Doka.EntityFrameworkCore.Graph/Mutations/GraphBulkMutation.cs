namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Describes an atomic finite source without executing or enumerating it.</summary>
/// <typeparam name="TReceipt">The operation's exact receipt.</typeparam>
[PublicAPI]
public class GraphBulkMutation<TReceipt>
{
    private readonly Func<CancellationToken, Task<TReceipt>> _execute;
    private readonly Func<GraphSupport> _inspect;

    internal GraphBulkMutation(
        Func<CancellationToken, Task<TReceipt>> execute,
        Func<GraphSupport> inspect
    )
    {
        _execute = execute;
        _inspect = inspect;
    }

    /// <summary>Executes the finite source once within the original Host work unit.</summary>
    /// <param name="cancellationToken">The original Host cancellation signal.</param>
    /// <returns>The exact operation receipt after complete source disposal and mutation validation.</returns>
    public Task<TReceipt> ExecuteAsync(
        CancellationToken cancellationToken
    ) => _execute(cancellationToken);

    /// <summary>Inspects the source/provider combination without enumerating input.</summary>
    /// <returns>The complete metadata qualification.</returns>
    public GraphSupport InspectSupport() => _inspect();
}
