namespace Doka.EntityFrameworkCore.Graph;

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
