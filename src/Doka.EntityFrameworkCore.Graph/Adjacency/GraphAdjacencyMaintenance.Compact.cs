namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal static partial class GraphAdjacencyMaintenance
{
    /// <summary>Owns compact existence, allocation permission, positive identifiers and post-read
    /// correlation.</summary>
    internal static async ValueTask<ulong> ResolveCompactAsync<TRows>(
        TRows rows,
        bool allowAllocation,
        CancellationToken cancellationToken
    )
        where TRows : struct, IGraphAdjacencyCompactRows
    {
        var found = await rows
            .ReadAsync(null, cancellationToken)
            .ConfigureAwait(false);

        if (found is { } existing)
        {
            return RequirePositive(rows, existing);
        }

        if (!allowAllocation)
        {
            throw rows.Failure("Validated adjacency coverage is missing its required compact native reference.");
        }

        var allocation = await rows
            .AllocateAsync(cancellationToken)
            .ConfigureAwait(false);

        if (allocation.Expected is { } expected)
        {
            _ = RequirePositive(rows, expected);
        }

        found = await rows
            .ReadAsync(allocation.Conflict, cancellationToken)
            .ConfigureAwait(false);

        if (found is not { } actual)
        {
            throw rows.Failure("A newly allocated compact row is absent at its complete native witness.");
        }

        _ = RequirePositive(rows, actual);

        if (allocation.Expected is { } allocated
            && actual != allocated)
        {
            throw rows.Failure("A generated compact identifier does not identify its actual stored witness.");
        }

        return actual;
    }

    private static ulong RequirePositive<TRows>(
        TRows rows,
        ulong number
    )
        where TRows : struct, IGraphAdjacencyCompactRows => number != 0
        ? number
        : throw rows.Failure("A native compact allocator did not return a positive mapped identifier.");
}
