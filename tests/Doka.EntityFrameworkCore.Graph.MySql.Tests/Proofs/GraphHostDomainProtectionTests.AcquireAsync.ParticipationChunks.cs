namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostDomainProtectionTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Publishes a complete bounded cohort or preserves failure without a partly merged witness.</summary>
    [Theory]
    [MemberData(nameof(ParticipationChunkCases))]
    public async Task AcquireAsync_ParticipationChunks_KeepEachProofAnchorAndNeverPublishPartialObservations(
        string target,
        string mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        const int count = 70;
        var (expected, nodes, rules) = ParticipationSeed(count);
        await using (var seed = database.CreateContext())
        await using (var connection = new MySqlConnection(
            seed.Database.GetDbConnection()
                .ConnectionString))
        {
            await connection.OpenAsync(cancellationToken);
            await ExecuteAsync(connection, nodes, cancellationToken);
            await ExecuteAsync(connection, rules, cancellationToken);
        }

        var fault = new ParticipationChunkFault(mode);
        await using var context = database.CreateContext(interceptor: fault);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(HostGraph));
        var proof = binding.Descriptor.HostReadProofs.Single();
        var source = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.HostNode);
        var addresses = new MySqlGraphHostDomainProtection.SourceAddress[count];

        for (var index = 0; index < addresses.Length; index++)
        {
            addresses[index] = new MySqlGraphHostDomainProtection.SourceAddress(source, [1000L + index]);
        }

        var request = new MySqlGraphHostDomainProtection.DomainRequest(
            binding,
            proof,
            GraphInstanceKey.Of(7L),
            addresses);

        var execution = new GraphExecutionScope(
            binding.QueryOptions with { MaxRetainedSearchStates = 1000 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        fault.RecordEffect = facts.RecordPossibleEffect;
        fault.Armed = true;
        MySqlGraphHostDomainProtection? protection = null;
        bool[]? participation = null;
        object? snapshot = null;
        object? current = null;

        // Act
        var primary = await Record.ExceptionAsync(async () =>
        {
            protection = await MySqlGraphHostDomainProtection.AcquireAsync(scope, [request], cancellationToken);
        });

        if (protection is not null)
        {
            participation = protection
                .Witnesses[0]
                .SnapshotParticipation

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray();

            snapshot = protection.Witnesses[0].SnapshotVersion;
            current = protection.Witnesses[0].CurrentVersion;
            protection.Dispose();
        }

        if (primary is not null)
        {
            await scope.CompensateAsync(primary, cancellationToken);
        }
        else
        {
            await scope.CompleteAsync(cancellationToken);
        }

        // WHY: The Act phase deliberately closes scope before var restored = await context and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var restored = await context
            .Set<Owner>()
            .Where(row => row.Id == 7)
            .Select(row => row.Revision)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(2, fault.Snapshots);
        Assert.Equal(0L, restored);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(mode is "anchor-change", facts.EffectsMayHaveDispatched);

        if (mode is "none")
        {
            Assert.Null(primary);
            Assert.NotNull(protection);
            Assert.Equal(expected, Assert.IsType<bool[]>(participation));
            Assert.Equal(0L, snapshot);
            Assert.Equal(0L, current);
        }
        else
        {
            Assert.Null(protection);
            Assert.Null(participation);
            Assert.Same(primary, facts.PrimaryFailure);

            if (mode is "later-fault")
            {
                Assert.Same(fault.LaterFailure, primary);
            }
            else
            {
                Assert.Equal(
                    GraphMutationRejectionReason.StateInvariantViolation,
                    Assert.IsType<GraphMutationRejectedException>(primary)
                        .Reason);

                Assert.True(facts.MarkerRolledBack);
            }
        }
    }

    /// <summary>Preserves native read failures when independent disposal fails before any witness.</summary>
    [Theory]
    [MemberData(nameof(ReaderStageCases))]
    public async Task AcquireAsync_DomainReadAnd_DisposeFaultsKeepTheOriginalPrimaryAndRecordOrderedCleanup(
        string target,
        string stage
    )
    {
        // Arrange
        var cleanupCancellationToken = TestContext.Current.CancellationToken;
        using var provided = CancellationTokenSource.CreateLinkedTokenSource(cleanupCancellationToken);
        var cancellationToken = provided.Token;
        await using var database = await CreateDatabaseAsync(target, cleanupCancellationToken);
        var readFailure = new InvalidOperationException("Injected catalog read failure.");
        var cleanupFailure = new IOException("Injected independent catalog reader disposal failure.");
        var prefix = stage switch
        {
            "catalog" => "SELECT r.positionId, c.COLUMN_TYPE",
            "owner" => "SELECT `Id`, `Revision` FROM `HostProofOwners`",
            "range" => "SELECT `Id` FROM `HostProofBarriers`",
            _ => throw new ArgumentException("Unknown native reader stage.", nameof(stage)),
        };

        var fault = new CatalogReaderFault(
            readFailure,
            cleanupFailure,
            prefix,
            cancelAfterNativeRead: stage is "range"
                ? provided
                : null);

        await using var context = database.CreateContext(interceptor: fault);
        await using var host = await context.Database.BeginTransactionAsync(cleanupCancellationToken);
        var binding = GraphBinding.Create(context, typeof(HostGraph));
        var execution = new GraphExecutionScope(
            binding.QueryOptions with { MaxRetainedSearchStates = 1000 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        fault.Armed = true;
        MySqlGraphHostDomainProtection? protection = null;

        // Act
        var primary = await Record.ExceptionAsync(async () =>
        {
            protection = await MySqlGraphHostDomainProtection.AcquireAsync(
                scope,
                [Request(binding)],
                cancellationToken);
        });

        var recorded = facts.CleanupFailures.ToArray();
        await scope.CompensateAsync(
            primary ?? new InvalidOperationException("Expected injected catalog failure."),
            cleanupCancellationToken);

        // WHY: The Act phase deliberately closes scope before await using var probe = context and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        await using var probe = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        probe.Transaction = host.GetDbTransaction();
        probe.CommandText = "SELECT 1";
        var native = await probe.ExecuteScalarAsync(cleanupCancellationToken);

        // Assert
        // WHY: All three producers consume the genuine reader; only EF cleanup uses the wrapper.
        Assert.Same(primary, facts.PrimaryFailure);
        Assert.NotSame(readFailure, primary);
        Assert.Equal(0, fault.Reader?.ManagedReadCalls);
        Assert.Equal(stage is "range", provided.IsCancellationRequested);

        if (stage is "range")
        {
            Assert.Equal(
                cancellationToken,
                Assert.IsType<OperationCanceledException>(primary, exactMatch: false)
                    .CancellationToken);

            Assert.Same(cleanupFailure, Assert.Single(recorded));
        }
        else
        {
            Assert.Same(cleanupFailure, primary);
            Assert.Empty(recorded);
        }

        Assert.Null(protection);
        Assert.True(fault.Reader is { InnerDisposed: true });
        Assert.Equal(1, Convert.ToInt32(native, CultureInfo.InvariantCulture));
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.GatesReleased);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static (bool[] Expected, string Nodes, string Rules) ParticipationSeed(
        int count
    )
    {
        var expected = new bool[count];
        var nodes = new StringBuilder("INSERT INTO `HostProofNodes` (`Id`,`DomainId`) VALUES ");
        var rules = new StringBuilder("INSERT INTO `HostProofRules` (`Id`,`DomainId`,`NodeId`,`Enabled`) VALUES ");

        for (var index = 0; index < count; index++)
        {
            if (index > 0)
            {
                nodes.Append(',');
            }

            nodes
                .Append('(')
                .Append(1000 + index)
                .Append(",7)");

            expected[index] = index % 2 == 0;

            if (expected[index])
            {
                if (index > 0)
                {
                    rules.Append(',');
                }

                rules
                    .Append('(')
                    .Append(2000 + index)
                    .Append(",7,")
                    .Append(1000 + index)
                    .Append(",1)");
            }
        }

        return (expected, nodes.ToString(), rules.ToString());
    }
}
