namespace Doka.EntityFrameworkCore.Graph.Tests.Adjacency;

/// <summary>Verifies the shared maintenance protocol across physical adapter contracts.</summary>
public sealed class GraphAdjacencyMaintenanceTests
{
    /// <summary>Verifies publication orders principals owner and orientations.</summary>
    [Theory]
    [InlineData(false, 1, (int)GraphAdjacencyGenerationParticipation.Complete)]
    [InlineData(false, 2, (int)GraphAdjacencyGenerationParticipation.Partial)]
    [InlineData(true, 1, (int)GraphAdjacencyGenerationParticipation.Complete)]
    [InlineData(true, 2, (int)GraphAdjacencyGenerationParticipation.Partial)]
    public async Task PublishOriginalAsync_Publication_OrdersPrincipalsOwnerAndOrientations(
        bool named,
        int orientations,
        int participationValue
    )
    {
        // Arrange
        var participation = (GraphAdjacencyGenerationParticipation)participationValue;
        var probe = new Probe();
        var adapter = new OriginalAdapter(probe, named, orientations);
        string[] expected = named switch
        {
            true when orientations == 2 => ["references", "owner", "arc0", "arc1", "verify"],
            true => ["references", "owner", "arc0", "verify"],
            false when orientations == 2 => ["references", "arc0", "arc1", "verify"],
            false => ["references", "arc0", "verify"],
        };

        // Act
        var inserted = await GraphAdjacencyMaintenance.PublishOriginalAsync<OriginalAdapter, int>(
            adapter,
            participation,
            CancellationToken.None);

        // Assert
        Assert.Equal(
            orientations
            + (named
                ? 1
                : 0),
            inserted);

        Assert.Equal(expected, probe.Calls);
        Assert.True(probe.ReferencesPreserved);
    }

    /// <summary>Verifies retiring generation cannot be repopulated.</summary>
    [Fact]
    public async Task PublishOriginalAsync_RetiringGeneration_CannotBeRepopulated()
    {
        // Arrange
        var probe = new Probe();

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await GraphAdjacencyMaintenance.PublishOriginalAsync<OriginalAdapter, int>(
                new OriginalAdapter(probe),
                GraphAdjacencyGenerationParticipation.Retiring,
                CancellationToken.None));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.Empty(probe.Calls);
    }

    /// <summary>Verifies publication stops at the original failure.</summary>
    [Theory]
    [InlineData("references", 1)]
    [InlineData("owner", 2)]
    [InlineData("arc0", 3)]
    [InlineData("arc1", 4)]
    [InlineData("verify", 5)]
    public async Task PublishOriginalAsync_Publication_StopsAtTheOriginalFailure(
        string stage,
        int entered
    )
    {
        // Arrange
        var failure = new InvalidOperationException(stage);
        var probe = new Probe
        {
            FailureAt = stage,
            Failure = failure,
        };

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await GraphAdjacencyMaintenance.PublishOriginalAsync<OriginalAdapter, int>(
                new OriginalAdapter(probe),
                GraphAdjacencyGenerationParticipation.Complete,
                CancellationToken.None));

        // Assert
        Assert.Same(failure, error);
        Assert.Equal(entered, probe.Calls.Count);
        Assert.Equal(stage, probe.Calls[^1]);
    }

    /// <summary>Verifies publication passes cancellation before any dependent write.</summary>
    [Fact]
    public async Task PublishOriginalAsync_Publication_PassesCancellationBeforeAnyDependentWrite()
    {
        // Arrange
        var probe = new Probe();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await GraphAdjacencyMaintenance.PublishOriginalAsync<OriginalAdapter, int>(
                new OriginalAdapter(probe),
                GraphAdjacencyGenerationParticipation.Complete,
                cancellation.Token));

        // Assert
        Assert.IsType<OperationCanceledException>(error);
        Assert.Empty(probe.Calls);
    }

    /// <summary>Verifies withdrawal retires orientations before owner and map.</summary>
    [Theory]
    [InlineData(
        (int)GraphAdjacencyGenerationParticipation.Complete,
        (int)GraphAdjacencyWithdrawalIntent.ProtectedBeforeHost)]
    [InlineData(
        (int)GraphAdjacencyGenerationParticipation.Complete,
        (int)GraphAdjacencyWithdrawalIntent.PreparedAfterHost)]
    [InlineData(
        (int)GraphAdjacencyGenerationParticipation.Partial,
        (int)GraphAdjacencyWithdrawalIntent.ProtectedBeforeHost)]
    [InlineData((int)GraphAdjacencyGenerationParticipation.Retiring, (int)GraphAdjacencyWithdrawalIntent.Retiring)]
    public async Task WithdrawOriginalAsync_Withdrawal_RetiresOrientationsBeforeOwnerAndMap(
        int participationValue,
        int intentValue
    )
    {
        // Arrange
        var participation = (GraphAdjacencyGenerationParticipation)participationValue;
        var intent = (GraphAdjacencyWithdrawalIntent)intentValue;
        var probe = new Probe();

        // Act
        await GraphAdjacencyMaintenance.WithdrawOriginalAsync<OriginalAdapter, int>(
            new OriginalAdapter(probe),
            participation,
            intent,
            CancellationToken.None);

        // Assert
        Assert.Equal(["before", "remove-arcs", "remove-owner", "remove-map"], probe.Calls);
    }

    /// <summary>Verifies complete before host coverage cannot silently lose its original.</summary>
    [Fact]
    public async Task WithdrawOriginalAsync_CompleteBeforeHostCoverage_CannotSilentlyLoseItsOriginal()
    {
        // Arrange
        var probe = new Probe { Present = false };

        // Act
        var error = await Record.ExceptionAsync(async () => await GraphAdjacencyMaintenance.WithdrawOriginalAsync<
            OriginalAdapter, int>(
            new OriginalAdapter(probe),
            GraphAdjacencyGenerationParticipation.Complete,
            GraphAdjacencyWithdrawalIntent.ProtectedBeforeHost,
            CancellationToken.None));

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(error)
                .Reason);

        Assert.Equal(["before"], probe.Calls);
    }

    /// <summary>Verifies qualified absence does not manufacture a withdrawal.</summary>
    [Theory]
    [InlineData(
        (int)GraphAdjacencyGenerationParticipation.Complete,
        (int)GraphAdjacencyWithdrawalIntent.PreparedAfterHost)]
    [InlineData(
        (int)GraphAdjacencyGenerationParticipation.Partial,
        (int)GraphAdjacencyWithdrawalIntent.ProtectedBeforeHost)]
    [InlineData((int)GraphAdjacencyGenerationParticipation.Retiring, (int)GraphAdjacencyWithdrawalIntent.Retiring)]
    public async Task WithdrawOriginalAsync_QualifiedAbsence_DoesNotManufactureAWithdrawal(
        int participationValue,
        int intentValue
    )
    {
        // Arrange
        var participation = (GraphAdjacencyGenerationParticipation)participationValue;
        var intent = (GraphAdjacencyWithdrawalIntent)intentValue;
        var probe = new Probe { Present = false };

        // Act
        await GraphAdjacencyMaintenance.WithdrawOriginalAsync<OriginalAdapter, int>(
            new OriginalAdapter(probe),
            participation,
            intent,
            CancellationToken.None);

        // Assert
        Assert.Equal(["before"], probe.Calls);
    }

    /// <summary>Verifies withdrawal does not continue after a native failure.</summary>
    [Theory]
    [InlineData("before", 1)]
    [InlineData("remove-arcs", 2)]
    [InlineData("remove-owner", 3)]
    [InlineData("remove-map", 4)]
    public async Task WithdrawOriginalAsync_Withdrawal_DoesNotContinueAfterANativeFailure(
        string stage,
        int entered
    )
    {
        // Arrange
        var failure = new InvalidOperationException(stage);
        var probe = new Probe
        {
            FailureAt = stage,
            Failure = failure,
        };

        // Act
        var error = await Record.ExceptionAsync(async () => await GraphAdjacencyMaintenance.WithdrawOriginalAsync<
            OriginalAdapter, int>(
            new OriginalAdapter(probe),
            GraphAdjacencyGenerationParticipation.Complete,
            GraphAdjacencyWithdrawalIntent.ProtectedBeforeHost,
            CancellationToken.None));

        // Assert
        Assert.Same(failure, error);
        Assert.Equal(entered, probe.Calls.Count);
    }

    /// <summary>Verifies withdrawal intent cannot change generation authority.</summary>
    [Theory]
    [InlineData(
        (int)GraphAdjacencyGenerationParticipation.Retiring,
        (int)GraphAdjacencyWithdrawalIntent.PreparedAfterHost)]
    [InlineData((int)GraphAdjacencyGenerationParticipation.Complete, (int)GraphAdjacencyWithdrawalIntent.Retiring)]
    public async Task WithdrawOriginalAsync_WithdrawalIntent_CannotChangeGenerationAuthority(
        int participationValue,
        int intentValue
    )
    {
        // Arrange
        var participation = (GraphAdjacencyGenerationParticipation)participationValue;
        var intent = (GraphAdjacencyWithdrawalIntent)intentValue;
        var probe = new Probe();

        // Act
        var error = await Record.ExceptionAsync(async () => await GraphAdjacencyMaintenance.WithdrawOriginalAsync<
            OriginalAdapter, int>(new OriginalAdapter(probe), participation, intent, CancellationToken.None));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.Empty(probe.Calls);
    }

    /// <summary>Verifies lifetime retires dependants before generations and scope.</summary>
    [Theory]
    [InlineData((int)GraphAdjacencyRetirementScope.OriginalDependencies, false, 4)]
    [InlineData((int)GraphAdjacencyRetirementScope.DerivedRows, false, 5)]
    [InlineData((int)GraphAdjacencyRetirementScope.Generation, false, 6)]
    [InlineData((int)GraphAdjacencyRetirementScope.Instance, false, 7)]
    [InlineData((int)GraphAdjacencyRetirementScope.Instance, true, 2)]
    public async Task RetireAsync_Lifetime_RetiresDependantsBeforeGenerationsAndScope(
        int scopeValue,
        bool setBased,
        int roleCount
    )
    {
        // Arrange
        var scope = (GraphAdjacencyRetirementScope)scopeValue;
        var calls = new List<string>();

        // Act
        await GraphAdjacencyMaintenance.RetireAsync(
            new RetirementAdapter(calls, setBased),
            scope,
            CancellationToken.None);

        // Assert
        var roles = calls
            .Where(value => value is not ("fences" or "batch"))
            .ToArray();

        Assert.Equal(roleCount, roles.Length);
        Assert.Equal(
            scope switch
            {
                GraphAdjacencyRetirementScope.Instance => "fences",
                GraphAdjacencyRetirementScope.OriginalDependencies => "SimpleArc",
                _ => "batch",
            },
            calls[0]);

        Assert.Equal(
            scope switch
            {
                GraphAdjacencyRetirementScope.Instance => "Scope",
                GraphAdjacencyRetirementScope.Generation => "Generation",
                GraphAdjacencyRetirementScope.DerivedRows => "CompactNode",
                _ => "CompactOriginal",
            },
            roles[^1]);

        Assert.True(setBased || Array.IndexOf(roles, "MultiArc") < Array.IndexOf(roles, "MultiOwner"));
    }

    /// <summary>Verifies generation classification preserves partial and retiring boundaries.</summary>
    [Theory]
    [InlineData(1UL, null, null, (int)GraphAdjacencyGenerationParticipation.Complete)]
    [InlineData(2UL, 2UL, null, (int)GraphAdjacencyGenerationParticipation.Partial)]
    [InlineData(1UL, 2UL, null, (int)GraphAdjacencyGenerationParticipation.Complete)]
    [InlineData(1UL, null, 2UL, (int)GraphAdjacencyGenerationParticipation.Retiring)]
    [InlineData(2UL, null, 2UL, (int)GraphAdjacencyGenerationParticipation.Complete)]
    [InlineData(1UL, 1UL, 2UL, (int)GraphAdjacencyGenerationParticipation.Retiring)]
    public void ClassifyGeneration_GenerationClassification_PreservesPartialAndRetiringBoundaries(
        ulong generation,
        ulong? partial,
        ulong? cleaning,
        int expectedValue
    )
    {
        // Arrange
        var expected = (GraphAdjacencyGenerationParticipation)expectedValue;

        // Act
        var actual = GraphAdjacencyMaintenance.ClassifyGeneration(generation, partial, cleaning);

        // Assert
        Assert.Equal(expected, actual);
    }

    /// <summary>Verifies online phase consumes only its committed predecessor.</summary>
    [Theory]
    [InlineData((int)GraphOnlineRebuildStage.Capturing, (int)GraphRebuildPhaseKind.Build, true)]
    [InlineData((int)GraphOnlineRebuildStage.Built, (int)GraphRebuildPhaseKind.Build, false)]
    [InlineData((int)GraphOnlineRebuildStage.Capturing, (int)GraphRebuildPhaseKind.Activate, false)]
    [InlineData((int)GraphOnlineRebuildStage.Built, (int)GraphRebuildPhaseKind.Activate, true)]
    [InlineData((int)GraphOnlineRebuildStage.Activated, (int)GraphRebuildPhaseKind.Cleanup, true)]
    [InlineData((int)GraphOnlineRebuildStage.Cleaning, (int)GraphRebuildPhaseKind.Cleanup, true)]
    [InlineData((int)GraphOnlineRebuildStage.Built, (int)GraphRebuildPhaseKind.Cleanup, false)]
    [InlineData((int)GraphOnlineRebuildStage.Capturing, (int)GraphRebuildPhaseKind.Abort, true)]
    [InlineData((int)GraphOnlineRebuildStage.Built, (int)GraphRebuildPhaseKind.Abort, true)]
    [InlineData((int)GraphOnlineRebuildStage.Activated, (int)GraphRebuildPhaseKind.Abort, false)]
    [InlineData((int)GraphOnlineRebuildStage.Cleaned, (int)GraphRebuildPhaseKind.Cleanup, false)]
    [InlineData((int)GraphOnlineRebuildStage.Aborted, (int)GraphRebuildPhaseKind.Build, false)]
    public void AllowsOnlinePhase_OnlinePhase_ConsumesOnlyItsCommittedPredecessor(
        int stageValue,
        int phaseValue,
        bool expected
    )
    {
        // Arrange
        var stage = (GraphOnlineRebuildStage)stageValue;
        var replacement = stage is GraphOnlineRebuildStage.Activated
            or GraphOnlineRebuildStage.Cleaning
            or GraphOnlineRebuildStage.Cleaned;

        var target = stage is GraphOnlineRebuildStage.Capturing or GraphOnlineRebuildStage.Built;
        var state = new GraphOnlineRebuildObservation(
            true,
            2,
            1,
            stage,
            replacement
                ? 2UL
                : 1UL,
            target
                ? 2UL
                : null,
            new byte[32],
            1);

        // Act
        var allowed = GraphAdjacencyMaintenance.AllowsOnlinePhase(state, (GraphRebuildPhaseKind)phaseValue);

        // Assert
        Assert.Equal(expected, allowed);
    }

    /// <summary>Verifies online admission rejects foreign or incoherent ownership.</summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void AllowsOnlinePhase_OnlineAdmission_RejectsForeignOrIncoherentOwnership(
        bool matches,
        bool coherent
    )
    {
        // Arrange
        var state = new GraphOnlineRebuildObservation(
            matches,
            2,
            1,
            GraphOnlineRebuildStage.Built,
            coherent
                ? 1UL
                : 2UL,
            2,
            new byte[32],
            1);

        // Act
        var allowed = GraphAdjacencyMaintenance.AllowsOnlinePhase(state, GraphRebuildPhaseKind.Activate);

        // Assert
        Assert.False(allowed);
    }

    /// <summary>Verifies retiring node loses both incident directions before its map.</summary>
    [Theory]
    [InlineData(null, 3)]
    [InlineData("FromNode", 1)]
    [InlineData("ToNode", 2)]
    public async Task WithdrawNodeAsync_RetiringNodeLosesBothIncidentDirectionsBeforeIts_Map(
        string? failureAt,
        int entered
    )
    {
        // Arrange
        var probe = new Probe
        {
            FailureAt = failureAt,
            Failure = new InvalidOperationException(),
        };

        // Act
        var error = await Record.ExceptionAsync(async () => await GraphAdjacencyMaintenance.WithdrawNodeAsync(
            new NodeAdapter(probe),
            17,
            CancellationToken.None));

        // Assert
        Assert.Equal(entered, probe.Calls.Count);
        Assert.Equal(
            failureAt is null
                ? "node-map"
                : failureAt,
            probe.Calls[^1]);

        Assert.Same(
            failureAt is null
                ? null
                : probe.Failure,
            error);
    }

    private readonly struct NodeAdapter : IGraphAdjacencyNodeWithdrawal
    {
        private readonly Probe _probe;

        public NodeAdapter(
            Probe probe
        )
        {
            _probe = probe;
        }

        public ValueTask RemoveIncidentAsync(
            ulong node,
            string endpoint,
            CancellationToken cancellationToken
        )
        {
            Assert.Equal(17UL, node);
            _probe.Enter(endpoint, cancellationToken);

            return ValueTask.CompletedTask;
        }

        public ValueTask RemoveNodeMapAsync(
            ulong node,
            CancellationToken cancellationToken
        )
        {
            Assert.Equal(17UL, node);
            _probe.Enter("node-map", cancellationToken);

            return ValueTask.CompletedTask;
        }
    }

    private sealed class Probe
    {
        internal List<string> Calls { get; } = [];
        internal string? FailureAt { get; init; }
        internal Exception? Failure { get; init; }
        internal bool Present { get; init; } = true;
        internal bool ReferencesPreserved { get; set; } = true;

        public void Enter(
            string stage,
            CancellationToken cancellationToken
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls.Add(stage);

            if (stage == FailureAt)
            {
                throw Failure!;
            }
        }
    }

    private readonly struct OriginalAdapter
        : IGraphAdjacencyPublicationRows<int>, IGraphAdjacencyWithdrawalRows<int>
    {
        private readonly Probe _probe;

        public OriginalAdapter(
            Probe probe,
            bool named = true,
            int orientations = 2
        )
        {
            _probe = probe;
            IsMultigraph = named;
            OrientationCount = orientations;
        }

        public bool IsMultigraph { get; }

        public int OrientationCount { get; }

        public GraphAdjacencyPublishedRow ObserveInsertedRow(
            int result
        ) => new(result, GraphAdjacencyEffectProof.ExactProtectedStatement);

        public bool HasRole(
            GraphAdjacencyTableRole role
        ) => true;

        public Exception Failure(
            string message
        ) => new GraphMutationRejectedException(
            GraphMutationRejectionReason.StateInvariantViolation,
            message);

        public ValueTask<ulong> ResolveReferenceAsync(
            GraphAdjacencyTableRole role,
            int endpoint,
            CancellationToken cancellationToken
        )
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (role is GraphAdjacencyTableRole.CompactOriginal)
            {
                _probe.Enter("references", cancellationToken);
            }

            return ValueTask.FromResult(
                true switch
                {
                    _ when role is GraphAdjacencyTableRole.CompactOriginal => 11UL,
                    _ when endpoint == 0 => 12UL,
                    _ => 13UL,
                });
        }

        public ValueTask<int> InsertOwnerAsync(
            GraphAdjacencyOriginalReferences references,
            CancellationToken cancellationToken
        )
        {
            _probe.ReferencesPreserved &= references == new GraphAdjacencyOriginalReferences(11, 12, 13);
            _probe.Enter("owner", cancellationToken);

            return ValueTask.FromResult(1);
        }

        public ValueTask<int> InsertOrientationAsync(
            GraphAdjacencyOriginalReferences references,
            int orientation,
            CancellationToken cancellationToken
        )
        {
            _probe.ReferencesPreserved &= references == new GraphAdjacencyOriginalReferences(11, 12, 13);
            _probe.Enter("arc" + orientation, cancellationToken);

            return ValueTask.FromResult(1);
        }

        public ValueTask<GraphAdjacencyContributionEvidence> ReadContributionAsync(
            GraphAdjacencyOriginalReferences references,
            GraphAdjacencyContributionEvidence published,
            CancellationToken cancellationToken
        )
        {
            _probe.Enter("verify", cancellationToken);

            return ValueTask.FromResult(published);
        }

        public ValueTask<GraphAdjacencyWithdrawal<int>> ReadAddressAsync(
            bool retiring,
            CancellationToken cancellationToken
        )
        {
            _probe.Enter("before", cancellationToken);

            return ValueTask.FromResult(new GraphAdjacencyWithdrawal<int>(_probe.Present, 42));
        }

        public ValueTask<bool> OwnerExistsAsync(
            int state,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult(true);

        public ValueTask<GraphAdjacencyContributionProof> ReadOrientationsAsync(
            int state,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult(
            new GraphAdjacencyContributionProof(
                OrientationCount,
                new GraphAdjacencyContributionEvidence(true, OrientationCount, (1U << OrientationCount) - 1)));

        public bool HasOriginalMap(
            int state
        ) => true;

        public ValueTask<bool> MapReferencedAsync(
            int state,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult(false);

        public ValueTask<GraphAdjacencyDeleteEvidence> DeleteAsync(
            int state,
            GraphAdjacencyTableRole role,
            bool observeAbsence,
            CancellationToken cancellationToken
        )
        {
            Assert.Equal(42, state);
            _probe.Enter(
                role switch
                {
                    GraphAdjacencyTableRole.CompactOriginal => "remove-map",
                    GraphAdjacencyTableRole.MultiOwner => "remove-owner",
                    _ => "remove-arcs",
                },
                cancellationToken);

            return ValueTask.FromResult(
                new GraphAdjacencyDeleteEvidence(
                    role is GraphAdjacencyTableRole.MultiArc or GraphAdjacencyTableRole.SimpleArc
                        ? OrientationCount
                        : 1,
                    GraphAdjacencyEffectProof.Readback));
        }
    }

    private readonly struct RetirementAdapter : IGraphAdjacencyRetirementRows
    {
        private readonly List<string> _calls;
        private readonly bool _setBased;

        public RetirementAdapter(
            List<string> calls,
            bool setBased
        )
        {
            _calls = calls;
            _setBased = setBased;
        }

        public bool HasRole(
            GraphAdjacencyTableRole role
        ) => true;

        public ValueTask<GraphAdjacencyFenceEvidence> WithdrawScopeFencesAsync(
            CancellationToken cancellationToken
        )
        {
            _calls.Add("fences");

            return ValueTask.FromResult(new GraphAdjacencyFenceEvidence(true, 1, GraphAdjacencyEffectProof.Readback));
        }

        public ValueTask<bool> TryClearDerivedRowsAsync(
            CancellationToken cancellationToken
        )
        {
            _calls.Add("batch");

            return ValueTask.FromResult(_setBased);
        }

        public ValueTask<GraphAdjacencyDeleteEvidence> DeleteRoleAsync(
            GraphAdjacencyTableRole role,
            bool observeAbsence,
            CancellationToken cancellationToken
        )
        {
            _calls.Add(role.ToString());

            return ValueTask.FromResult(new GraphAdjacencyDeleteEvidence(1, GraphAdjacencyEffectProof.Readback));
        }

        public Exception Failure(
            string message
        ) => new InvalidOperationException(message);
    }
}
