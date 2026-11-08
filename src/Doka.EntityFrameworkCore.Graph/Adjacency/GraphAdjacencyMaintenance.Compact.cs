namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains allocator correlation separately from a recoverable provider conflict.</summary>
internal readonly record struct GraphAdjacencyCompactAllocation(
    ulong? Expected,
    Exception? Conflict
);

/// <summary>Performs full native witness correlation and preserves native cleanup/failure precedence.</summary>
internal interface IGraphAdjacencyCompactRows
{
    ValueTask<ulong?> ReadAsync(
        Exception? conflict,
        CancellationToken cancellationToken
    );

    ValueTask<GraphAdjacencyCompactAllocation> AllocateAsync(
        CancellationToken cancellationToken
    );

    Exception Failure(
        string message
    );
}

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
