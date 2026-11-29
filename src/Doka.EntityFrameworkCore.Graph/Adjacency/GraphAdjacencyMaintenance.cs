namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Classifies already qualified generations by the maintenance they may consume.</summary>
internal enum GraphAdjacencyGenerationParticipation
{
    /// <summary>Coverage requires every participating before contribution.</summary>
    Complete,

    /// <summary>The current owned online target can still lack uncopied contributions.</summary>
    Partial,

    /// <summary>Inactive cleanup storage may only lose contributions.</summary>
    Retiring,
}

/// <summary>Distinguishes protected before-images from cleanup after Host cascades or retirement.</summary>
internal enum GraphAdjacencyWithdrawalIntent
{
    /// <summary>The authoritative original still exists and its complete contribution is mandatory.</summary>
    ProtectedBeforeHost,

    /// <summary>Preparation proved coverage before Host foreign keys could cascade derived rows.</summary>
    PreparedAfterHost,

    /// <summary>Inactive cleanup storage may only lose contributions.</summary>
    Retiring,
}

/// <summary>Names the dependent population retired inside an already acquired write boundary.</summary>
internal enum GraphAdjacencyRetirementScope
{
    /// <summary>Release orientations and original owners/maps before node retirement.</summary>
    OriginalDependencies,

    /// <summary>Clear rows while retaining generations and their scope.</summary>
    DerivedRows,

    /// <summary>Remove derived rows and the addressed nonactive generation.</summary>
    Generation,

    /// <summary>Withdraw lifetime fences and retire the entire derived scope.</summary>
    Instance,
}

/// <summary>Carries allocated references without mutating an asynchronous value-type adapter.</summary>
internal readonly record struct GraphAdjacencyOriginalReferences(
    ulong? Original,
    ulong? FromNode,
    ulong? ToNode
);

/// <summary>Keeps physical before-image facts separate from the shared withdrawal order.</summary>
internal readonly record struct GraphAdjacencyWithdrawal<TState>(
    bool Present,
    TState State
);

/// <summary>Supplies mapped row operations without deciding reference or contribution policy.</summary>
internal interface IGraphAdjacencyPublicationRows
{
    bool IsMultigraph { get; }
    int OrientationCount { get; }

    bool HasRole(
        GraphAdjacencyTableRole role
    );

    ValueTask<ulong> ResolveReferenceAsync(
        GraphAdjacencyTableRole role,
        int endpoint,
        CancellationToken cancellationToken
    );

    ValueTask<GraphAdjacencyContributionEvidence> ReadContributionAsync(
        GraphAdjacencyOriginalReferences references,
        GraphAdjacencyContributionEvidence published,
        CancellationToken cancellationToken
    );
}

/// <summary>Returns native IO outcomes without allocating a conversion wrapper for another provider's result
/// type.</summary>
internal interface IGraphAdjacencyPublicationRows<TResult> : IGraphAdjacencyPublicationRows
{
    ValueTask<TResult> InsertOwnerAsync(
        GraphAdjacencyOriginalReferences references,
        CancellationToken cancellationToken
    );

    ValueTask<TResult> InsertOrientationAsync(
        GraphAdjacencyOriginalReferences references,
        int orientation,
        CancellationToken cancellationToken
    );

    GraphAdjacencyPublishedRow ObserveInsertedRow(
        TResult result
    );
}

/// <summary>Supplies addressed native facts and effects without deciding withdrawal strictness.</summary>
internal interface IGraphAdjacencyWithdrawalRows<TState>
{
    bool IsMultigraph { get; }

    Exception Failure(
        string message
    );

    ValueTask<GraphAdjacencyWithdrawal<TState>> ReadAddressAsync(
        bool retiring,
        CancellationToken cancellationToken
    );

    ValueTask<bool> OwnerExistsAsync(
        TState state,
        CancellationToken cancellationToken
    );

    ValueTask<GraphAdjacencyContributionProof> ReadOrientationsAsync(
        TState state,
        CancellationToken cancellationToken
    );

    ValueTask<GraphAdjacencyDeleteEvidence> DeleteAsync(
        TState state,
        GraphAdjacencyTableRole role,
        bool observeAbsence,
        CancellationToken cancellationToken
    );

    bool HasOriginalMap(
        TState state
    );

    ValueTask<bool> MapReferencedAsync(
        TState state,
        CancellationToken cancellationToken
    );
}

/// <summary>Withdraws incident compact-node dependencies inside an admitted retiring generation.</summary>
internal interface IGraphAdjacencyNodeWithdrawal
{
    /// <summary>Removes one incoming or outgoing incident relation using the native endpoint coordinate.</summary>
    ValueTask RemoveIncidentAsync(
        ulong node,
        string endpoint,
        CancellationToken cancellationToken
    );

    /// <summary>Removes the node map only after both incident directions were withdrawn.</summary>
    ValueTask RemoveNodeMapAsync(
        ulong node,
        CancellationToken cancellationToken
    );
}

/// <summary>Reports the native scope row effect and its complete fence readback.</summary>
internal readonly record struct GraphAdjacencyFenceEvidence(
    bool Present,
    long Changed,
    GraphAdjacencyEffectProof Proof
);

/// <summary>Names evidence established under the backend's qualified physical write boundary.</summary>
internal enum GraphAdjacencyEffectProof
{
    Unproven,
    ExactProtectedStatement,
    ExhaustedProtectedRows,
    Readback,
}

/// <summary>Keeps the native effect count together with its actual absence proof.</summary>
internal readonly record struct GraphAdjacencyDeleteEvidence(
    long Removed,
    GraphAdjacencyEffectProof Proof
);

/// <summary>Supplies physical lifetime retirement without owning locks or the Host transaction.</summary>
internal interface IGraphAdjacencyRetirementRows
{
    /// <summary>Restricts retirement to roles present in the captured mapping.</summary>
    bool HasRole(
        GraphAdjacencyTableRole role
    );

    /// <summary>Withdraws actual nullable generation references before mutually referenced rows.</summary>
    ValueTask<GraphAdjacencyFenceEvidence> WithdrawScopeFencesAsync(
        CancellationToken cancellationToken
    );

    /// <summary>Uses a qualified set-based physical clear when it covers every derived role in this scope.</summary>
    ValueTask<bool> TryClearDerivedRowsAsync(
        CancellationToken cancellationToken
    );

    /// <summary>Deletes one role within the backend's already protected scope and evidence rules.</summary>
    ValueTask<GraphAdjacencyDeleteEvidence> DeleteRoleAsync(
        GraphAdjacencyTableRole role,
        bool observeAbsence,
        CancellationToken cancellationToken
    );

    Exception Failure(
        string message
    );
}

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
    internal static async ValueTask WithdrawOriginalAsync<TAdapter, TState>(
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

    private static async ValueTask DeleteOriginalRoleAsync<TAdapter, TState>(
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
    internal static async ValueTask WithdrawNodeAsync<TAdapter>(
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
    internal static async ValueTask RetireAsync<TAdapter>(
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
