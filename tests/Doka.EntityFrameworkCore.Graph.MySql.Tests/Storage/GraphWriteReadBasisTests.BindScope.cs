namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWriteReadBasisTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task BindScope_IndependentOldViewRuleDependencies_RequireTheirCoordinatedHostReadBasis(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            hostFilters: true,
            accessRuleFilter: true,
            configure: null,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext(tenant: 1))
        {
            seed.Add(new NativeGraphInstance { Id = 7 });
            seed.Add(
                new NativeNode
                {
                    StorageId = 101,
                    GraphId = 7,
                    Id = 11,
                    TenantId = 1,
                    Enabled = true,
                });

            seed.Add(
                new NativeAccessRule
                {
                    Id = 1,
                    GraphId = 7,
                    NodeId = 11,
                    TenantId = 1,
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var host = database.CreateContext(tenant: 1);
        await OpenProfileAsync(host, false, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var old = await host
            .Set<NativeNode>()
            .Select(row => row.Id)
            .ToListAsync(cancellationToken);

        await using var writer = database.CreateContext(tenant: 1);
        var affected = await writer
            .AccessRules
            .Where(rule => rule.Id == 1)
            .ExecuteDeleteAsync(cancellationToken);

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            host
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Binding,
            execution,
            facts,
            cancellationToken);

        var source = GraphModelMapping
            .Get(host.Model, typeof(NativeDirectedGraph))
            .Sources
            .Single(item =>
                item.Kind is GraphSourceKind.Node);

        using var observation = database.Probe.Observe();

        // Act
        var error = Record.Exception(() => MySqlGraphWriterSourceQuery.BindScope(

            // WHY: Record.Exception completes this read-basis check while the captured frame remains owned.
            // ReSharper disable once AccessToDisposedClosure
            frame,
            source,
            GraphInstanceKey.Of(7L),
            MySqlGraphWriterLock.Share));

        // Assert
        Assert.Equal(s_expectedLong11L, old);
        Assert.Equal(1, affected);
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Empty(database.Probe.Commands);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(VolatilePredicates))]
    public async Task BindScope_VolatilePredicates_RequireAnIndependentReadBasisBeforeProtectedSourceWork(
        string target,
        string profile
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, profile, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        List<string?> ordinary;
        int ordinaryMaterializations;
        int ordinaryReaders;
        int ordinaryCommands;

        using (database.Probe.Observe())
        {
            ordinary = await OrdinaryPayload(host, Source(host), IdFor(1))
                .ToListAsync(cancellationToken);

            ordinaryMaterializations = database.Probe.HostMaterializations;
            ordinaryReaders = database.Probe.OpenReaders;
            ordinaryCommands = database.Probe.Commands.Count;
        }

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 3 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            host
                .Graph<CurrentGraph>()
                .InGraph(s_scope)
                .Binding,
            execution,
            facts,
            cancellationToken);

        var source = Source(host);
        using var observation = database.Probe.Observe();

        // Act
        var error = Record.Exception(() => MySqlGraphWriterSourceQuery.BindScope(

            // WHY: Record.Exception completes this volatile-basis check while the captured frame remains owned.
            // ReSharper disable once AccessToDisposedClosure
            frame,
            source,
            GraphInstanceKey.Of(s_scope),
            MySqlGraphWriterLock.Share));

        // Assert
        Assert.Equal(s_expectedStringBefore, ordinary);
        Assert.Equal(0, ordinaryMaterializations);
        Assert.Equal(0, ordinaryReaders);
        Assert.True(ordinaryCommands > 0);
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Empty(database.Probe.Commands);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task BindScope_StableCapturedParametersAndRowLocalLike_RemainSupportedByProtectedSources(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "stable", cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 3 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            host
                .Graph<CurrentGraph>()
                .InGraph(s_scope)
                .Binding,
            execution,
            facts,
            cancellationToken);

        var source = Source(host);
        using var observation = database.Probe.Observe();

        // Act
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            GraphInstanceKey.Of(s_scope),
            MySqlGraphWriterLock.Share);

        Guid? id = null;
        string? payload = null;
        int? count;

        using (var rows = await root.ReadAsync(execution, 8, cancellationToken))
        {
            count = rows?.Count;

            if (rows is { Count: > 0 })
            {
                id = (Guid)root.Value(rows[0], source.Metadata.FindProperty("PublicId")!)!;
                payload = (string?)root.Value(rows[0], source.Metadata.FindProperty("Payload")!);
            }
        }

        // WHY: Release root before the following parent proof/frame finalization (await
        // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        root.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes frame before Assert.Equal(1, count); and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(1, count);
        Assert.Equal(IdFor(2), id);
        Assert.Equal("second", payload);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Empty(facts.CleanupFailures);
        Assert.True(facts.CompletionValidated);
    }
}
