namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostDomainProtectionTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Separates successful B/C observations from the native whole-transaction stale-snapshot abort.</summary>
    [Theory]
    [MemberData(nameof(SnapshotCases))]
    public async Task AcquireAsync_SnapshotAndCurrentOwner_FollowTheActualExplicitHostIsolationProfile(
        string target,
        string profile
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);

        if (profile is not "inherited-stale")
        {
            // WHY: Only this owned fixture selects its explicit Host profile, before BEGIN.
            // Product Graph code never changes the caller's native isolation/session defaults.
            await MySqlTestSessionFacts.ApplySnapshotProfileAsync(
                context,
                profile is not "off-stale",
                cancellationToken);
        }

        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var hostIsolation = host.GetDbTransaction()
            .IsolationLevel;

        var variables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        await using (var command = context
            .Database
            .GetDbConnection()
            .CreateCommand())
        {
            command.Transaction = host.GetDbTransaction();
            command.CommandText = """
            SHOW VARIABLES
            WHERE Variable_name IN ('innodb_snapshot_isolation','transaction_isolation','tx_isolation')
            """;

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);

            while (await reader.ReadAsync(cancellationToken))
            {
                variables.Add(reader.GetString(0), reader.GetString(1));
                _output.WriteLine("Native session {0}={1}", reader.GetString(0), reader.GetString(1));
            }
        }

        var nativeSnapshot = variables.GetValueOrDefault("innodb_snapshot_isolation");
        var snapshotIsolation = nativeSnapshot is "ON" or "1";
        var changed = profile is not "on-unchanged";
        var snapshotRevision = await context
            .Set<Owner>()
            .Where(row => row.Id == 7)
            .Select(row => row.Revision)
            .SingleAsync(cancellationToken);

        if (changed)
        {
            await using var writer = database.CreateContext();
            await writer.Database.ExecuteSqlRawAsync(
                "UPDATE `HostProofOwners` SET `Revision` = 1 WHERE `Id` = 7",
                cancellationToken);

            await writer.Database.ExecuteSqlRawAsync(
                "INSERT INTO `HostProofRules` (`Id`,`DomainId`,`NodeId`,`Enabled`) VALUES (101,7,11,1)",
                cancellationToken);
        }

        var binding = GraphBinding.Create(context, typeof(HostGraph));
        var execution = new GraphExecutionScope(
            binding.QueryOptions with { MaxRetainedSearchStates = 1000 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var observation = database.Probe.Observe();
        MySqlGraphHostDomainProtection? protection = null;
        object? snapshot = null;
        object? current = null;
        bool? snapshotParticipation = null;

        // Act
        var primary = await Record.ExceptionAsync(async () =>
        {
            protection = await MySqlGraphHostDomainProtection.AcquireAsync(
                scope,
                [Request(binding)],
                cancellationToken);
        });

        if (primary is not null)
        {
            await scope.CompensateAsync(primary, cancellationToken);
        }
        else if (protection is not null)
        {
            var witness = protection.Witnesses[0];
            snapshot = witness.SnapshotVersion;
            current = witness.CurrentVersion;
            snapshotParticipation = witness.SnapshotParticipation[0];
            protection.Validate();
            await scope.CompleteAsync(cancellationToken);
        }

        var gatesReleasedBeforeDisposal = facts.GatesReleased;
        var cleanup = facts.CleanupFailures.ToArray();
        var anchored = database
            .Probe
            .Commands
            .Where(command => command.Sql.Contains("EXISTS", StringComparison.Ordinal)
                && command.Sql.Contains("HostProofOwners", StringComparison.Ordinal)
                && !command.Sql.Contains("FOR UPDATE", StringComparison.Ordinal))
            .ToArray();

        protection?.Dispose();

        // WHY: The Act phase deliberately closes scope before _output.WriteLine( and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        _output.WriteLine(
            "Profile={0}; primary={1}; native={2}; finalActive={3}; cleanupCount={4}",
            profile,
            primary?.GetType()
                .Name
            ?? "none",
            primary is MySqlException native
                ? native.Number.ToString(CultureInfo.InvariantCulture)
                : "none",
            facts.FinalTransactionActive?.ToString() ?? "unknown",
            cleanup.Length);

        // Assert
        Assert.Equal(database.Target.IsMariaDb, nativeSnapshot is not null);

        if (nativeSnapshot is not null)
        {
            Assert.Contains(nativeSnapshot, s_expectedStringOnoff10);
        }

        Assert.Equal(IsolationLevel.RepeatableRead, hostIsolation);
        Assert.Equal(0L, snapshotRevision);
        Assert.False(gatesReleasedBeforeDisposal);
        Assert.True(facts.GatesReleased);
        Assert.Equal<Exception>(cleanup, facts.CleanupFailures);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);

        if (profile is not "inherited-stale")
        {
            Assert.Equal(database.Target.IsMariaDb && profile is not "off-stale", snapshotIsolation);
        }

        if (snapshotIsolation && changed)
        {
            Assert.Equal(
                1020,
                Assert.IsType<MySqlException>(primary)
                    .Number);

            Assert.Same(primary, facts.PrimaryFailure);
            Assert.Null(protection);
            Assert.Null(snapshot);
            Assert.Null(current);
            Assert.Empty(anchored);
            Assert.False(facts.FinalTransactionActive);
            Assert.True(facts.FinalIdentityVerified);
            Assert.True(facts.CloseCompleted);
            Assert.False(facts.ProtectionEstablished);
            Assert.False(facts.MarkerCreationAttempted);
            Assert.False(facts.MarkerCreated);
            Assert.False(facts.MarkerRolledBack);
            Assert.False(facts.MarkerReleased);
            Assert.False(facts.HasQualifiedRollbackMarker);
            Assert.Empty(cleanup);
        }
        else
        {
            Assert.Null(primary);
            Assert.NotNull(protection);
            Assert.Equal(0L, snapshot);
            Assert.Equal(
                changed
                    ? 1L
                    : 0L,
                current);

            Assert.False(snapshotParticipation);
            Assert.Single(anchored);
            Assert.True(facts.FinalTransactionActive);
            Assert.Empty(cleanup);
        }
    }

    /// <summary>Does not confuse an ordinary read of prior own writes with a historical completeness proof.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AcquireAsync_OrdinarySnapshot_ObservesOwnPriorWritesWithoutMintingAHistoryCertificate(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            "UPDATE `HostProofOwners` SET `Revision` = 2 WHERE `Id` = 7",
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(HostGraph));
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);

        // Act
        using var protection = await MySqlGraphHostDomainProtection.AcquireAsync(
            scope,
            [Request(binding)],
            cancellationToken);

        var snapshot = protection.Witnesses[0].SnapshotVersion;
        var current = protection.Witnesses[0].CurrentVersion;
        await scope.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(2L, snapshot);
        Assert.Equal(2L, current);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.Null(facts.PrimaryFailure);
    }

    /// <summary>Rejects weaker native isolation before treating an empty result as protected absence.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AcquireAsync_ReadCommitted_DoesNotQualifyTheNativeEmptyRangeBarrier(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(HostGraph));
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var protection = await MySqlGraphHostDomainProtection.AcquireAsync(
                scope,
                [Request(binding)],
                cancellationToken);
        });

        await scope.CompensateAsync(
            failure ?? new InvalidOperationException("Expected native rejection."),
            cancellationToken);

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Same(failure, facts.PrimaryFailure);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.False(facts.ProtectionEstablished);
        Assert.False(facts.MarkerCreationAttempted);
        Assert.False(facts.MarkerCreated);
        Assert.False(facts.MarkerRolledBack);
        Assert.False(facts.MarkerReleased);
        Assert.False(facts.HasQualifiedRollbackMarker);
        Assert.True(facts.FinalTransactionActive);
        Assert.True(facts.FinalIdentityVerified);
        Assert.Empty(facts.CleanupFailures);
    }

    /// <summary>Does not initialize missing mapped proof owners as a side effect of reading.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AcquireAsync_MissingProofOwner_IsAnInvariantFailureAndNeverReadRepair(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(HostGraph));
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var protection = await MySqlGraphHostDomainProtection.AcquireAsync(
                scope,
                [Request(binding, 404)],
                cancellationToken);
        });

        await scope.CompensateAsync(
            failure ?? new InvalidOperationException("Expected missing owner."),
            cancellationToken);

        // WHY: The Act phase deliberately closes scope before var missing = await context and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var missing = await context
            .Set<Owner>()
            .AnyAsync(row => row.Id == 404, cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.False(missing);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.Empty(facts.CleanupFailures);
    }
}
