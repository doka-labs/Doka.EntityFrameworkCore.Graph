namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPairGuardConcurrencyTests
{
    [Theory]
    [MemberData(nameof(AbsentPairGenerations))]
    public async Task Protect_AnAbsentPair_HasItsOwnNativePrimaryGapEvenWithRealFkParents(
        string target,
        string layout,
        ulong generation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named: false, cancellationToken, present: true);
        await using var host = database.CreateContext();
        await using var writer = database.CreateContext();
        await using var audit = Observer(database);
        await OpenAsync(host, cancellationToken);
        await writer.Database.OpenConnectionAsync(cancellationToken);
        await WriterReadBasisFixture.OpenOwnedSessionAsync(audit, WriterSnapshotProfile.Default, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        await using var writerTransaction = await writer.Database.BeginTransactionAsync(cancellationToken);
        var operation = Operation(host, named: false, self: true);
        var descriptor = operation.Binding.Descriptor;
        var adjacency = descriptor.Adjacency!;
        var table = adjacency.Tables.Single(table => table.Role is GraphAdjacencyTableRole.SimpleArc);
        var candidate = await writer
            .Set<Dictionary<string, object>>(table.EntityName)
            .AsNoTracking()
            .SingleAsync(
                row => EF.Property<ulong>(row, "Generation") == generation
                    && EF.Property<byte>(row, "Orientation") == 0,
                cancellationToken);

        RetargetToSelfPair(candidate, descriptor);

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        var holder = ((MySqlConnection)host.Database.GetDbConnection()).ServerThread;
        var waiter = ((MySqlConnection)writer.Database.GetDbConnection()).ServerThread;
        Task<int>? pending = null;
        WriterLockWaitObservation? blocked = null;
        var affected = -1;
        var originals = -1;
        Exception? failure = null;
        using var watchdog = TestExecutionPolicy.CreateWatchdog(cancellationToken);

        // Act
        try
        {
            using var protection = await operation.Protect(frame, cancellationToken);
            originals = protection.Originals.Count;
            await frame.CompleteAsync(cancellationToken);

            // WHY: Close the Graph frame but keep its Host transaction active before testing whether the independent
            // native writer remains correctly blocked.
            // ReSharper disable once DisposeOnUsingVariable
            await frame.DisposeAsync();

            // WHY: This is hostile derived DML, not a legitimate Graph original insertion. Every
            // original/endpoint/generation parent is real, so the exact arc gap is independently observable.
            pending = InsertPhysicalRowAsync(writer, table, candidate, watchdog.Token);
            blocked = await WriterReadBasisFixture.WaitForLockAsync(audit, pending, waiter, holder, watchdog.Token);
            await transaction.RollbackAsync(cancellationToken);
            affected = await pending;
            await writerTransaction.RollbackAsync(cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await FinishWaitAsync(transaction, writerTransaction, pending, failure);
        GraphReadCleanup.Throw(failure);
        await using var observer = database.CreateContext();
        var arcs = await CountRoleAsync(observer, descriptor, GraphAdjacencyTableRole.SimpleArc, cancellationToken);

        // Assert
        Assert.Equal(0, originals);
        Assert.Equal(1, affected);
        var wait = Assert.IsType<WriterLockWaitObservation>(blocked);
        Assert.Contains(table.TableName, wait.Blocking.Table, StringComparison.Ordinal);
        Assert.Equal("PRIMARY", wait.Blocking.Index);
        Assert.Equal("RECORD", wait.Blocking.Type);
        Assert.Contains(table.TableName, wait.Requested.Table, StringComparison.Ordinal);
        Assert.Equal(4L, arcs);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.CompletionValidated);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, audit.NativeOpenReaders);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Theory]
    [MemberData(nameof(AbsentOwnerGenerations))]
    public async Task Protect_AnAbsentOwnerGap_IsIndependentOfItsRealCompactParentAndOriginalLocks(
        string target,
        string layout,
        ulong generation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named: true, cancellationToken);
        await using var host = database.CreateContext();
        await using var writer = database.CreateContext();
        await using var audit = Observer(database);
        var operation = Operation(host, named: true, self: false);
        var descriptor = operation.Binding.Descriptor;
        var adjacency = descriptor.Adjacency!;
        var table = adjacency.Tables.Single(table => table.Role is GraphAdjacencyTableRole.MultiOwner);
        var map = adjacency.Tables.Single(adjacencyTable
            => adjacencyTable.Role is GraphAdjacencyTableRole.CompactOriginal);

        var source = descriptor.Sources.Single(source => source.Metadata.ClrType == typeof(GuardOriginalB));
        var original = adjacency.Originals.Single(original => original.SourcePaths.Contains(source.Path));
        var (candidate, parent) = AbsentOwnerRows(descriptor, source, original, generation);

        await using (var seed = database.CreateContext())
        {
            await NativeDatabase.InsertMappedFixtureRowAsync(
                seed,
                new GuardOriginalB
                {
                    Graph = 7,
                    Tenant = 1,
                    StorageId = s_originalId,
                    Name = "e" + (char)0x0301 + "dge ",
                    From = FirstName,
                    To = SecondName,
                    FromStorageId = s_firstNode,
                    ToStorageId = s_secondNode,
                    Enabled = false,
                },
                cancellationToken);

            // WHY: This is a real, complete FK parent for hostile private DML. The excluded
            // original and extra map do not establish a legitimate covered Graph owner or rebuild.
            await NativeDatabase.InsertMappedFixtureRowAsync(
                seed,
                map.EntityName,
                parent,
                cancellationToken,
                "Original");

            candidate.Add("Original", parent["Original"]);
        }

        await OpenAsync(host, cancellationToken);
        await writer.Database.OpenConnectionAsync(cancellationToken);
        await WriterReadBasisFixture.OpenOwnedSessionAsync(audit, WriterSnapshotProfile.Default, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        await using var writerTransaction = await writer.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        var holder = ((MySqlConnection)host.Database.GetDbConnection()).ServerThread;
        var waiter = ((MySqlConnection)writer.Database.GetDbConnection()).ServerThread;
        Task<int>? pending = null;
        WriterLockWaitObservation? blocked = null;
        var originals = -1;
        var affected = -1;
        Exception? failure = null;
        using var watchdog = TestExecutionPolicy.CreateWatchdog(cancellationToken);

        // Act
        try
        {
            using var protection = await operation.Protect(frame, cancellationToken);
            originals = protection.Originals.Count;
            await frame.CompleteAsync(cancellationToken);

            // WHY: Close the Graph frame but keep its Host transaction active before testing whether the independent
            // native writer remains correctly blocked.
            // ReSharper disable once DisposeOnUsingVariable
            await frame.DisposeAsync();
            pending = InsertPhysicalRowAsync(writer, table, candidate, watchdog.Token);
            blocked = await WriterReadBasisFixture.WaitForLockAsync(audit, pending, waiter, holder, watchdog.Token);
            await transaction.RollbackAsync(cancellationToken);
            affected = await pending;
            await writerTransaction.RollbackAsync(cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await FinishWaitAsync(transaction, writerTransaction, pending, failure);
        GraphReadCleanup.Throw(failure);
        await using var observer = database.CreateContext();
        var owners = await CountRoleAsync(observer, descriptor, GraphAdjacencyTableRole.MultiOwner, cancellationToken);

        // Assert
        Assert.Equal(0, originals);
        Assert.Equal(1, affected);
        var wait = Assert.IsType<WriterLockWaitObservation>(blocked);
        Assert.Equal(holder, wait.BlockingThreadId);
        Assert.Equal(waiter, wait.WaitingThreadId);
        Assert.Contains(table.TableName, wait.Blocking.Table, StringComparison.Ordinal);
        Assert.Equal("PRIMARY", wait.Blocking.Index);
        Assert.Contains(table.TableName, wait.Requested.Table, StringComparison.Ordinal);
        Assert.Equal(0L, owners);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.CompletionValidated);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, audit.NativeOpenReaders);
    }

    [Theory]
    [MemberData(nameof(AdjacencyLayouts))]
    public async Task Protect_DistinctMultigraphOwners_ShareTheSameProtectedEndpointsWithoutScopeSerialization(
        string target,
        string layout
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named: true, cancellationToken);
        await using var first = database.CreateContext();
        await using var second = database.CreateContext();
        await OpenAsync(first, cancellationToken);
        await OpenAsync(second, cancellationToken);
        await using var firstTransaction = await first.Database.BeginTransactionAsync(cancellationToken);
        await using var secondTransaction = await second.Database.BeginTransactionAsync(cancellationToken);
        var firstOperation = Operation(first, named: true, self: false, namedKey: "EDGE");
        var secondOperation = Operation(second, named: true, self: false, namedKey: "OTHER");
        var firstFacts = new MySqlGraphMutationBoundary();
        var secondFacts = new MySqlGraphMutationBoundary();
        var firstExecution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var secondExecution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        await using var firstFrame = await MySqlGraphMutationScope.OpenAsync(
            firstOperation.Binding,
            firstExecution,
            firstFacts,
            cancellationToken);

        await using var secondFrame = await MySqlGraphMutationScope.OpenAsync(
            secondOperation.Binding,
            secondExecution,
            secondFacts,
            cancellationToken);

        using var watchdog = TestExecutionPolicy.CreateWatchdog(cancellationToken);

        // Act
        using var firstProtection = await firstOperation.Protect(firstFrame, cancellationToken);

        // WHY: The first transaction remains open throughout the second operation. A global
        // exclusive scope/endpoint guard cannot pass this progress check merely after cleanup.
        using var secondProtection = await secondOperation.Protect(secondFrame, watchdog.Token);
        var firstGenerations = firstProtection.GenerationState.Generations.ToArray();
        var secondGenerations = secondProtection.GenerationState.Generations.ToArray();
        var firstOriginals = firstProtection.Originals.Count;
        var secondOriginals = secondProtection.Originals.Count;
        await firstFrame.CompleteAsync(cancellationToken);
        await secondFrame.CompleteAsync(cancellationToken);

        // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
        // disposition and independent native rows.
        // ReSharper disable once DisposeOnUsingVariable
        await firstFrame.DisposeAsync();

        // WHY: The second frame is closed before retained ownership, rollback and native rows are observed.
        // ReSharper disable once DisposeOnUsingVariable
        await secondFrame.DisposeAsync();

        // Assert
        Assert.Equal([1UL, 2UL], firstGenerations);
        Assert.Equal([1UL, 2UL], secondGenerations);
        Assert.Equal(0, firstOriginals);
        Assert.Equal(0, secondOriginals);
        Assert.True(firstFacts.CompletionValidated);
        Assert.True(secondFacts.CompletionValidated);
        Assert.False(firstFacts.EffectsMayHaveDispatched);
        Assert.False(secondFacts.EffectsMayHaveDispatched);
        Assert.Empty(firstFacts.CleanupFailures);
        Assert.Empty(secondFacts.CleanupFailures);
    }

    private static void RetargetToSelfPair(
        Dictionary<string, object> candidate,
        GraphModelDescriptor descriptor
    )
    {
        var adjacency = descriptor.Adjacency!;

        if (candidate.ContainsKey("FromNode"))
        {
            candidate["FromNode"] = candidate["ToNode"];
        }
        else
        {
            var key = descriptor.Sources.Single(source => source.Kind is GraphSourceKind.HostNode)
                .Key!;

            var indexedComponents = key.Components;

            // WHY: Copy endpoint coordinates in the declared canonical component order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var componentIndex = 0; componentIndex < indexedComponents.Count; componentIndex++)
            {
                var component = indexedComponents[componentIndex];
                var suffix = component.Index.ToString(CultureInfo.InvariantCulture);
                candidate["F" + suffix] = candidate["T" + suffix];
            }

            var toWitness = adjacency.Endpoints.Single(endpoint => endpoint.Side is GraphAdjacencyEndpointSide.To);
            var fromWitness = adjacency.Endpoints.Single(endpoint => endpoint.Side is GraphAdjacencyEndpointSide.From);

            for (var index = 0; index < fromWitness.PrincipalTuple.Count; index++)
            {
                var source = toWitness
                    .PrincipalTuple
                    .Select((property, position) => (property, position))
                    .Single(pair => pair.property.Metadata == fromWitness.PrincipalTuple[index].Metadata)
                    .position;

                candidate[fromWitness.WitnessTuple[index].Name] = candidate[toWitness.WitnessTuple[source].Name];
            }
        }
    }

    private static (Dictionary<string, object> Candidate, Dictionary<string, object> Parent) AbsentOwnerRows(
        GraphModelDescriptor descriptor,
        GraphSourceDescriptor source,
        GraphAdjacencyOriginalDescriptor original,
        ulong generation
    )
    {
        var candidate = ScopeValues(descriptor);
        candidate.Add("Generation", generation);
        candidate.Add("Kind", (byte)EdgeKind.Undirected);
        var parent = ScopeValues(descriptor);
        parent.Add("Generation", generation);

        var indexedComponents = source.Key!.Components;

        // WHY: Build the native parent locator in the declared key component order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var componentIndex = 0; componentIndex < indexedComponents.Count; componentIndex++)
        {
            var component = indexedComponents[componentIndex];
            var name = "L" + component.Index.ToString(CultureInfo.InvariantCulture);
            var value = component.Path[^1] is nameof(GuardEdgeKey.Kind)
                ? (object)(byte)9
                : "e" + (char)0x0301 + "dge ";

            parent.Add(name, value);
            candidate.Add(name, value);
        }

        parent.Add("Source", original.Slot);

        for (var index = 0; index < original.ScopedPrincipalTuple.Count; index++)
        {
            parent[original.WitnessTuple[index].Name] = original.ScopedPrincipalTuple[index].Name switch
            {
                nameof(GuardOriginalB.Graph) => 7L,
                nameof(GuardOriginalB.Tenant) => 1L,
                nameof(GuardOriginalB.StorageId) => s_originalId,
                nameof(GuardOriginalB.Name) => "e" + (char)0x0301 + "dge ",
                _ => throw new InvalidOperationException("The adversarial parent omitted a physical coordinate."),
            };
        }

        return (candidate, parent);
    }
}
