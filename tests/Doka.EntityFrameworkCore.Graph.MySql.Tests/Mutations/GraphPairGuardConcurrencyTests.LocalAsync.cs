namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPairGuardConcurrencyTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task LocalAsync_AFixedInstanceWithoutPhysicalScope_ProtectsAnEntireEmptyOriginalTable(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(
            target,
            "none",
            named: false,
            cancellationToken,
            fixedInstance: true);

        await using var host = database.CreateContext();
        await using var writer = database.CreateContext();
        await using var audit = Observer(database);
        await OpenAsync(host, cancellationToken);
        await writer.Database.OpenConnectionAsync(cancellationToken);
        await WriterReadBasisFixture.OpenOwnedSessionAsync(audit, WriterSnapshotProfile.Default, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        await using var writerTransaction = await writer.Database.BeginTransactionAsync(cancellationToken);
        var request = FixedInstanceEdgeAdd(host);
        var binding = request.Binding;
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding.HostBinding,
            execution,
            facts,
            cancellationToken);

        Task<int>? pending = null;
        WriterLockWaitObservation? blocked = null;
        Exception? actFailure = null;
        using var watchdog = TestExecutionPolicy.CreateWatchdog(cancellationToken);

        // Act
        try
        {
            using var protection = await MySqlGraphWriteProtection.LocalAsync(frame, request, cancellationToken);
            await frame.CompleteAsync(cancellationToken);

            // WHY: Close the Graph frame but keep its Host transaction active before testing whether the independent
            // native writer remains correctly blocked.
            // ReSharper disable once DisposeOnUsingVariable
            await frame.DisposeAsync();
            pending = InsertOriginalAsync(
                writer,
                typeof(GuardOriginalA),
                s_originalId,
                FirstName,
                SecondName,
                "fixed-insert",
                enabled: true,
                watchdog.Token,
                graph: 8);

            blocked = await WriterReadBasisFixture.WaitForLockAsync(
                audit,
                pending,
                ((MySqlConnection)writer.Database.GetDbConnection()).ServerThread,
                ((MySqlConnection)host.Database.GetDbConnection()).ServerThread,
                watchdog.Token);

            await transaction.RollbackAsync(cancellationToken);
            await pending;
            await writerTransaction.CommitAsync(cancellationToken);
        }
        catch (Exception unexpected)
        {
            actFailure = unexpected;
        }

        actFailure = await FinishWaitAsync(transaction, writerTransaction, pending, actFailure);
        GraphReadCleanup.Throw(actFailure);

        var installed = await ScalarAsync(
            host,
            """
            SELECT COUNT(*) FROM information_schema.TABLES
            WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME LIKE 'GuardAdj_%'
            """,
            cancellationToken);

        // Assert
        Assert.Contains(
            "GuardOriginalA",
            Assert.IsType<WriterLockWaitObservation>(blocked)
                .Blocking.Table,
            StringComparison.Ordinal);

        Assert.Null(binding.Descriptor.Adjacency);
        Assert.Equal(0L, installed);
        Assert.True(facts.CompletionValidated);
        Assert.False(facts.EffectsMayHaveDispatched);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task LocalAsync_AForeignDefinitionInTheSameContext_CannotBorrowAnotherFramesProtection(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "none", named: false, cancellationToken);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var original = Operation(host, named: false, self: false);
        var foreign = host
            .Graph<GuardOtherGraph>()
            .InGraph(s_scope)
            .Mutations()
            .Binding;

        var from = new GuardNodeKey(7, "RESUME");
        var to = new GuardNodeKey(7, SecondName);
        var request = new GraphEdgeAddRequest<GuardScopeKey, GuardNodeKey, SimpleEdgeKey<GuardNodeKey>>(
            foreign,
            new SimpleEdgeKey<GuardNodeKey>(from, to, EdgeKind.Undirected),
            new EdgeInput<GuardNodeKey>(from, to),
            default);

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            original.Binding,
            execution,
            facts,
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var unexpected = await MySqlGraphWriteProtection.LocalAsync(frame, request, cancellationToken);
        });

        var protectionCommands = database.Probe.Commands.Count;
        await frame.CompensateAsync(failure!, cancellationToken);

        // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
        // disposition and independent native rows.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Equal(0, protectionCommands);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.False(facts.MarkerCreated);
        Assert.False(facts.MarkerRolledBack);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task LocalAsync_AnAbsentNamed_RemoveKeepsItsCurrentGraphPreconditionWithoutInventingNodeOperands(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "none", named: true, cancellationToken);
        await using var host = database.CreateContext();
        await host
            .Set<GuardNode>()
            .Where(row => row.Graph == 7)
            .ExecuteDeleteAsync(cancellationToken);

        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = host
            .Graph<GuardNamedGraph>()
            .InGraph(s_scope)
            .Mutations()
            .Binding;

        var request = new GraphEdgeRemoveRequest<GuardScopeKey, GuardNodeKey, GuardEdgeKey>(
            binding,
            new GuardEdgeKey(9, "EDGE"),
            default);

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding.HostBinding,
            execution,
            facts,
            cancellationToken);

        // Act
        using var protection = await MySqlGraphWriteProtection.LocalAsync(frame, request, cancellationToken);
        var originals = protection.Originals.Count;
        var from = protection.From;
        var to = protection.To;
        await frame.CompleteAsync(cancellationToken);

        // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
        // disposition and independent native rows.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(0, originals);
        Assert.Null(from);
        Assert.Null(to);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.CompletionValidated);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task LocalAsync_AnAbsentNamed_RemoveDoesNotHideAMissingRequiredGraphInstance(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "none", named: true, cancellationToken);
        await using var host = database.CreateContext();
        await host
            .Set<GuardScope>()
            .Where(row => row.Graph == 7)
            .ExecuteDeleteAsync(cancellationToken);

        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = host
            .Graph<GuardNamedGraph>()
            .InGraph(s_scope)
            .Mutations()
            .Binding;

        var request = new GraphEdgeRemoveRequest<GuardScopeKey, GuardNodeKey, GuardEdgeKey>(
            binding,
            new GuardEdgeKey(9, "EDGE"),
            default);

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding.HostBinding,
            execution,
            facts,
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var unexpected = await MySqlGraphWriteProtection.LocalAsync(frame, request, cancellationToken);
        });

        await frame.CompensateAsync(failure!, cancellationToken);

        // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
        // disposition and independent native rows.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(
            GraphReferenceRole.Graph,
            Assert.IsType<GraphReferenceException>(failure)
                .Role);

        Assert.Same(failure, facts.PrimaryFailure);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.MarkerRolledBack);
    }

    [Theory]
    [MemberData(nameof(EndpointFamilies))]
    public async Task LocalAsync_ReverseSpelling_StillResolvesAnUndirectedOriginalWithAsymmetricEndpointFamilies(
        string target,
        bool joined
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(
            target,
            "none",
            named: false,
            cancellationToken,
            joined: joined,
            family: "cross");

        await using (var seed = database.CreateContext())
        {
            seed.Add(
                new GuardOriginalA
                {
                    Graph = 7,
                    Tenant = 1,
                    StorageId = s_originalId,
                    Name = "cross-family",
                    From = FirstName,
                    To = SecondName,
                    FromStorageId = s_firstNode,
                    ToStorageId = s_secondNode,
                    Enabled = true,
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = host
            .Graph<GuardSimpleGraph>()
            .InGraph(s_scope)
            .Mutations()
            .Binding;

        var from = new GuardNodeKey(7, SecondName);
        var to = new GuardNodeKey(8, "RESUME");
        var request = new GraphEdgeAddRequest<GuardScopeKey, GuardNodeKey, SimpleEdgeKey<GuardNodeKey>>(
            binding,
            new SimpleEdgeKey<GuardNodeKey>(from, to, EdgeKind.Undirected),
            new EdgeInput<GuardNodeKey>(from, to),
            default);

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding.HostBinding,
            execution,
            facts,
            cancellationToken);

        // Act
        using var protection = await MySqlGraphWriteProtection.LocalAsync(frame, request, cancellationToken);
        var original = protection.Originals.Single();
        var storedFrom = original.Value(original.Source.Metadata.FindProperty(nameof(GuardOriginalA.From))!);
        var storedTo = original.Value(original.Source.Metadata.FindProperty(nameof(GuardOriginalA.To))!);
        var arcs = protection.Arcs.Count;
        await frame.CompleteAsync(cancellationToken);

        // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
        // disposition and independent native rows.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(typeof(GuardOriginalA), original.Source.Metadata.ClrType);
        Assert.Equal(FirstName, storedFrom);
        Assert.Equal(SecondName, storedTo);
        Assert.Equal(2, arcs);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.CompletionValidated);
        Assert.Empty(facts.CleanupFailures);
    }

    private static GraphEdgeAddRequest<long, GuardNodeKey, SimpleEdgeKey<GuardNodeKey>> FixedInstanceEdgeAdd(
        NativeContext host
    )
    {
        var binding = host
            .Graph<GuardFixedGraph>()
            .InGraph(11L)
            .Mutations()
            .Binding;

        var from = new GuardNodeKey(7, "RESUME");
        var to = new GuardNodeKey(7, SecondName);

        return new GraphEdgeAddRequest<long, GuardNodeKey, SimpleEdgeKey<GuardNodeKey>>(
            binding,
            new SimpleEdgeKey<GuardNodeKey>(from, to, EdgeKind.Undirected),
            new EdgeInput<GuardNodeKey>(from, to),
            default);
    }
}
