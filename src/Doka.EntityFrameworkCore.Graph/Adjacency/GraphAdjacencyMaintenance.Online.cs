namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Supplies protected online effects without choosing durable phase order or stages.</summary>
internal interface IGraphAdjacencyOnlinePhaseRows
{
    ValueTask<bool> BuildAsync(
        CancellationToken cancellationToken
    );

    ValueTask ActivateAsync(
        CancellationToken cancellationToken
    );

    ValueTask WriteStageAsync(
        GraphOnlineRebuildStage stage,
        CancellationToken cancellationToken
    );

    ValueTask RetireTargetAsync(
        CancellationToken cancellationToken
    );

    ValueTask<bool> CleanupAsync(
        CancellationToken cancellationToken
    );

    ValueTask AdvanceRevisionAsync(
        ulong previous,
        CancellationToken cancellationToken
    );

    Exception Failure(
        string message
    );
}

// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
internal static partial class GraphAdjacencyMaintenance
{
    internal const int OnlineBatchSize = 64;

    /// <summary>Owns durable stage publication, withdrawal-before-delete and one receipt per committed phase.</summary>
    internal static async ValueTask ExecuteOnlinePhaseAsync<TRows>(
        TRows rows,
        GraphOnlineRebuildObservation before,
        GraphRebuildPhaseKind phase,
        CancellationToken cancellationToken
    )
        where TRows : struct, IGraphAdjacencyOnlinePhaseRows
    {
        if (!AllowsOnlinePhase(before, phase))
        {
            throw rows.Failure("The current durable online state does not permit this phase.");
        }

        switch (phase)
        {
            case GraphRebuildPhaseKind.Build:
                if (await rows
                    .BuildAsync(cancellationToken)
                    .ConfigureAwait(false))
                {
                    await rows
                        .WriteStageAsync(GraphOnlineRebuildStage.Built, cancellationToken)
                        .ConfigureAwait(false);
                }

                break;
            case GraphRebuildPhaseKind.Activate:
                await rows
                    .ActivateAsync(cancellationToken)
                    .ConfigureAwait(false);

                break;
            case GraphRebuildPhaseKind.Cleanup:
                await rows
                    .WriteStageAsync(GraphOnlineRebuildStage.Cleaning, cancellationToken)
                    .ConfigureAwait(false);

                if (await rows
                    .CleanupAsync(cancellationToken)
                    .ConfigureAwait(false))
                {
                    await rows
                        .WriteStageAsync(GraphOnlineRebuildStage.Cleaned, cancellationToken)
                        .ConfigureAwait(false);
                }

                break;
            case GraphRebuildPhaseKind.Abort:
                await rows
                    .WriteStageAsync(GraphOnlineRebuildStage.Aborted, cancellationToken)
                    .ConfigureAwait(false);

                await rows
                    .RetireTargetAsync(cancellationToken)
                    .ConfigureAwait(false);

                break;
            case GraphRebuildPhaseKind.PrepareCapture:
            default:
                // WHY: Phase admission already rejected capture preparation and unknown phases before any row effect.
                throw new ArgumentOutOfRangeException(nameof(phase));
        }

        await rows
            .AdvanceRevisionAsync(before.Revision, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Consumes only bounded effects; exhausting a batch requires another observation phase.</summary>
    internal static int ConsumeOnlineBatch(
        int remaining,
        long affected
    ) => remaining is < 1 or > OnlineBatchSize || affected < 0 || affected > remaining
        ? throw new GraphMutationRejectedException(
            GraphMutationRejectionReason.StateInvariantViolation,
            "The bounded native cleanup returned an invalid affected-row count.")
        : remaining - (int)affected;

    internal static bool ParticipatesInOnlinePass(
        GraphSourceKind kind,
        bool compactNodes,
        int pass
    ) => pass == 0
        ? compactNodes && kind is GraphSourceKind.Node or GraphSourceKind.HostNode
        : kind is GraphSourceKind.Edge;

    internal static bool CanPrepareOnline(
        GraphOnlineRebuildObservation current
    ) => current is { IsCoherent: true, TargetGeneration: null, Recovery: GraphRecoveryRequirement.NotRequired };

    internal static bool IsOnlineCapture(
        GraphOnlineRebuildObservation observed,
        byte[]? targetShape,
        byte[] expected
    ) => observed is { MatchesOperation: true, IsCoherent: true }
        && observed.Generation != 0
        && observed.TargetGeneration == observed.Generation
        && observed.ActiveGeneration == observed.PreviousGeneration
        && observed.Generation != observed.PreviousGeneration
        && observed.Stage is GraphOnlineRebuildStage.Capturing or GraphOnlineRebuildStage.Built
        && targetShape is not null
        && targetShape
            .AsSpan()
            .SequenceEqual(expected);

    internal static bool TryNextOnlineRevision(
        ulong current,
        ulong maximum,
        out ulong next
    )
    {
        next = current != 0 && current < maximum
            ? current + 1
            : 0;

        return next != 0;
    }

    internal static Dictionary<IProperty, object?> ScopeFences<TColumns>(
        TColumns columns,
        bool online
    )
        where TColumns : struct, IGraphAdjacencyColumnValues
    {
        var result = new Dictionary<IProperty, object?>();

        for (var index = 0; index < ScopeFenceCount(online); index++)
        {
            result.Add(columns.Property(ScopeFence(index)), null);
        }

        return result;
    }

    internal static void AddOnlineOwnership<TColumns>(
        Dictionary<IProperty, object?> values,
        TColumns columns,
        GraphOnlineRebuildOperation operation
    )
        where TColumns : struct, IGraphAdjacencyColumnValues
    {
        values.Add(columns.Property("OnlineToken"), operation.Token);
        values.Add(columns.Property("OnlineGeneration"), operation.Generation);
        values.Add(columns.Property("OnlinePreviousGeneration"), operation.PreviousGeneration);
    }

    internal static Dictionary<IProperty, object?> OnlineCapture<TColumns>(
        TColumns columns,
        GraphOnlineRebuildOperation operation
    )
        where TColumns : struct, IGraphAdjacencyColumnValues
    {
        var values = OnlineStage(columns, GraphOnlineRebuildStage.Capturing);
        AddOnlineOwnership(values, columns, operation);
        values[columns.Property("OnlineToken")] = operation.Token.ToArray();
        values.Add(columns.Property("OnlineRevision"), 1UL);

        return values;
    }

    internal static Dictionary<IProperty, object?> OnlineStage<TColumns>(
        TColumns columns,
        GraphOnlineRebuildStage stage
    )
        where TColumns : struct, IGraphAdjacencyColumnValues
    {
        var values = new Dictionary<IProperty, object?> { [columns.Property("OnlinePhase")] = (byte)stage };

        if (stage is GraphOnlineRebuildStage.Aborted)
        {
            values.Add(columns.Property("TargetGeneration"), null);
            values.Add(columns.Property("TargetShape"), null);
        }

        return values;
    }

    internal static Dictionary<IProperty, object?> ActivePublication<TColumns>(
        TColumns columns,
        ulong generation,
        byte[] shape,
        bool online
    )
        where TColumns : struct, IGraphAdjacencyColumnValues
    {
        var values = new Dictionary<IProperty, object?>
        {
            [columns.Property("ActiveGeneration")] = generation,
            [columns.Property("ActiveShape")] = shape.ToArray(),
            [columns.Property("ActiveProof")] = (byte)1,
            [columns.Property("TargetGeneration")] = null,
            [columns.Property("TargetShape")] = null,
        };

        if (online)
        {
            values.Add(columns.Property("OnlinePhase"), (byte)GraphOnlineRebuildStage.Activated);
        }

        return values;
    }
}

/// <summary>Supplies bounded physical deletions while preserving native set-based statements.</summary>
internal interface IGraphAdjacencyOnlineCleanupRows
{
    bool HasRole(
        GraphAdjacencyTableRole role
    );

    ValueTask<long> DeleteRetiredRoleAsync(
        GraphAdjacencyTableRole role,
        int maximum,
        CancellationToken cancellationToken
    );
}

internal static partial class GraphAdjacencyMaintenance
{
    /// <summary>Owns the shared cleanup bound and child-first role order for all retired generations.</summary>
    internal static async ValueTask<bool> CleanupOnlineAsync<TRows>(
        TRows rows,
        CancellationToken cancellationToken
    )
        where TRows : struct, IGraphAdjacencyOnlineCleanupRows => await CleanupOnlineRolesAsync(
                rows,
                OnlineBatchSize,
                cancellationToken)
            .ConfigureAwait(false)
        != 0;

    internal static async ValueTask<int> CleanupOnlineRolesAsync<TRows>(
        TRows rows,
        int remaining,
        CancellationToken cancellationToken
    )
        where TRows : struct, IGraphAdjacencyOnlineCleanupRows
    {
        var count = RetirementRoleCount(GraphAdjacencyRetirementScope.Generation);

        for (var index = 0; index < count; index++)
        {
            var role = RetirementRole(index);

            if (!rows.HasRole(role))
            {
                continue;
            }

            var removed = await rows
                .DeleteRetiredRoleAsync(role, remaining, cancellationToken)
                .ConfigureAwait(false);

            remaining = ConsumeOnlineBatch(remaining, removed);

            if (remaining == 0)
            {
                return 0;
            }
        }

        return remaining;
    }
}
