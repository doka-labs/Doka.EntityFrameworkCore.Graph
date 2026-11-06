namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Owns a bounded projected-role result independently of the protected physical row snapshot.</summary>
internal sealed class GraphTemporalRoleValues : IDisposable
{
    private readonly GraphExecutionScope _execution;
    private readonly long _retained;
    private bool _disposed;
    private object?[] _values;

    private GraphTemporalRoleValues(
        GraphExecutionScope execution,
        object?[] values,
        long retained
    )
    {
        _execution = execution;
        _values = values;
        _retained = retained;
    }

    internal object?[] Values => !_disposed
        ? _values
        : throw new ObjectDisposedException(nameof(GraphTemporalRoleValues));

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Array.Clear(_values);
        _values = [];
        _execution.Release(_retained);
    }

    internal static async ValueTask<GraphTemporalRoleValues> ReadAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow row,
        IReadOnlyList<GraphRoleDescriptor> roles,
        CancellationToken token
    )
    {
        var retained = checked(roles.Count + 1L);
        store.Execution.Retain(retained);

        try
        {
            var values = await store
                .ProjectAsync(row, roles, token)
                .ConfigureAwait(false);

            if (values.Length != roles.Count)
            {
                throw GraphRelationalMutationRows.Invariant("A selected native role projection changed its shape.");
            }

            return new GraphTemporalRoleValues(store.Execution, values, retained);
        }
        catch
        {
            store.Execution.Release(retained);

            throw;
        }
    }
}
