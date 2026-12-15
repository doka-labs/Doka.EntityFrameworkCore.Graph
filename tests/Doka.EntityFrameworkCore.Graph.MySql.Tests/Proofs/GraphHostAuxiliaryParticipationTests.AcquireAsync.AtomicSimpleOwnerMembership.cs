namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostAuxiliaryParticipationTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Uses typed converted owners and native parent identity, including undirected reversal.</summary>
    [Theory]
    [MemberData(nameof(AtomicOwnerCases))]
    public async Task AcquireAsync_AtomicSimpleOwnerMembership_UsesTheDeclaredConverterAndNativeParentKind(
        string target,
        long rowId,
        bool expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureAtomic,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await SeedParentsAsync(context, cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `AuxiliaryParents` (`Id`,`GraphId`,`NodeKey`,`Enabled`)
            VALUES (41,7,4,1),(51,8,5,1),(61,7,6,1),(71,7,7,1)
            """,
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `AuxiliarySimpleEdges` (`Id`,`GraphId`,`FromKey`,`ToKey`,`Direction`,`Enabled`)
            VALUES (1,7,1,4,'mutual',1),(2,7,1,6,'outbound',1),(3,8,2,5,'mutual',1),(4,7,1,7,'outbound',0)
            """,
            cancellationToken);

        var references = new (long Id, SimpleEdgeKey<long> Key, bool Enabled)[]
        {
            (401, new SimpleEdgeKey<long>(4, 1, EdgeKind.Undirected), true),
            (402, new SimpleEdgeKey<long>(1, 6, EdgeKind.Directed), true),
            (403, new SimpleEdgeKey<long>(6, 1, EdgeKind.Directed), true),
            (404, new SimpleEdgeKey<long>(5, 2, EdgeKind.Undirected), true),
            (405, new SimpleEdgeKey<long>(11, 12, EdgeKind.Directed), true),
            (406, new SimpleEdgeKey<long>(1, 4, EdgeKind.Undirected), false),
            (407, new SimpleEdgeKey<long>(1, 7, EdgeKind.Directed), true),
        };

        foreach (var item in references)
        {
            var stored = AtomicGraph.Encode(item.Key);
            await context.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO `AuxiliaryAtomicWindows` (`Id`,`Owner`,`Enabled`,`Start`,`End`)
                VALUES ({item.Id},{stored},{item.Enabled},NULL,NULL)
                """,
                cancellationToken);
        }

        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(AtomicGraph));
        var source = binding.Descriptor.Sources.Single(item => item.Kind is GraphSourceKind.Window);
        var address = new MySqlGraphHostDomainProtection.SourceAddress(source, [rowId]);
        var request = new MySqlGraphHostDomainProtection.DomainRequest(
            binding,
            binding.Descriptor.HostReadProofs.Single(),
            GraphInstanceKey.Of(7L),
            [address]);

        var execution = new GraphExecutionScope(
            binding.QueryOptions with { MaxRetainedSearchStates = 1000 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        using var protection = await MySqlGraphHostDomainProtection.AcquireAsync(frame, [request], cancellationToken);
        var initial = protection
            .Witnesses[0]
            .SnapshotParticipation[0];

        using var page = await protection.ObserveParticipationAsync(
            protection.Witnesses[0],
            [address],
            cancellationToken);

        var later = page.Participates(0);

        // WHY: Release page and protection before the following parent proof/frame finalization (await
        // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        page.Dispose();

        // WHY: Protection is released before the parent proof and frame finalization, so no retained child ownership
        // remains.
        // ReSharper disable once DisposeOnUsingVariable
        protection.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes frame before Assert.Equal(expected, initial); and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(expected, initial);
        Assert.Equal(initial, later);
        Assert.Null(source.GraphKey);
        Assert.Equal(
            typeof(SimpleEdgeKey<long>),
            GraphSourceScope.OwnerRole(source)
                .KeyBinding?.CanonicalType);

        Assert.Equal(
            1,
            GraphSourceScope.OwnerRole(source)
                .KeyBinding?.Components.Count);

        Assert.Empty(boundary.CleanupFailures);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Does not replace an older ordinary parent with the current protected parent population.</summary>
    [Theory]
    [MemberData(nameof(HistoricalParentCases))]
    public async Task AcquireAsync_HistoricalParentMembership_UsesTheOriginalRrViewAndHeader(
        string target,
        bool deleted
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, false),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await SeedAsync(context, cancellationToken);
        await context.Database.OpenConnectionAsync(cancellationToken);

        // WHY: Only this explicit Host fixture selects OFF before BEGIN. ON legitimately
        // aborts a stale-snapshot locking read with native1020 rather than exposing B0/C1.
        await MySqlTestSessionFacts.ApplySnapshotProfileAsync(context, false, cancellationToken);
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var snapshotIsolation = await MySqlTestSessionFacts.ReadSnapshotProfileAsync(context, cancellationToken);

        var parentId = deleted
            ? 11L
            : 31L;

        var original = await context
            .Set<Parent>()
            .Where(row => row.Id == parentId)
            .Select(row => row.Enabled)
            .SingleAsync(cancellationToken);

        var originalVersion = await context
            .Set<OwnerEntity>()
            .Where(row => row.Id == 7)
            .Select(row => row.Version)
            .SingleAsync(cancellationToken);

        int changed;

        await using (var writer = database.CreateContext())
        {
            changed = await writer.Database.ExecuteSqlRawAsync(
                deleted
                    ? "DELETE FROM `AuxiliaryParents` WHERE `Id` = 11"
                    : "UPDATE `AuxiliaryParents` SET `Enabled` = 1 WHERE `Id` = 31",
                cancellationToken);

            await writer.Database.ExecuteSqlRawAsync(
                "UPDATE `AuxiliaryOwners` SET `Version` = 1 WHERE `Id` = 7",
                cancellationToken);
        }

        var binding = GraphBinding.Create(context, typeof(AuxiliaryGraph));
        var source = binding.Descriptor.Sources.Single(item => item.Kind is GraphSourceKind.Window);
        var address = new MySqlGraphHostDomainProtection.SourceAddress(
            source,
            [
                deleted
                    ? 101L
                    : 103L,
            ]);

        var request = new MySqlGraphHostDomainProtection.DomainRequest(
            binding,
            binding.Descriptor.HostReadProofs.Single(),
            GraphInstanceKey.Of(7L),
            [address]);

        var execution = new GraphExecutionScope(
            binding.QueryOptions with { MaxRetainedSearchStates = 1000 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        // Act
        using var protection = await MySqlGraphHostDomainProtection.AcquireAsync(frame, [request], cancellationToken);
        var witness = protection.Witnesses[0];
        var initial = witness.SnapshotParticipation[0];
        var before = witness.SnapshotVersion;
        var current = witness.CurrentVersion;
        using var page = await protection.ObserveParticipationAsync(witness, [address], cancellationToken);
        var later = page.Participates(0);

        // WHY: Release page and protection before the following parent proof/frame finalization (await
        // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        page.Dispose();

        // WHY: Protection is released before the parent proof and frame finalization, so no retained child ownership
        // remains.
        // ReSharper disable once DisposeOnUsingVariable
        protection.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes frame before Assert.Equal( and the subsequent native-state/cleanup
        // assertions; the using declaration remains a failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(
            database.Target.IsMariaDb
                ? false
                : null,
            snapshotIsolation);

        Assert.Equal(1, changed);
        Assert.Equal(deleted, original);
        Assert.Equal(0L, originalVersion);
        Assert.Equal(0L, before);
        Assert.Equal(1L, current);
        Assert.Equal(deleted, initial);
        Assert.Equal(initial, later);
        Assert.Empty(boundary.CleanupFailures);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>
    /// Seeks beyond a larger ordinary parent population while retaining fewer states than candidates.
    /// </summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AcquireAsync_OrdinaryParentKeyset_CanReachALaterGraphWithABoundedStateBudget(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureRules,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await SeedParentsAsync(context, cancellationToken);

        for (var index = 0; index < 69; index++)
        {
            var graphId = 200L + index;
            var parentId = 1000L + index;
            var ruleId = 100L + index;
            await context.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO `AuxiliaryOwners` (`Id`,`Version`,`Incarnation`) VALUES ({graphId},0,{graphId})
                """,
                cancellationToken);

            await context.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO `AuxiliaryParents` (`Id`,`GraphId`,`NodeKey`,`Enabled`)
                VALUES ({parentId},{graphId},{parentId},1)
                """,
                cancellationToken);

            await context.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO `AuxiliaryRules` (`Id`,`RuleKey`,`ParentKey`,`Enabled`,`FirstFrom`,`FirstUntil`,`Period`)
                VALUES ({ruleId},5,{parentId},1,'2026-01-01','2026-01-01 00:01:00','01:00:00')
                """,
                cancellationToken);
        }

        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `AuxiliaryRules`
            (`Id`,`RuleKey`,`ParentKey`,`Enabled`,`FirstFrom`,`FirstUntil`,`Period`)
            VALUES (1000,5,1,1,'2026-01-01','2026-01-01 00:01:00','01:00:00')
            """,
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `AuxiliaryRuleWindows` (`Id`,`RuleKey`,`Enabled`,`Start`,`End`)
            VALUES (207,5,1,NULL,NULL)
            """,
            cancellationToken);

        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(RuleGraph));
        var source = binding.Descriptor.Sources.Single(item => item.Kind is GraphSourceKind.Window);
        var address = new MySqlGraphHostDomainProtection.SourceAddress(source, [207L]);
        var request = new MySqlGraphHostDomainProtection.DomainRequest(
            binding,
            binding.Descriptor.HostReadProofs.Single(),
            GraphInstanceKey.Of(7L),
            [address]);

        var execution = new GraphExecutionScope(
            binding.QueryOptions with { MaxRetainedSearchStates = 64 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        using var protection = await MySqlGraphHostDomainProtection.AcquireAsync(frame, [request], cancellationToken);
        var member = protection
            .Witnesses[0]
            .SnapshotParticipation[0];

        // WHY: Release protection before the following parent proof/frame finalization (await
        // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        protection.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes frame before Assert.True(member); and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.True(member);
        Assert.Empty(boundary.CleanupFailures);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
