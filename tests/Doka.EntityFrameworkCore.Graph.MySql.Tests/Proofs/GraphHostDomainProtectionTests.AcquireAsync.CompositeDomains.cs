namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostDomainProtectionTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Preserves the correlation of every mapped coordinate when protecting multiple domains.</summary>
    [Theory]
    [MemberData(nameof(CompositeCases))]
    public async Task AcquireAsync_CompositeDomains_KeepFullTuplesAndIndependentConsumedLocators(
        string target,
        bool literal
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => ConfigureComposite(model, literal),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        // WHY: The literal tenant projection requires an actual owner Id alternate key. Keep
        // that branch legal while the mapped branch retains equal Ids across distinct tenants.
        var secondId = literal
            ? 9L
            : 7L;

        var secondDomain = new Domain(2, secondId);

        await using (var seed = database.CreateContext())
        {
            await using var connection = new MySqlConnection(
                seed.Database.GetDbConnection()
                    .ConnectionString);

            await connection.OpenAsync(cancellationToken);
            await ExecuteAsync(
                connection,
                $$"""
                INSERT INTO `CompositeOwners` (`TenantId`,`Id`,`Revision`,`Incarnation`)
                VALUES
                (1,7,17,UNHEX('01010101010101010101010101010101')),(2,
                {{secondId.ToString(CultureInfo.InvariantCulture)}},27,
                UNHEX('02020202020202020202020202020202')),(1,8,18,
                UNHEX('03030303030303030303030303030303'))
                """,
                cancellationToken);

            await ExecuteAsync(
                connection,
                $$"""
                INSERT INTO `CompositeNodes` (`Id`,`TenantId`,`GraphId`,`Enabled`)
                VALUES (11,1,7,1),(21,2,7,{{(literal
                    ? "1)"
                    : "0)")}}
                """,
                cancellationToken);
        }

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(CompositeGraph));
        var proof = binding.Descriptor.HostReadProofs.Single();
        var source = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.HostNode);
        var requests = new[]
        {
            new MySqlGraphHostDomainProtection.DomainRequest(
                binding,
                proof,
                GraphInstanceKey.Of(new Domain(1, 7)),
                [new MySqlGraphHostDomainProtection.SourceAddress(source, [11L])]),
            new MySqlGraphHostDomainProtection.DomainRequest(
                binding,
                proof,
                GraphInstanceKey.Of(secondDomain),
                [new MySqlGraphHostDomainProtection.SourceAddress(source, [21L])]),
        };

        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);

        // Act
        using var protection = await MySqlGraphHostDomainProtection.AcquireAsync(scope, requests, cancellationToken);
        var versions = protection
            .Witnesses
            .Select(witness => witness.CurrentVersion)
            .ToArray();

        var participation = protection
            .Witnesses
            .Select(witness => witness.SnapshotParticipation[0])
            .ToArray();

        var domains = protection
            .Witnesses
            .Select(witness => witness.Request.DomainKey.UntypedValue)
            .ToArray();

        await scope.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal([17L, 27L], versions);
        Assert.Equal(s_expectedBoolTrueFalse, participation);
        Assert.Equal([new Domain(1, 7), secondDomain], domains);
        Assert.Equal(literal, source.GraphKey is { Components: var components } && components[0].Literal is not null);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Resolves each actual private address but refuses to invent its missing initialized lifetime.</summary>
    [Theory]
    [MemberData(nameof(PrivateOwnerCases))]
    public async Task AcquireAsync_EveryPrivateComponent_FormRequiresRealInitializationAndNeverRepairsOnRead(
        string target,
        string mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => ConfigurePrivate(model, mode),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();

        await using (var connection = new MySqlConnection(
            context.Database.GetDbConnection()
                .ConnectionString))
        {
            await connection.OpenAsync(cancellationToken);
            await ExecuteAsync(
                connection,
                """
                INSERT INTO `HostProofOwners` (`Id`,`Revision`,`Incarnation`)
                VALUES (7,0,UNHEX('01010101010101010101010101010101'))
                """,
                cancellationToken);

            await ExecuteAsync(
                connection,
                "INSERT INTO `HostProofNodes` (`Id`,`DomainId`) VALUES (11,7)",
                cancellationToken);
        }

        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(PrivateHostGraph));
        var proof = binding.Descriptor.HostReadProofs.Single();
        var privateOwners = new[] { proof.VersionOwner, proof.IncarnationOwner }
            .OfType<GraphHostReadProofComponentDescriptor>()
            .Where(component => component.PrivateProofs is not null)
            .Select(component => GraphConstraintReconciler.ProofEntityName(
                binding.Descriptor.Identity,
                component.SourcePath))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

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
            failure ?? new InvalidOperationException("Expected uninitialized storage."),
            cancellationToken);

        // WHY: The Act phase deliberately closes scope before var counts = new int[privateOwners.Length]; and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var counts = new int[privateOwners.Length];

        for (var index = 0; index < privateOwners.Length; index++)
        {
            var metadata = context.Model.FindEntityType(privateOwners[index])
                ?? throw new InvalidOperationException("The selected private owner is absent from the actual model.");

            var root = MySqlGraphSourceQuery.Root(context, metadata);
            var row = Expression.Parameter(root.ElementType, "owner");
            counts[index] = await MySqlGraphSourceQuery
                .Select<int>(root, Expression.Lambda(Expression.Constant(1), row))
                .CountAsync(cancellationToken);
        }

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.NotEmpty(privateOwners);
        Assert.All(counts, count => Assert.Equal(0, count));
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.MarkerRolledBack);
        Assert.Empty(facts.CleanupFailures);
    }

    /// <summary>Rejects a changed physical declaration before returning any usable domain observation.</summary>
    [Theory]
    [MemberData(nameof(FacetDriftCases))]
    public async Task AcquireAsync_ActualConsumedColumnDrift_IsRejectedBeforeAWitnessOrPrivateEffect(
        string target,
        string change
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        var sql = change switch
        {
            "owner-sign" => "ALTER TABLE `HostProofOwners` MODIFY `Revision` BIGINT UNSIGNED NOT NULL",
            "owner-width" => "ALTER TABLE `HostProofOwners` MODIFY `Incarnation` BINARY(17) NOT NULL",
            "dependency-width" => "ALTER TABLE `HostProofBarriers` MODIFY `DomainId` SMALLINT NOT NULL",
            "dependency-null" => "ALTER TABLE `HostProofBarriers` MODIFY `DomainId` BIGINT NULL",
            "missing" => "ALTER TABLE `HostProofBarriers` DROP COLUMN `DomainId`",
            _ => throw new ArgumentException("Unknown native facet drift case.", nameof(change)),
        };

        await context.Database.ExecuteSqlRawAsync(sql, cancellationToken);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(HostGraph));
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var protection = await MySqlGraphHostDomainProtection.AcquireAsync(
                scope,
                [Request(binding)],
                cancellationToken);
        });

        await scope.CompensateAsync(
            failure ?? new InvalidOperationException("Expected physical facet rejection."),
            cancellationToken);

        var proofReads = database
            .Probe
            .Commands
            .Where(command => command.Sql.StartsWith("SELECT `Revision`", StringComparison.Ordinal)
                || command.Sql.StartsWith("SELECT `Incarnation`", StringComparison.Ordinal)
                || command.Sql.StartsWith("SELECT `Id`, `Revision`", StringComparison.Ordinal)
                || command.Sql.StartsWith("SELECT `Id`, `Incarnation`", StringComparison.Ordinal))
            .ToArray();

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Same(failure, facts.PrimaryFailure);
        Assert.Empty(proofReads);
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
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Uses genuine catalog values while preserving its Host cleanup owner and actual cancellation.</summary>
    [Theory]
    [MemberData(nameof(CatalogFaultCases))]
    public async Task AcquireAsync_CatalogNativeProjection_IgnoresManagedReadsAndPreservesRealCleanupFailures(
        string target,
        bool cancel
    )
    {
        // Arrange
        var cleanupCancellationToken = TestContext.Current.CancellationToken;
        using var provided = CancellationTokenSource.CreateLinkedTokenSource(cleanupCancellationToken);
        var cancellationToken = provided.Token;
        await using var database = await CreateDatabaseAsync(target, cleanupCancellationToken);
        var managedReadFailure = new InvalidOperationException("A managed wrapper cannot supply catalog values.");
        var cleanupFailure = new IOException("Injected independent catalog reader disposal failure.");
        var fault = new CatalogReaderFault(
            managedReadFailure,
            cleanupFailure,
            cancelAfterNativeRead: cancel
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
            primary ?? new InvalidOperationException("Expected actual catalog failure."),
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
        Assert.Same(primary, facts.PrimaryFailure);
        Assert.NotSame(managedReadFailure, primary);
        Assert.Null(protection);
        Assert.True(fault.Reader is { InnerDisposed: true, ManagedReadCalls: 0 });
        Assert.Equal(cancel, provided.IsCancellationRequested);
        Assert.Equal(1, Convert.ToInt32(native, CultureInfo.InvariantCulture));
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.False(facts.ProtectionEstablished);
        Assert.False(facts.MarkerCreationAttempted);
        Assert.True(facts.FinalTransactionActive);
        Assert.True(facts.GatesReleased);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);

        if (cancel)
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
    }
}
