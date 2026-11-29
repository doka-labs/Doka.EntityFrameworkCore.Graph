namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Verifies extended mutations against independent authoritative native rows.</summary>
public sealed class GraphExtendedEdgeMutationTests
{
    private static readonly string[] s_expectedStringFirstSecond = ["first", "second"];

    private static readonly GraphData<Values> s_data = new("extended.data");
    private readonly GraphDatabaseFixture _fixture;

    public GraphExtendedEdgeMutationTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Uses native equality for no-ops and updates only the explicitly selected mapped field.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReplaceAsync_Data_ChangesUseNativeEqualityAndSelectedAssignments(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(host, cancellationToken);

        // WHY: Preserve the SQL fixture's accented value while keeping its raw-string source ASCII-only.
        await host.Database.ExecuteSqlRawAsync(
            $$"""
            INSERT INTO `ExtendedEdges` (`Id`,`GraphId`,`FromId`,`ToId`,`Payload`,`Amount`)
            VALUES (80,7,1,2,'Caf{{"\u00E9"}}',9)
            """,
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var edge = host
            .Graph<ExtendedGraph>()
            .InGraph(7L)
            .Mutations()
            .Edge(80L)
            .WithData(s_data);

        var callbackCount = 0;
        using var observation = database.Probe.Observe();

        // Act
        var unchanged = await edge.ReplaceAsync(new Values("CAFE", 9), cancellationToken);
        var changed = await edge.UpdateAsync(
            changes =>
            {
                callbackCount++;

                return changes.Set(value => value.Amount, 12L);
            },
            cancellationToken);

        var actual = await host
            .Set<ExtendedEdge>()
            .Select(row => new
            {
                row.Payload,
                row.Amount,
            })
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Unchanged, unchanged.Outcome);
        Assert.Equal(GraphChangeOutcome.Changed, changed.Outcome);
        Assert.Equal("Caf\u00e9", actual.Payload);
        Assert.Equal(12, actual.Amount);
        Assert.Equal(1, callbackCount);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Single(
            database.Probe.Commands,
            command => command.Sql.StartsWith(
                "UPDATE `ExtendedEdges`",
                StringComparison.Ordinal));
    }

    /// <summary>Captures every mapped optional input getter exactly once before applying the simple bulk.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteAsync_TypedBulk_EvaluatesOptionalAssignmentGettersOnce(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            GraphLocalEdgeMutationTests.Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var values = new GraphLocalEdgeMutationTests.OptionalValues(2);
        var source = new[]
        {
            new GraphDataInput<EdgeInput<long>, GraphLocalEdgeMutationTests.OptionalValues>(
                new EdgeInput<long>(1, 2),
                GraphValue.Specified(values)),
        };

        var operation = host
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(7L)
            .Mutations()
            .WithData(GraphLocalEdgeMutationTests.OptionalData)
            .AddEdges(source);

        // Act
        var receipt = await operation.ExecuteAsync(cancellationToken);
        var actual = await host
            .Set<NativeEdge>()
            .Select(row => new
            {
                row.Payload,
                row.TenantId,
            })
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(1, receipt.Added);
        Assert.Equal(1, values.PayloadReads);
        Assert.Equal(1, values.TenantReads);
        Assert.Equal("value", actual.Payload);
        Assert.Equal(0, actual.TenantId);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Verifies physical data after source-filter withdrawal while retaining the Host original.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task UpdateAsync_DataWithdrawal_RetainsThePhysicalOriginalAndRemovesGraphParticipation(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(host, cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            """INSERT INTO `ExtendedEdges` (`Id`,`GraphId`,`FromId`,`ToId`) VALUES (80,7,1,2)""",
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var writer = host
            .Graph<FilteredGraph>()
            .InGraph(7L)
            .Mutations();

        // Act
        var changed = await writer
            .Edge(80L)
            .WithData(s_data)
            .UpdateAsync(
                changes => changes.Set(value => value.Amount, -1L),
                cancellationToken);

        var absent = await writer
            .Edge(80L)
            .RemoveAsync(cancellationToken);

        var actual = await host
            .Set<ExtendedEdge>()
            .Select(row => row.Amount)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Changed, changed.Outcome);
        Assert.Equal(GraphRemoveOutcome.AlreadyAbsent, absent.Outcome);
        Assert.Equal(-1, actual);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Returns independent native generated originals even when all endpoints are identical.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CreateEdgeAsync_GeneratedEdges_ReturnExactNativeIdentities(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var writer = host
            .Graph<ExtendedGraph>()
            .InGraph(7L)
            .Mutations()
            .WithData(s_data);

        using var observation = database.Probe.Observe();

        // Act
        var first = await writer.CreateEdgeAsync(new EdgeInput<long>(1, 2), new Values("first", 11), cancellationToken);
        var second =
            await writer.CreateEdgeAsync(new EdgeInput<long>(1, 2), new Values("second", 22), cancellationToken);

        var actual = await host
            .Set<ExtendedEdge>()
            .OrderBy(row => row.Id)
            .Select(row => new
            {
                row.Id,
                row.Payload,
                row.Amount,
            })
            .ToListAsync(cancellationToken);

        // Assert
        Assert.NotEqual(first.Key, second.Key);
        Assert.Equal(new[] { first.Key, second.Key }, actual.Select(row => row.Id));
        Assert.Equal(s_expectedStringFirstSecond, actual.Select(row => row.Payload));
        Assert.Equal(new long[] { 11, 22 }, actual.Select(row => row.Amount));
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>Attributes the original despite a stale session identity and a trigger's generated insert.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CreateEdgeAsync_GeneratedIdentity_IsNotTakenFromAStaleSessionOrTriggerInsert(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(host, cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE `GeneratedAudit` (`Id` BIGINT NOT NULL AUTO_INCREMENT,`OriginalId` BIGINT NOT NULL,
            PRIMARY KEY (`Id`)) ENGINE=InnoDB AUTO_INCREMENT=900
            """,
            cancellationToken);

        await host.Database.ExecuteSqlRawAsync(
            """
            CREATE TRIGGER `GeneratedAuditAfterInsert` AFTER INSERT ON `ExtendedEdges` FOR EACH ROW INSERT
            INTO `GeneratedAudit` (`OriginalId`) VALUES (NEW.`Id`)
            """,
            cancellationToken);

        await host.Database.ExecuteSqlRawAsync("DO LAST_INSERT_ID(777)", cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var writer = host
            .Graph<ExtendedGraph>()
            .InGraph(7L)
            .Mutations()
            .WithData(s_data);

        using var observed = database.Probe.Observe();

        // Act
        var created =
            await writer.CreateEdgeAsync(new EdgeInput<long>(1, 2), new Values("generated", 11), cancellationToken);

        var actual = await host
            .Set<ExtendedEdge>()
            .Select(row => row.Id)
            .SingleAsync(cancellationToken);

        var audit = await host
            .Database
            .SqlQueryRaw<long>("SELECT `OriginalId` AS `Value` FROM `GeneratedAudit`")
            .SingleAsync(cancellationToken);

        var auditId = await host
            .Database
            .SqlQueryRaw<long>("SELECT `Id` AS `Value` FROM `GeneratedAudit`")
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(actual, created.Key);
        Assert.Equal(actual, audit);
        Assert.Equal(900, auditId);
        Assert.NotEqual(777, actual);
        Assert.NotEqual(auditId, actual);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Preserves the old original when the replacement fails its required endpoint check.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReplaceWithNewAsync_ReplacementFailure_RollsBackTheCompleteExchange(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(host, cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            """INSERT INTO `ExtendedEdges` (`Id`,`GraphId`,`FromId`,`ToId`) VALUES (80,7,1,2)""",
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var edge = host
            .Graph<ExtendedGraph>()
            .InGraph(7L)
            .Mutations()
            .Edge(80L);

        // Act
        var failure =
            await Record.ExceptionAsync(() => edge.ReplaceWithNewAsync(new EdgeInput<long>(2, 999), cancellationToken));

        var actual = await host
            .Set<ExtendedEdge>()
            .Select(row => new
            {
                row.Id,
                row.FromId,
                row.ToId,
            })
            .ToListAsync(cancellationToken);

        // Assert
        Assert.IsType<GraphReferenceException>(failure);
        var original = Assert.Single(actual);
        Assert.Equal(80, original.Id);
        Assert.Equal(1, original.FromId);
        Assert.Equal(2, original.ToId);
        Assert.NotNull(host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Correlates returned identities with their input's stored payload rather than batch order.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteWithReferencesAsync_CorrelatedCreation_PublishesExactInputOutputsAndExpiresTheHandingScope(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var input = Enumerable
            .Range(0, 4)
            .Select(index =>
                new CorrelatedEdgeInput<GraphDataInput<EdgeInput<long>, Values>, string>(
                    "input-" + index,
                    new GraphDataInput<EdgeInput<long>, Values>(
                        new EdgeInput<long>(1, 2),
                        GraphValue.Specified(new Values("input-" + index, index)))));

        var operation = host
            .Graph<ExtendedGraph>()
            .InGraph(7L)
            .Mutations()
            .WithData(s_data)
            .CreateCorrelatedEdges(input);

        List<GraphCreatedEdge<long, long, long, string>>? owned = null;
        GraphEffectSet<GraphCreatedEdge<long, long, long, string>>? borrowed = null;
        var selected = 0L;
        using var observation = database.Probe.Observe();

        // Act
        var receipt = await operation.ExecuteWithReferencesAsync(
            async (references, callbackCancellationToken) =>
            {
                borrowed = references;
                selected = await references
                    .Where(item => item.Correlation == "input-2")
                    .LongCountAsync(callbackCancellationToken);

                owned = await references.ToListAsync(callbackCancellationToken);
            },
            cancellationToken);

        var actual = await host
            .Set<ExtendedEdge>()
            .Select(row => new
            {
                row.Id,
                row.Payload,
            })
            .ToDictionaryAsync(
                row => row.Id,
                row => row.Payload,
                cancellationToken);

        var expired = await Record.ExceptionAsync(() => borrowed!.ToListAsync(cancellationToken));

        // Assert
        Assert.Equal(4, receipt.Created);
        Assert.Equal(1, selected);
        Assert.Contains(database.Probe.Commands, command => command.Sql.Contains("COUNT(", StringComparison.Ordinal));
        Assert.NotNull(owned);
        Assert.Equal(4, owned.Count);

        // WHY: Check each owned callback result against the stored original in callback order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var itemIndex = 0; itemIndex < owned.Count; itemIndex++)
        {
            var item = owned[itemIndex];
            Assert.Equal(item.Correlation, actual[item.Edge.Key]);
        }

        Assert.Equal(
            GraphErrorCode.LifetimeExpired,
            Assert.IsType<GraphException>(expired)
                .Code);

        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Rolls back generated originals when the output callback fails after reading results.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteWithReferencesAsync_CorrelationCallbackFailure_RestoresTheCompleteAuthoritativePrefix(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var inputs = Enumerable
            .Range(0, 3)
            .Select(index =>
                new CorrelatedEdgeInput<EdgeInput<long>, int>(index, new EdgeInput<long>(1, 2)));

        var operation = host
            .Graph<ExtendedGraph>()
            .InGraph(7L)
            .Mutations()
            .CreateCorrelatedEdges(inputs);

        var expected = new InvalidOperationException("Injected generated-output consumer failure.");
        var observed = 0L;

        // Act
        var failure = await Record.ExceptionAsync(() => operation.ExecuteWithReferencesAsync(
            async (effects, callbackCancellationToken) =>
            {
                observed = await effects.LongCountAsync(callbackCancellationToken);

                throw expected;
            },
            cancellationToken));

        var actual = await host
            .Set<ExtendedEdge>()
            .LongCountAsync(cancellationToken);

        // Assert
        Assert.Same(expected, failure);
        Assert.Equal(3, observed);
        Assert.Equal(0, actual);
        Assert.NotNull(host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Spills a large finite input before writes and preserves exact named idempotency outcomes.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteAsync_NamedBulkSpillsTypedInputAnd_KeepsOneAtomicReceipt(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var writer = host
            .Graph<ExtendedGraph>()
            .InGraph(7L)
            .Mutations();

        var enumerations = 0;

        IEnumerable<NamedEdgeInput<long, long>> Input()
        {
            enumerations++;

            for (var index = 0; index < 132; index++)
            {
                yield return new NamedEdgeInput<long, long>(1000 + index, new EdgeInput<long>(1, 2));
            }
        }

        using var observation = database.Probe.Observe();

        // Act
        var receipt = await writer
            .AddNamedEdges(Input())
            .ExecuteAsync(cancellationToken);

        var count = await host
            .Set<ExtendedEdge>()
            .LongCountAsync(cancellationToken);

        // Assert
        Assert.Equal(132, receipt.Added);
        Assert.Equal(0, receipt.AlreadyPresent);
        Assert.Equal(132, count);
        Assert.Equal(1, enumerations);
        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.StartsWith(
                    "CREATE TEMPORARY TABLE",
                    StringComparison.Ordinal)
                && command.Sql.Contains("bulk", StringComparison.Ordinal));

        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.StartsWith(
                    "DROP TEMPORARY TABLE",
                    StringComparison.Ordinal)
                && command.Sql.Contains("bulk", StringComparison.Ordinal));

        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Finishes a failing finite async input including disposal before applying original mutations.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteAsync_AsyncSourceFailure_PreservesItsIdentityAndHasNoAuthoritativeEffect(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var writer = host
            .Graph<ExtendedGraph>()
            .InGraph(7L)
            .Mutations();

        var expected = new InvalidOperationException("Injected finite input failure.");
        var disposed = false;

        async IAsyncEnumerable<EdgeInput<long>> Input(
            [EnumeratorCancellation] CancellationToken operationCancellationToken
        )
        {
            try
            {
                operationCancellationToken.ThrowIfCancellationRequested();

                yield return new EdgeInput<long>(1, 2);
                await Task.Yield();

                throw expected;
            }
            finally
            {
                disposed = true;
            }
        }

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(() => writer
            .CreateEdges(Input(operationCancellationToken: cancellationToken))
            .ExecuteAsync(cancellationToken));

        var actual = await host
            .Set<ExtendedEdge>()
            .LongCountAsync(cancellationToken);

        // Assert
        Assert.Same(expected, failure);
        Assert.True(disposed);
        Assert.Equal(0, actual);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.StartsWith(
                "INSERT INTO `ExtendedEdges`",
                StringComparison.Ordinal));

        Assert.NotNull(host.Database.CurrentTransaction);
    }

    /// <summary>Preserves a source read failure when disposal independently fails before original effects.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteAsync_InputReadAnd_DisposeFailuresPreservePrimaryIdentityAndCleanupEvidence(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var primary = new InvalidOperationException("Injected input read failure.");
        var cleanup = new InvalidOperationException("Injected input disposal failure.");
        var source = new FailingInput(primary, cleanup);
        var operation = host
            .Graph<ExtendedGraph>()
            .InGraph(7L)
            .Mutations()
            .CreateEdges(source);

        // Act
        var failure = await Record.ExceptionAsync(() => operation.ExecuteAsync(cancellationToken));
        var actual = await host
            .Set<ExtendedEdge>()
            .LongCountAsync(cancellationToken);

        var info = GraphFailures.Inspect(primary);

        // Assert
        Assert.Same(primary, failure);
        Assert.True(source.Disposed);
        Assert.Equal(0, actual);
        Assert.NotNull(info);
        Assert.Contains(cleanup, info.CleanupFailures);
    }

    /// <summary>Copies a qualified SQL projection to input storage before generating originals.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteAsync_ProjectedBulk_UsesNativeInsertSelectWithoutMaterializingHostEntities(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var source = host
            .Set<NativeNode>()
            .Where(row => row.GraphId == 7 && row.Id > 1)
            .Select(row => new EdgeInput<long>(1L, row.Id, null));

        var operation = host
            .Graph<ExtendedGraph>()
            .InGraph(7L)
            .Mutations()
            .CreateEdgesFrom(source);

        using var observation = database.Probe.Observe();

        // Act
        var receipt = await operation.ExecuteAsync(cancellationToken);
        var targets = await host
            .Set<ExtendedEdge>()
            .OrderBy(row => row.ToId)
            .Select(row => row.ToId)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(2, receipt.Created);
        Assert.Equal(new long[] { 2, 3 }, targets);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.StartsWith(
                    "INSERT INTO",
                    StringComparison.Ordinal)
                && command.Sql.Contains("bulk", StringComparison.Ordinal)
                && command.Sql.Contains("SELECT", StringComparison.Ordinal));
    }

    /// <summary>Freezes reference and Host data selection in SQL before deleting exact originals.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task RemoveAsync_SelectedRemoval_AppliesReferenceAndDataPredicatesOnTheServer(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(host, cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `ExtendedEdges` (`Id`,`GraphId`,`FromId`,`ToId`,`Payload`)
            VALUES (80,7,1,2,'remove'),(81,7,1,3,'keep'),(82,7,2,3,'remove')
            """,
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var selection = host
            .Graph<ExtendedGraph>()
            .InGraph(7L)
            .Mutations()
            .EdgesWhere(edge => edge.Source == 1L)
            .WhereData<ExtendedEdge>(edge => edge.Payload == "remove");

        using var observation = database.Probe.Observe();

        // Act
        var receipt = await selection.RemoveAsync(cancellationToken);
        var actual = await host
            .Set<ExtendedEdge>()
            .OrderBy(row => row.Id)
            .Select(row => row.Id)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(1, receipt.Removed);
        Assert.Equal(new long[] { 81, 82 }, actual);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>Publishes a server-default string key independently of the returned physical identity.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CreateEdgeAsync_GeneratedServer_DefaultKeyComesFromTheExactReturnedOriginal(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var writer = host
            .Graph<DefaultKeyGraph>()
            .InGraph(7L)
            .Mutations();

        // Act
        var first = await writer.CreateEdgeAsync(new EdgeInput<long>(1L, 2L), cancellationToken);
        var second = await writer.CreateEdgeAsync(new EdgeInput<long>(1L, 2L), cancellationToken);
        var stored = await host
            .Set<ExtendedEdge>()
            .OrderBy(row => row.Id)
            .Select(row => row.Token)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(new[] { first.Key, second.Key }, stored);
        Assert.NotEqual(first.Key, second.Key);
        Assert.All(stored, value => Assert.True(Guid.TryParse(value, out _)));
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Retains same-column duplicates and constant typed data in exact SQL-projected correlation.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteWithReferencesAsync_ProjectedTypedCorrelation_PreservesEveryNativeInputColumn(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var source = host
            .Set<NativeNode>()
            .Where(row => row.GraphId == 7 && row.Id > 1)
            .Select(row => new CorrelatedEdgeInput<GraphDataInput<EdgeInput<long>, Values>, long>(
                row.Id,
                new GraphDataInput<EdgeInput<long>, Values>(
                    new EdgeInput<long>(1, row.Id, null),
                    GraphValue.Specified(new Values("sql", row.Id)))));

        var operation = host
            .Graph<ExtendedGraph>()
            .InGraph(7L)
            .Mutations()
            .WithData(s_data)
            .CreateCorrelatedEdgesFrom(source);

        List<GraphCreatedEdge<long, long, long, long>>? outputs = null;

        // Act
        var receipt = await operation.ExecuteWithReferencesAsync(
            async (effects, callbackCancellationToken) =>
            {
                outputs = await effects.ToListAsync(callbackCancellationToken);
            },
            cancellationToken);

        var actual = await host
            .Set<ExtendedEdge>()
            .Select(row => new
            {
                row.Id,
                row.Payload,
                row.Amount,
            })
            .ToDictionaryAsync(row => row.Id, cancellationToken);

        // Assert
        Assert.Equal(2, receipt.Created);
        Assert.NotNull(outputs);
        Assert.Equal(
            new long[] { 2, 3 },
            outputs
                .Select(row => row.Correlation)
                .Order());

        // WHY: Check every callback output against its corresponding stored edge in output order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var outputIndex = 0; outputIndex < outputs.Count; outputIndex++)
        {
            var output = outputs[outputIndex];
            Assert.Equal("sql", actual[output.Edge.Key].Payload);
            Assert.Equal(output.Correlation, actual[output.Edge.Key].Amount);
            Assert.Equal(output.Correlation, output.Edge.Target);
        }

        Assert.Empty(host.ChangeTracker.Entries());
    }

    private static void Configure(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model
            .Entity<ExtendedEdge>()
            .ToTable("ExtendedEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<ExtendedEdge>()
            .Property(row => row.Payload)
            .HasDefaultValue("fallback")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<ExtendedEdge>()
            .Property(row => row.Amount)
            .HasDefaultValue(0L);

        model
            .Entity<ExtendedEdge>()
            .Property(row => row.Token)
            .HasMaxLength(36)
            .HasDefaultValueSql("(uuid())");

        model.HasGraph<ExtendedGraph>(graph =>
        {
            graph
                .HasIdentity("extended.edge.operations")
                .IsDirected()
                .IsMultigraph()
                .AllowSelfEdges();

            graph.Instances<NativeGraphInstance>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<NativeNode>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<ExtendedEdge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId)
                .HasData(
                    s_data,
                    data => data
                        .Map(value => value.Text, row => row.Payload)
                        .Map(value => value.Amount, row => row.Amount)));
        });

        model.HasGraph<FilteredGraph>(graph =>
        {
            graph
                .HasIdentity("extended.filtered.data")
                .IsDirected()
                .IsMultigraph()
                .AllowSelfEdges();

            graph.Instances<NativeGraphInstance>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<NativeNode>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<ExtendedEdge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId)
                .WhereSource(row => row.Amount >= 0)
                .HasData(
                    s_data,
                    data => data
                        .Map(value => value.Text, row => row.Payload)
                        .Map(value => value.Amount, row => row.Amount)));
        });

        model.HasGraph<DefaultKeyGraph>(graph =>
        {
            graph
                .HasIdentity("extended.default.key")
                .IsDirected()
                .IsMultigraph()
                .AllowSelfEdges();

            graph.Instances<NativeGraphInstance>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<NativeNode>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<ExtendedEdge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasEdgeKey(row => row.Token)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId));
        });
    }

    /// <summary>Supplies the selected mapped creation/update values.</summary>
    /// <param name="Text">The explicitly supplied nullable payload.</param>
    /// <param name="Amount">The explicitly supplied amount.</param>
    public sealed record Values(
        string? Text,
        long Amount
    );

    /// <summary>Defines a multigraph with a native identity key.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ExtendedGraph : GraphAccess<long, long, long>;

    /// <summary>Defines explicit typed data that controls ordinary edge participation.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FilteredGraph : GraphAccess<long, long, long>;

    /// <summary>Defines a multigraph with a native server-default logical key.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class DefaultKeyGraph : GraphAccess<long, long, string>;

    private sealed class FailingInput : IAsyncEnumerable<EdgeInput<long>>,
        IAsyncEnumerator<EdgeInput<long>>
    {
        private readonly Exception _cleanup;
        private readonly Exception _primary;

        private bool _read;

        public FailingInput(
            Exception primary,
            Exception cleanup
        )
        {
            _primary = primary;
            _cleanup = cleanup;
        }

        internal bool Disposed { get; private set; }

        public IAsyncEnumerator<EdgeInput<long>> GetAsyncEnumerator(
            CancellationToken cancellationToken
        ) => this;

        public EdgeInput<long> Current => new(1L, 2L);

        public ValueTask<bool> MoveNextAsync()
        {
            if (_read)
            {
                return ValueTask.FromException<bool>(_primary);
            }

            _read = true;

            return ValueTask.FromResult(true);
        }

        public ValueTask DisposeAsync()
        {
            Disposed = true;

            return ValueTask.FromException(_cleanup);
        }
    }

    /// <summary>Represents the authoritative native original.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ExtendedEdge : INativeHostEntity
    {
        /// <summary>Observes unintended Host construction.</summary>
        public ExtendedEdge()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the generated native edge key.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the graph-instance key.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the source node key.</summary>
        public long FromId { get; set; }

        /// <summary>Gets or sets the target node key.</summary>
        public long ToId { get; set; }

        /// <summary>Gets or sets the nullable payload.</summary>
        public string? Payload { get; set; }

        /// <summary>Gets or sets the server-default logical key.</summary>
        public string Token { get; set; } = string.Empty;

        /// <summary>Gets or sets the native amount.</summary>
        public long Amount { get; set; }
    }
}
