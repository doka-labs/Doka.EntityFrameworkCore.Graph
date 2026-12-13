namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphExtendedEdgeMutationTests
{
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

        // WHY: One full page and one tail preserve input order without a separate round trip per edge.
        var staging = database.Probe.Commands.Where(command => command.Sql.Contains("bulk", StringComparison.Ordinal));
        var commands = staging
            .Select(command => command.Sql)
            .ToArray();

        Assert.Equal(2, commands.Count(sql => sql.StartsWith("INSERT INTO", StringComparison.Ordinal)));
        Assert.Equal(2, commands.Count(sql => sql.StartsWith("SELECT `ordinal`,", StringComparison.Ordinal)));

        Assert.Equal(
            2,
            database.Probe.Commands.Count(command =>
                command.Sql.StartsWith("INSERT INTO `ExtendedEdges`", StringComparison.Ordinal)));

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

    /// <summary>An identity conflict after the first page undoes all writes on the same host transaction.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteAsync_ConflictingSecondPage_RollsBackInsertedNamedOwners(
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

        var inputs = Enumerable
            .Range(1, 128)
            .Select(key => new NamedEdgeInput<long, long>(key, new EdgeInput<long>(1, 2)))
            .Append(new NamedEdgeInput<long, long>(1, new EdgeInput<long>(2, 1)));

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(() => writer
            .AddNamedEdges(inputs)
            .ExecuteAsync(cancellationToken));

        var stored = await host
            .Set<ExtendedEdge>()
            .LongCountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.IdentityConflict,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Single(
            database.Probe.Commands,
            command => command.Sql.StartsWith("INSERT INTO `ExtendedEdges`", StringComparison.Ordinal));

        Assert.Equal(0, stored);
        Assert.Same(transaction, host.Database.CurrentTransaction);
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
}
