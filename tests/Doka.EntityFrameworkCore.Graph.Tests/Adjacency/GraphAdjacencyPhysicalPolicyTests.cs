namespace Doka.EntityFrameworkCore.Graph.Tests.Adjacency;

/// <summary>Exercises shared physical decisions with adverse native evidence and interrupted phases.</summary>
public sealed class GraphAdjacencyPhysicalPolicyTests
{
    private static readonly string[] s_completeCleanup = ["Cleaning", "cleanup", "Cleaned", "revision:4"];
    private static readonly string[] s_partialCleanup = ["Cleaning", "cleanup", "revision:4"];

    [Theory]
    [InlineData(0UL)]
    [InlineData(9223372036854775808UL)]
    [InlineData(18446744073709551615UL)]
    public async Task CompactReadPreservesUnsignedIdentityAndRejectsZero(
        ulong number
    )
    {
        var probe = new CompactProbe { Reads = new Queue<ulong?>([number]) };
        var error = await Record.ExceptionAsync(async () =>
        {
            var result = await GraphAdjacencyMaintenance.ResolveCompactAsync(
                new CompactRows(probe),
                false,
                CancellationToken.None);

            Assert.Equal(number, result);
        });

        if (number == 0)
        {
            Assert.IsType<InvalidOperationException>(error);
        }
        else
        {
            Assert.Null(error);
        }

        Assert.Equal(0, probe.Allocations);
    }

    [Fact]
    public async Task CompactMissingCoverageCannotAllocate()
    {
        var probe = new CompactProbe { Reads = new Queue<ulong?>([null]) };
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await GraphAdjacencyMaintenance.ResolveCompactAsync(new CompactRows(probe), false, CancellationToken.None));

        Assert.Equal(0, probe.Allocations);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0UL)]
    [InlineData(8UL)]
    public async Task CompactAllocationRequiresPositiveMatchingPostRead(
        ulong? stored
    )
    {
        var probe = new CompactProbe
        {
            Reads = new Queue<ulong?>([null, stored]),
            Allocation = new GraphAdjacencyCompactAllocation(7, null),
        };

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await GraphAdjacencyMaintenance.ResolveCompactAsync(new CompactRows(probe), true, CancellationToken.None));

        Assert.Equal(1, probe.Allocations);
    }

    [Fact]
    public async Task CompactConflictRemainsAttachedToTheCorrelatedRead()
    {
        var conflict = new InvalidOperationException("native duplicate");
        var probe = new CompactProbe
        {
            Reads = new Queue<ulong?>([null, ulong.MaxValue]),
            Allocation = new GraphAdjacencyCompactAllocation(null, conflict),
        };

        var actual = await GraphAdjacencyMaintenance.ResolveCompactAsync(
            new CompactRows(probe),
            true,
            CancellationToken.None);

        Assert.Equal(ulong.MaxValue, actual);
        Assert.Same(conflict, probe.ObservedConflict);
    }

    [Theory]
    [InlineData((int)GraphAdjacencyWithdrawalIntent.ProtectedBeforeHost, 1, false)]
    [InlineData((int)GraphAdjacencyWithdrawalIntent.PreparedAfterHost, 0, true)]
    [InlineData((int)GraphAdjacencyWithdrawalIntent.Retiring, 0, true)]
    public async Task OnlyBeforeHostWithdrawalRequiresExactOrientationCount(
        int intentValue,
        int removed,
        bool accepted
    )
    {
        var intent = (GraphAdjacencyWithdrawalIntent)intentValue;
        var probe = new WithdrawalProbe { Removed = removed };
        var error = await Record.ExceptionAsync(async () =>
            await GraphAdjacencyMaintenance.WithdrawOriginalAsync<WithdrawalRows, int>(
                new WithdrawalRows(probe),
                intent is GraphAdjacencyWithdrawalIntent.Retiring
                    ? GraphAdjacencyGenerationParticipation.Retiring
                    : GraphAdjacencyGenerationParticipation.Complete,
                intent,
                CancellationToken.None));

        Assert.Equal(accepted, error is null);
        Assert.Equal(!accepted, probe.Deleted.Count == 1);
        Assert.Equal(intent is GraphAdjacencyWithdrawalIntent.ProtectedBeforeHost, probe.ProvedBefore);
    }

    [Fact]
    public async Task RetainedOwnerReferencePreventsCompactMapDeletion()
    {
        var probe = new WithdrawalProbe { Referenced = true };
        await GraphAdjacencyMaintenance.WithdrawOriginalAsync<WithdrawalRows, int>(
            new WithdrawalRows(probe),
            GraphAdjacencyGenerationParticipation.Complete,
            GraphAdjacencyWithdrawalIntent.ProtectedBeforeHost,
            CancellationToken.None);

        Assert.Equal([GraphAdjacencyTableRole.MultiArc, GraphAdjacencyTableRole.MultiOwner], probe.Deleted);
    }

    [Theory]
    [InlineData((int)GraphAdjacencyEffectProof.Unproven)]
    [InlineData(99)]
    public async Task UnprovedAbsenceStopsDependentRetirement(
        int proofValue
    )
    {
        var probe = new WithdrawalProbe { Proof = (GraphAdjacencyEffectProof)proofValue };
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await GraphAdjacencyMaintenance.WithdrawOriginalAsync<WithdrawalRows, int>(
                new WithdrawalRows(probe),
                GraphAdjacencyGenerationParticipation.Complete,
                GraphAdjacencyWithdrawalIntent.PreparedAfterHost,
                CancellationToken.None));

        Assert.Equal([GraphAdjacencyTableRole.MultiArc], probe.Deleted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CleanupPublishesRetirementBeforeEffectsAndAdvancesOneReceipt(
        bool complete
    )
    {
        var probe = new OnlineProbe { Complete = complete };
        await GraphAdjacencyMaintenance.ExecuteOnlinePhaseAsync(
            new OnlineRows(probe),
            Observation(GraphOnlineRebuildStage.Activated),
            GraphRebuildPhaseKind.Cleanup,
            CancellationToken.None);

        Assert.Equal(
            complete
                ? s_completeCleanup
                : s_partialCleanup,
            probe.Calls);
    }

    [Fact]
    public async Task AbortWithdrawsTargetBeforeDeletingAndPublishesOneReceipt()
    {
        var probe = new OnlineProbe();
        await GraphAdjacencyMaintenance.ExecuteOnlinePhaseAsync(
            new OnlineRows(probe),
            Observation(GraphOnlineRebuildStage.Capturing),
            GraphRebuildPhaseKind.Abort,
            CancellationToken.None);

        Assert.Equal(["Aborted", "delete-target", "revision:4"], probe.Calls);
    }

    [Fact]
    public async Task FailedActivationCannotAdvanceReceipt()
    {
        var failure = new InvalidOperationException("activation barrier");
        var probe = new OnlineProbe { Failure = failure };
        var error = await Record.ExceptionAsync(async () =>
            await GraphAdjacencyMaintenance.ExecuteOnlinePhaseAsync(
                new OnlineRows(probe),
                Observation(GraphOnlineRebuildStage.Built),
                GraphRebuildPhaseKind.Activate,
                CancellationToken.None));

        Assert.Same(failure, error);
        Assert.Equal(["activate"], probe.Calls);
    }

    [Fact]
    public async Task ForeignOwnershipCannotPerformAnyPhaseEffect()
    {
        var probe = new OnlineProbe();
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await GraphAdjacencyMaintenance.ExecuteOnlinePhaseAsync(
                new OnlineRows(probe),
                Observation(GraphOnlineRebuildStage.Built) with { MatchesOperation = false },
                GraphRebuildPhaseKind.Activate,
                CancellationToken.None));

        Assert.Empty(probe.Calls);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(65)]
    public async Task CleanupRejectsUnboundedNativeEffects(
        int removed
    )
    {
        var calls = new List<GraphAdjacencyTableRole>();
        await Assert.ThrowsAsync<GraphMutationRejectedException>(async () =>
            await GraphAdjacencyMaintenance.CleanupOnlineAsync(
                new CleanupRows(calls, removed),
                CancellationToken.None));

        Assert.Equal([GraphAdjacencyTableRole.SimpleArc], calls);
    }

    [Fact]
    public async Task ExhaustedCleanupBatchCannotDeleteOwnersInTheSamePhase()
    {
        var calls = new List<GraphAdjacencyTableRole>();
        var complete = await GraphAdjacencyMaintenance.CleanupOnlineAsync(
            new CleanupRows(calls, 64),
            CancellationToken.None);

        Assert.False(complete);
        Assert.Equal([GraphAdjacencyTableRole.SimpleArc], calls);
    }

    [Theory]
    [InlineData(0UL, false)]
    [InlineData(18446744073709551615UL, false)]
    [InlineData(9223372036854775808UL, true)]
    public void ReceiptRevisionPreservesUnsignedRangeAndRejectsExhaustion(
        ulong previous,
        bool accepted
    )
    {
        Assert.Equal(accepted, GraphAdjacencyMaintenance.TryNextOnlineRevision(previous, ulong.MaxValue, out var next));
        Assert.Equal(
            accepted
                ? previous + 1
                : 0,
            next);
    }

    [Theory]
    [InlineData(false, 2, 3U)]
    [InlineData(true, 1, 1U)]
    [InlineData(true, 2, 1U)]
    public void ContributionRequiresOwnerAndEveryDistinctOrientation(
        bool owner,
        int count,
        uint orientations
    )
    {
        var failure = Assert.Throws<GraphMutationRejectedException>(() => GraphAdjacencyMaintenance.RequireContribution(
            new GraphAdjacencyContributionEvidence(owner, count, orientations),
            2));

        Assert.Equal(GraphMutationRejectionReason.StateInvariantViolation, failure.Reason);
    }

    [Theory]
    [InlineData(0, (int)GraphAdjacencyEffectProof.ExactProtectedStatement, false)]
    [InlineData(1, (int)GraphAdjacencyEffectProof.ExactProtectedStatement, true)]
    [InlineData(0, (int)GraphAdjacencyEffectProof.Readback, true)]
    [InlineData(1, (int)GraphAdjacencyEffectProof.Unproven, false)]
    public void ActualPublicationEvidenceCannotBeReplacedByAffectedCounts(
        int inserted,
        int proofValue,
        bool accepted
    )
    {
        var evidence = default(GraphAdjacencyContributionEvidence);
        var failure = Record.Exception(() => evidence = GraphAdjacencyMaintenance.ObservePublication(
            evidence,
            new GraphAdjacencyPublishedRow(inserted, (GraphAdjacencyEffectProof)proofValue),
            null,
            2));

        Assert.Equal(accepted, failure is null && evidence.Owner);
    }

    [Theory]
    [InlineData(0UL, 10UL)]
    [InlineData(10UL, 10UL)]
    [InlineData(18446744073709551615UL, 18446744073709551615UL)]
    public void GenerationCounterRejectsZeroAndActualProviderExhaustion(
        ulong next,
        ulong maximum
    )
    {
        Assert.Throws<GraphMutationRejectedException>(() =>
            GraphAdjacencyMaintenance.RequireGenerationCounter(next, maximum));
    }

    [Theory]
    [InlineData(3UL)]
    [InlineData(4UL)]
    public void GenerationAllocationCannotReuseOrPrecedeRetainedIdentity(
        ulong retained
    )
    {
        Assert.Throws<GraphMutationRejectedException>(() =>
            GraphAdjacencyMaintenance.RequireAllocationAfterRetained(retained, 3));
    }

    private static GraphOnlineRebuildObservation Observation(
        GraphOnlineRebuildStage stage
    ) => new(
        true,
        2,
        1,
        stage,
        stage is GraphOnlineRebuildStage.Activated or GraphOnlineRebuildStage.Cleaning
            ? 2UL
            : 1UL,
        stage is GraphOnlineRebuildStage.Capturing or GraphOnlineRebuildStage.Built
            ? 2UL
            : null,
        new byte[32],
        4);

    private sealed class CompactProbe
    {
        internal Queue<ulong?> Reads { get; init; } = new();
        internal GraphAdjacencyCompactAllocation Allocation { get; init; }
        internal int Allocations { get; set; }
        internal Exception? ObservedConflict { get; set; }
    }

    private readonly struct CompactRows : IGraphAdjacencyCompactRows
    {
        private readonly CompactProbe _probe;

        public CompactRows(
            CompactProbe probe
        )
        {
            _probe = probe;
        }

        public ValueTask<ulong?> ReadAsync(
            Exception? conflict,
            CancellationToken cancellationToken
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            _probe.ObservedConflict = conflict;
            return ValueTask.FromResult(_probe.Reads.Dequeue());
        }

        public ValueTask<GraphAdjacencyCompactAllocation> AllocateAsync(
            CancellationToken cancellationToken
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            _probe.Allocations++;
            return ValueTask.FromResult(_probe.Allocation);
        }

        public Exception Failure(
            string message
        ) => new InvalidOperationException(message);
    }

    private sealed class WithdrawalProbe
    {
        internal int Removed { get; init; } = 2;
        internal GraphAdjacencyEffectProof Proof { get; init; } = GraphAdjacencyEffectProof.Readback;
        internal bool Referenced { get; init; }
        internal bool ProvedBefore { get; set; }
        internal List<GraphAdjacencyTableRole> Deleted { get; } = [];
    }

    private readonly struct WithdrawalRows : IGraphAdjacencyWithdrawalRows<int>
    {
        private readonly WithdrawalProbe _probe;

        public WithdrawalRows(
            WithdrawalProbe probe
        )
        {
            _probe = probe;
        }

        public bool IsMultigraph => true;

        public Exception Failure(
            string message
        ) => new InvalidOperationException(message);

        public ValueTask<GraphAdjacencyWithdrawal<int>> ReadAddressAsync(
            bool retiring,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult(new GraphAdjacencyWithdrawal<int>(true, 1));

        public ValueTask<bool> OwnerExistsAsync(
            int state,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult(true);

        public ValueTask<GraphAdjacencyContributionProof> ReadOrientationsAsync(
            int state,
            CancellationToken cancellationToken
        )
        {
            _probe.ProvedBefore = true;
            return ValueTask.FromResult(
                new GraphAdjacencyContributionProof(
                    2,
                    new GraphAdjacencyContributionEvidence(true, 2, 3)));
        }

        public bool HasOriginalMap(
            int state
        ) => true;

        public ValueTask<bool> MapReferencedAsync(
            int state,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult(_probe.Referenced);

        public ValueTask<GraphAdjacencyDeleteEvidence> DeleteAsync(
            int state,
            GraphAdjacencyTableRole role,
            bool observeAbsence,
            CancellationToken cancellationToken
        )
        {
            _probe.Deleted.Add(role);
            return ValueTask.FromResult(
                new GraphAdjacencyDeleteEvidence(
                    role is GraphAdjacencyTableRole.MultiArc
                        ? _probe.Removed
                        : 1,
                    _probe.Proof));
        }
    }

    private sealed class OnlineProbe
    {
        internal bool Complete { get; init; }
        internal Exception? Failure { get; init; }
        internal List<string> Calls { get; } = [];
    }

    private readonly struct OnlineRows : IGraphAdjacencyOnlinePhaseRows
    {
        private readonly OnlineProbe _probe;

        public OnlineRows(
            OnlineProbe probe
        )
        {
            _probe = probe;
        }

        public ValueTask<bool> BuildAsync(
            CancellationToken cancellationToken
        ) => ValueTask.FromResult(_probe.Complete);

        public ValueTask ActivateAsync(
            CancellationToken cancellationToken
        )
        {
            _probe.Calls.Add("activate");
            if (_probe.Failure is { } failure) { throw failure; }

            return ValueTask.CompletedTask;
        }

        public ValueTask WriteStageAsync(
            GraphOnlineRebuildStage stage,
            CancellationToken cancellationToken
        )
        {
            _probe.Calls.Add(stage.ToString());
            return ValueTask.CompletedTask;
        }

        public ValueTask RetireTargetAsync(
            CancellationToken cancellationToken
        )
        {
            _probe.Calls.Add("delete-target");
            return ValueTask.CompletedTask;
        }

        public ValueTask<bool> CleanupAsync(
            CancellationToken cancellationToken
        )
        {
            _probe.Calls.Add("cleanup");
            return ValueTask.FromResult(_probe.Complete);
        }

        public ValueTask AdvanceRevisionAsync(
            ulong previous,
            CancellationToken cancellationToken
        )
        {
            _probe.Calls.Add("revision:" + previous);
            return ValueTask.CompletedTask;
        }

        public Exception Failure(
            string message
        ) => new InvalidOperationException(message);
    }

    private readonly struct CleanupRows : IGraphAdjacencyOnlineCleanupRows
    {
        private readonly List<GraphAdjacencyTableRole> _calls;
        private readonly int _removed;

        public CleanupRows(
            List<GraphAdjacencyTableRole> calls,
            int removed
        )
        {
            _calls = calls;
            _removed = removed;
        }

        public bool HasRole(
            GraphAdjacencyTableRole role
        ) => true;

        public ValueTask<long> DeleteRetiredRoleAsync(
            GraphAdjacencyTableRole role,
            int maximum,
            CancellationToken cancellationToken
        )
        {
            _calls.Add(role);
            return ValueTask.FromResult((long)_removed);
        }
    }
}
