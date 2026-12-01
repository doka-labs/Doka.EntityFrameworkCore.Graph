namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
// WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
// keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
// offers only DisposeAsync.
/// <summary>Captures finite inputs before graph effects without keeping the whole source in RAM.</summary>
internal abstract class GraphRelationalMutationInputStage : IAsyncDisposable
{
    /// <inheritdoc />
    public abstract ValueTask DisposeAsync();

    /// <summary>Moves captured cells into private native storage, optionally sealing their complete input.</summary>
    internal abstract Task ForceDatabaseAsync(
        CancellationToken cancellationToken,
        bool seal = true
    );

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    /// <summary>Appends one snapshotted input using each cell's actual mapped native transport.</summary>
    internal abstract Task AppendAsync(
        object?[] values,
        CancellationToken cancellationToken
    );

    /// <summary>Copies a qualified complete EF scalar relation through native INSERT SELECT.</summary>
    internal abstract ValueTask<long> FillQueryAsync(
        IQueryable projected,
        CancellationToken cancellationToken
    );

    /// <summary>Streams bounded closed-reader input batches in insertion-ordinal order.</summary>
    internal abstract IAsyncEnumerable<GraphRelationalMutationInputRow> ReadAsync(
        CancellationToken cancellationToken
    );

    /// <summary>Tests an exact captured physical locator through the stage's copied native equality domains.</summary>
    internal abstract ValueTask<bool> ContainsPhysicalAsync(
        GraphModelDescriptor definition,
        GraphRelationalMutationRow point,
        IReadOnlyList<(int ColumnOrdinal, IProperty Property)> locator,
        CancellationToken cancellationToken
    );

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    /// <summary>Appends one native physical identity while leaving capture open.</summary>
    internal virtual ValueTask<bool> AppendUniquePhysicalAsync(
        GraphModelDescriptor definition,
        GraphRelationalMutationRow point,
        IReadOnlyList<(int ColumnOrdinal, IProperty Property)> locator,
        object?[] values,
        CancellationToken cancellationToken
    ) => throw new GraphQueryException(
        GraphQueryFailureReason.UnsupportedCombination,
        "This input stage cannot retain unique native physical identities while capture remains open.");

    /// <summary>Finds an identity's zero-based ordinal using its native physical key domain.</summary>
    internal virtual ValueTask<long?> FindPhysicalOrdinalAsync(
        GraphModelDescriptor definition,
        GraphRelationalMutationRow point,
        IReadOnlyList<(int ColumnOrdinal, IProperty Property)> locator,
        CancellationToken cancellationToken
    ) => throw new GraphQueryException(
        GraphQueryFailureReason.UnsupportedCombination,
        "This input stage cannot attribute a captured native physical identity to its insertion ordinal.");

    /// <summary>Marks a captured physical original as handled without depending on a surviving LIVE row.</summary>
    internal abstract Task MarkPhysicalHandledAsync(
        GraphModelDescriptor definition,
        GraphRelationalMutationRow point,
        IReadOnlyList<(int ColumnOrdinal, IProperty Property)> locator,
        int handledColumn,
        CancellationToken cancellationToken
    );

    /// <summary>Publishes the actual typed native ordinal/correlation relation without materializing input.</summary>
    internal abstract ValueTask<IQueryable<GraphBulkCorrelationRow<TCorrelation>>> CorrelationsAsync<TCorrelation>(
        int columnOrdinal,
        CancellationToken cancellationToken
    )
        where TCorrelation : notnull;
}
