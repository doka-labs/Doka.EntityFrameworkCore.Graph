namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Owns the shared adjacency maintenance order and admitted generation/online transitions.</summary>
internal static partial class GraphAdjacencyMaintenance
{
    private static readonly GraphAdjacencyTableRole[] s_retirementRoles =
    [
        GraphAdjacencyTableRole.SimpleArc,
        GraphAdjacencyTableRole.MultiArc,
        GraphAdjacencyTableRole.MultiOwner,
        GraphAdjacencyTableRole.CompactOriginal,
        GraphAdjacencyTableRole.CompactNode,
        GraphAdjacencyTableRole.Generation,
        GraphAdjacencyTableRole.Scope,
    ];

    private static readonly string[] s_generationFences =
        ["ActiveGeneration", "ActiveShape", "ActiveProof", "TargetGeneration", "TargetShape"];

    private static readonly string[] s_onlineFences =
        ["OnlineToken", "OnlineGeneration", "OnlinePreviousGeneration", "OnlinePhase", "OnlineRevision"];

    /// <summary>Classifies an identity only after the backend proved the publication and target ownership.</summary>
    internal static GraphAdjacencyGenerationParticipation ClassifyGeneration(
        ulong generation,
        ulong? partialTarget,
        ulong? cleaningActive
    ) => true switch
    {
        _ when cleaningActive is { } active && generation != active => GraphAdjacencyGenerationParticipation.Retiring,
        _ when generation == partialTarget => GraphAdjacencyGenerationParticipation.Partial,
        _ => GraphAdjacencyGenerationParticipation.Complete,
    };

    /// <summary>Publishes references before their optional logical owner and directed orientations.</summary>
    internal static async ValueTask<long> PublishOriginalAsync<TAdapter, TResult>(
        TAdapter adapter,

        // WHY: Retiring adjacency generations must not receive publications.
        // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Global
        GraphAdjacencyGenerationParticipation participation,
        CancellationToken cancellationToken
    )
        where TAdapter : struct, IGraphAdjacencyPublicationRows<TResult>
    {
        if (participation is GraphAdjacencyGenerationParticipation.Retiring)
        {
            throw new InvalidOperationException("Retiring adjacency generations cannot receive publications.");
        }

        var references = await ResolveReferencesAsync(adapter, cancellationToken)
            .ConfigureAwait(false);

        var evidence = new GraphAdjacencyContributionEvidence(!adapter.IsMultigraph, 0, 0);
        long inserted = 0;

        if (adapter.IsMultigraph)
        {
            var result = await adapter
                .InsertOwnerAsync(references, cancellationToken)
                .ConfigureAwait(false);

            var row = adapter.ObserveInsertedRow(result);
            evidence = ObservePublication(evidence, row, null, adapter.OrientationCount);
            inserted = row.Inserted;
        }

        for (var orientation = 0; orientation < adapter.OrientationCount; orientation++)
        {
            var result = await adapter
                .InsertOrientationAsync(references, orientation, cancellationToken)
                .ConfigureAwait(false);

            var row = adapter.ObserveInsertedRow(result);
            evidence = ObservePublication(evidence, row, orientation, adapter.OrientationCount);
            inserted = checked(inserted + row.Inserted);
        }

        evidence = await adapter
            .ReadContributionAsync(references, evidence, cancellationToken)
            .ConfigureAwait(false);

        _ = RequireContribution(evidence, adapter.OrientationCount);

        return inserted;
    }

    internal static async ValueTask<GraphAdjacencyOriginalReferences> ResolveReferencesAsync<TRows>(
        TRows rows,
        CancellationToken cancellationToken
    )
        where TRows : struct, IGraphAdjacencyPublicationRows
    {
        ulong? original = null;
        ulong? from = null;
        ulong? to = null;

        if (rows.HasRole(GraphAdjacencyTableRole.CompactOriginal))
        {
            original = await rows
                .ResolveReferenceAsync(GraphAdjacencyTableRole.CompactOriginal, 0, cancellationToken)
                .ConfigureAwait(false);
        }

        if (rows.HasRole(GraphAdjacencyTableRole.CompactNode))
        {
            from = await rows
                .ResolveReferenceAsync(GraphAdjacencyTableRole.CompactNode, 0, cancellationToken)
                .ConfigureAwait(false);

            to = await rows
                .ResolveReferenceAsync(GraphAdjacencyTableRole.CompactNode, 1, cancellationToken)
                .ConfigureAwait(false);
        }

        return new GraphAdjacencyOriginalReferences(original, from, to);
    }

    /// <summary>Withdraws orientations before their owner and its now-unreferenced compact map.</summary>
    internal static async Task WithdrawOriginalAsync<TAdapter, TState>(
        TAdapter adapter,
        GraphAdjacencyGenerationParticipation participation,
        GraphAdjacencyWithdrawalIntent intent,
        CancellationToken cancellationToken
    )
        where TAdapter : struct, IGraphAdjacencyWithdrawalRows<TState>
    {
        if (participation is GraphAdjacencyGenerationParticipation.Retiring
            != intent is GraphAdjacencyWithdrawalIntent.Retiring)
        {
            throw new InvalidOperationException("Retirement requires its explicit withdrawn-generation intent.");
        }

        var retiring = intent is GraphAdjacencyWithdrawalIntent.Retiring;
        var exact = intent is GraphAdjacencyWithdrawalIntent.ProtectedBeforeHost;
        var prepared = await adapter
            .ReadAddressAsync(retiring, cancellationToken)
            .ConfigureAwait(false);

        if (!prepared.Present)
        {
            if (participation is GraphAdjacencyGenerationParticipation.Complete && exact)
            {
                throw adapter.Failure("Complete adjacency coverage lost a protected-before original contribution.");
            }

            return;
        }

        int? expectedOrientations = null;

        if (exact)
        {
            var owner = await adapter
                .OwnerExistsAsync(prepared.State, cancellationToken)
                .ConfigureAwait(false);

            if (!owner
                && participation is GraphAdjacencyGenerationParticipation.Partial)
            {
                return;
            }

            if (!owner)
            {
                throw adapter.Failure("Validated adjacency coverage is missing its complete actual original witness.");
            }

            var orientations = await adapter
                .ReadOrientationsAsync(prepared.State, cancellationToken)
                .ConfigureAwait(false);

            _ = RequireContribution(orientations.Evidence with { Owner = true }, orientations.Expected);
            expectedOrientations = orientations.Expected;
        }

        var arcRole = adapter.IsMultigraph
            ? GraphAdjacencyTableRole.MultiArc
            : GraphAdjacencyTableRole.SimpleArc;

        await DeleteOriginalRoleAsync(
                adapter,
                prepared.State,
                arcRole,
                expectedOrientations,
                cancellationToken)
            .ConfigureAwait(false);

        if (adapter.IsMultigraph)
        {
            await DeleteOriginalRoleAsync(
                    adapter,
                    prepared.State,
                    GraphAdjacencyTableRole.MultiOwner,
                    exact
                        ? 1
                        : null,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        if (adapter.HasOriginalMap(prepared.State)
            && !await adapter
                .MapReferencedAsync(prepared.State, cancellationToken)
                .ConfigureAwait(false))
        {
            await DeleteOriginalRoleAsync(
                    adapter,
                    prepared.State,
                    GraphAdjacencyTableRole.CompactOriginal,
                    exact
                        ? 1
                        : null,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private static async Task DeleteOriginalRoleAsync<TAdapter, TState>(
        TAdapter adapter,
        TState state,
        GraphAdjacencyTableRole role,
        int? expected,
        CancellationToken cancellationToken
    )
        where TAdapter : struct, IGraphAdjacencyWithdrawalRows<TState>
    {
        var evidence = await adapter
            .DeleteAsync(state, role, expected is not null, cancellationToken)
            .ConfigureAwait(false);

        if (expected is { } count
            && evidence.Removed != count)
        {
            throw adapter.Failure("A protected original did not withdraw its complete expected contribution.");
        }

        if (!AcceptsEffectProof(evidence.Proof))
        {
            throw adapter.Failure("The addressed original contribution survived its claimed removal.");
        }
    }

    /// <summary>Withdraws both incident directions before their referenced compact-node principal.</summary>
    internal static async Task WithdrawNodeAsync<TAdapter>(
        TAdapter adapter,
        ulong node,
        CancellationToken cancellationToken
    )
        where TAdapter : struct, IGraphAdjacencyNodeWithdrawal
    {
        await adapter
            .RemoveIncidentAsync(node, "FromNode", cancellationToken)
            .ConfigureAwait(false);

        await adapter
            .RemoveIncidentAsync(node, "ToNode", cancellationToken)
            .ConfigureAwait(false);

        await adapter
            .RemoveNodeMapAsync(node, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Clears nullable fences before child-first physical retirement.</summary>
    internal static async Task RetireAsync<TAdapter>(
        TAdapter adapter,
        GraphAdjacencyRetirementScope scope,
        CancellationToken cancellationToken
    )
        where TAdapter : struct, IGraphAdjacencyRetirementRows
    {
        if (scope is GraphAdjacencyRetirementScope.Instance)
        {
            // WHY: The scope and generation rows reference each other. Their nullable ownership
            // fences must be withdrawn before either referenced population is deleted.
            var fences = await adapter
                .WithdrawScopeFencesAsync(cancellationToken)
                .ConfigureAwait(false);

            if (fences.Present
                && (fences.Changed != 1 || !AcceptsEffectProof(fences.Proof)))
            {
                throw adapter.Failure("The ending scope did not withdraw its actual generation references.");
            }
        }

        var derivedRowsCleared = scope is not GraphAdjacencyRetirementScope.OriginalDependencies
            && await adapter
                .TryClearDerivedRowsAsync(cancellationToken)
                .ConfigureAwait(false);

        var count = RetirementRoleCount(scope);

        for (var index = 0; index < count; index++)
        {
            var role = s_retirementRoles[index];

            if (adapter.HasRole(role))
            {
                if (!derivedRowsCleared
                    || index >= RetirementRoleCount(GraphAdjacencyRetirementScope.DerivedRows))
                {
                    var evidence = await adapter
                        .DeleteRoleAsync(
                            role,
                            scope is GraphAdjacencyRetirementScope.Instance,
                            cancellationToken)
                        .ConfigureAwait(false);

                    if (!AcceptsEffectProof(evidence.Proof))
                    {
                        throw adapter.Failure("The retired scope retained addressed derived rows.");
                    }
                }
            }
        }
    }

    private static bool AcceptsEffectProof(
        GraphAdjacencyEffectProof proof
    ) => proof is
        GraphAdjacencyEffectProof.ExactProtectedStatement
        or GraphAdjacencyEffectProof.ExhaustedProtectedRows
        or GraphAdjacencyEffectProof.Readback;

    /// <summary>Exposes the same dependency order to bounded native delete batches.</summary>
    private static GraphAdjacencyTableRole RetirementRole(
        int index
    ) => s_retirementRoles[index];

    /// <summary>Limits retirement to the requested derived population and its owning rows.</summary>
    private static int RetirementRoleCount(
        GraphAdjacencyRetirementScope scope
    ) => scope switch
    {
        GraphAdjacencyRetirementScope.OriginalDependencies => 4,
        GraphAdjacencyRetirementScope.DerivedRows => 5,
        GraphAdjacencyRetirementScope.Generation => 6,
        GraphAdjacencyRetirementScope.Instance => 7,
        _ => throw new ArgumentOutOfRangeException(nameof(scope)),
    };

    /// <summary>Returns the nullable scope fences without allocating a per-lifetime name list.</summary>
    internal static string ScopeFence(
        int index
    ) => index < s_generationFences.Length
        ? s_generationFences[index]
        : s_onlineFences[index - s_generationFences.Length];

    /// <summary>Includes durable online ownership only when the mapped lifetime supports it.</summary>
    internal static int ScopeFenceCount(
        bool online
    ) => s_generationFences.Length
        + (online
            ? s_onlineFences.Length
            : 0);

    /// <summary>Admits each phase from its coherent committed predecessor, independent of provider IO.</summary>
    internal static bool AllowsOnlinePhase(
        GraphOnlineRebuildObservation state,
        GraphRebuildPhaseKind phase
    ) => state is { MatchesOperation: true, IsCoherent: true }
        && phase switch
        {
            GraphRebuildPhaseKind.Build => state.Stage is GraphOnlineRebuildStage.Capturing,
            GraphRebuildPhaseKind.Activate => state.Stage is GraphOnlineRebuildStage.Built,
            GraphRebuildPhaseKind.Cleanup => state.Stage is GraphOnlineRebuildStage.Activated
                or GraphOnlineRebuildStage.Cleaning,
            GraphRebuildPhaseKind.Abort => state.Stage is GraphOnlineRebuildStage.Capturing
                or GraphOnlineRebuildStage.Built,
            _ => false,
        };
}
