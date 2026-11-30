namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Names the complete stored online ownership tuple and its publication coordinates.</summary>
internal enum GraphAdjacencyOnlineCoordinate
{
    /// <summary>Opaque binary ownership token.</summary>
    Token,

    /// <summary>Replacement generation owned by the online operation.</summary>
    Generation,

    /// <summary>Complete active generation preceding the replacement.</summary>
    PreviousGeneration,

    /// <summary>Durably committed online stage.</summary>
    Phase,

    /// <summary>Nonzero commit receipt revision.</summary>
    Revision,

    /// <summary>Currently published generation, independent of online ownership.</summary>
    ActiveGeneration,

    /// <summary>Currently allocated unfinished generation.</summary>
    TargetGeneration,
}

// WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
// exchange them as object.
/// <summary>Reads already decoded native scalars without allocating a callback for tuple interpretation.</summary>
internal interface IGraphAdjacencyOnlineValues
{
    /// <summary>Gets one mapped native scalar in the shared durable tuple.</summary>
    object? Read(
        GraphAdjacencyOnlineCoordinate coordinate
    );
}

/// <summary>Decodes durable ownership once while retaining provider-specific malformed-row handling.</summary>
internal static class GraphAdjacencyOnlineState
{
    /// <summary>Gets the bounded complete projection size used by native receipt readers.</summary>
    internal static int ColumnCount { get; } = Enum.GetValues<GraphAdjacencyOnlineCoordinate>()
        .Length;

    /// <summary>Gets the mapped coordinate name without a per-observation name array.</summary>
    internal static string ColumnName(
        GraphAdjacencyOnlineCoordinate coordinate
    ) => coordinate switch
    {
        // WHY: Persisted names belong to coordinates, independently of the enum's ordinal order.
        GraphAdjacencyOnlineCoordinate.Token => "OnlineToken",
        GraphAdjacencyOnlineCoordinate.Generation => "OnlineGeneration",
        GraphAdjacencyOnlineCoordinate.PreviousGeneration => "OnlinePreviousGeneration",
        GraphAdjacencyOnlineCoordinate.Phase => "OnlinePhase",
        GraphAdjacencyOnlineCoordinate.Revision => "OnlineRevision",
        GraphAdjacencyOnlineCoordinate.ActiveGeneration => "ActiveGeneration",
        GraphAdjacencyOnlineCoordinate.TargetGeneration => "TargetGeneration",
        _ => throw new ArgumentOutOfRangeException(nameof(coordinate)),
    };

    /// <summary>Reports an absent lifetime separately from a malformed or unobservable owned operation.</summary>
    internal static GraphOnlineRebuildObservation NoOperation(
        GraphOnlineRebuildOperation? operation
    ) => operation is null
        ? new GraphOnlineRebuildObservation(
            true,
            0,
            0,
            GraphOnlineRebuildStage.Cleaned,
            null,
            null)
        : default;

    /// <summary>Accepts only all-null uninitialized ownership or a completely typed nonzero durable tuple.</summary>
    internal static bool TryObserve<TValues>(
        TValues reader,
        GraphOnlineRebuildOperation? operation,
        out GraphOnlineRebuildObservation observation
    )
        where TValues : struct, IGraphAdjacencyOnlineValues => TryObserveCore(reader, operation, true, out observation);

    internal static bool TryCapture<TValues>(
        TValues reader,
        byte[]? targetShape,
        byte[] expected,
        out ulong generation
    )
        where TValues : struct, IGraphAdjacencyOnlineValues
    {
        generation = 0;

        if (!TryObserveCore(reader, null, false, out var observation)
            || !GraphAdjacencyMaintenance.IsOnlineCapture(observation, targetShape, expected))
        {
            return false;
        }

        generation = observation.Generation;

        return true;
    }

    private static bool TryObserveCore<TValues>(
        TValues reader,
        GraphOnlineRebuildOperation? operation,
        bool snapshotToken,
        out GraphOnlineRebuildObservation observation
    )
        where TValues : struct, IGraphAdjacencyOnlineValues
    {
        var ownership = reader.Read(GraphAdjacencyOnlineCoordinate.Token);
        var generationValue = reader.Read(GraphAdjacencyOnlineCoordinate.Generation);
        var previousValue = reader.Read(GraphAdjacencyOnlineCoordinate.PreviousGeneration);
        var phaseValue = reader.Read(GraphAdjacencyOnlineCoordinate.Phase);
        var revisionValue = reader.Read(GraphAdjacencyOnlineCoordinate.Revision);
        var active = reader.Read(GraphAdjacencyOnlineCoordinate.ActiveGeneration);
        var target = reader.Read(GraphAdjacencyOnlineCoordinate.TargetGeneration);
        observation = default;

        if (active is not (null or ulong)
            || target is not (null or ulong))
        {
            return false;
        }

        if (ownership is null
            && generationValue is null
            && previousValue is null
            && phaseValue is null
            && revisionValue is null)
        {
            if (operation is null)
            {
                // WHY: An uninitialized online tuple does not erase active/unfinished publication
                // facts. IsCoherent remains responsible for interpreting those retained coordinates.
                observation = new GraphOnlineRebuildObservation(
                    true,
                    0,
                    0,
                    GraphOnlineRebuildStage.Cleaned,
                    (ulong?)active,
                    (ulong?)target);
            }

            return true;
        }

        if (ownership is not byte[] { Length: 32 } token
            || generationValue is not ulong generation
            || generation == 0
            || previousValue is not ulong previous
            || previous == 0
            || phaseValue is not byte phase
            || revisionValue is not ulong revision
            || revision == 0
            || phase is < (byte)GraphOnlineRebuildStage.Capturing or > (byte)GraphOnlineRebuildStage.Cleaning)
        {
            return false;
        }

        var matches = operation is null
            || (operation
                    .Token
                    .AsSpan()
                    .SequenceEqual(token)
                && (operation.Generation == 0 || operation.Generation == generation)
                && (operation.PreviousGeneration == 0 || operation.PreviousGeneration == previous));

        observation = new GraphOnlineRebuildObservation(
            matches,
            generation,
            previous,
            (GraphOnlineRebuildStage)phase,
            (ulong?)active,
            (ulong?)target,
            snapshotToken

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                ? token.ToArray()
                : token,
            revision);

        return true;
    }
}
