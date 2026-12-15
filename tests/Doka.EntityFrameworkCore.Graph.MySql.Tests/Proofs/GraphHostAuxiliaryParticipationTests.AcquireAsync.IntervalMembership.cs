namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostAuxiliaryParticipationTests
{
    /// <summary>Never treats an interval's physical existence as unscoped graph participation.</summary>
    [Theory]
    [MemberData(nameof(IntervalCases))]
    public async Task AcquireAsync_IntervalMembership_RequiresItsChildAndActualScopedParent(
        string target,
        bool ownGraphScope,
        string scenario
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, ownGraphScope),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await SeedAsync(context, cancellationToken);
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(AuxiliaryGraph));
        var source = binding.Descriptor.Sources.Single(item => item.Kind is GraphSourceKind.Window);
        var proof = binding.Descriptor.HostReadProofs.Single();
        var address = scenario switch
        {
            "member" => 101L,
            "foreign-parent" => 102L,
            "filtered-parent" => 103L,
            "orphan" => 104L,
            "filtered-child" => 105L,
            "missing" => 999L,
            _ => throw new ArgumentException("Unknown auxiliary participation case.", nameof(scenario)),
        };

        var consumed = new MySqlGraphHostDomainProtection.SourceAddress(source, [address]);
        var request = new MySqlGraphHostDomainProtection.DomainRequest(
            binding,
            proof,
            GraphInstanceKey.Of(7L),
            [consumed]);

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
        var witness = protection.Witnesses[0];
        var initial = witness.SnapshotParticipation[0];
        using var page = await protection.ObserveParticipationAsync(witness, [consumed], cancellationToken);
        var later = page.Participates(0);
        var snapshot = witness.SnapshotVersion;
        var current = witness.CurrentVersion;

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

        // WHY: The Act phase deliberately closes frame before Assert.Equal(scenario is "member", initial); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(scenario is "member", initial);
        Assert.Equal(initial, later);
        Assert.Equal(0L, snapshot);
        Assert.Equal(0L, current);
        Assert.Equal(ownGraphScope, source.GraphKey is not null);
        Assert.Equal(
            2,
            GraphSourceScope.Resolve(binding.Descriptor, source)
                .Count);

        Assert.True(boundary.HasQualifiedRollbackMarker);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>
    /// Reads every ordinary parent candidate through exception, rule and graph-scoped node membership.
    /// </summary>
    [Theory]
    [MemberData(nameof(RuleWindowCases))]
    public async Task AcquireAsync_RuleExceptionMembership_RetainsTheCompleteOrdinaryOwnerChain(
        string target,
        long rowId,
        bool expected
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
        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `AuxiliaryRules`
            (`Id`,`RuleKey`,`ParentKey`,`Enabled`,`FirstFrom`,`FirstUntil`,`Period`)
            VALUES
            (1,1,1,1,'2026-01-01','2026-01-01 00:01:00','01:00:00'),(2,2,2,1,'2026-01-01',
            '2026-01-01 00:01:00','01:00:00'),(3,3,1,0,'2026-01-01','2026-01-01 00:01:00','01:00:00'),(4,4,
            3,1,'2026-01-01','2026-01-01 00:01:00','01:00:00'),(5,5,2,1,'2026-01-01','2026-01-01 00:01:00',
            '01:00:00'),(6,5,1,1,'2026-01-01','2026-01-01 00:01:00','01:00:00')
            """,
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `AuxiliaryRuleWindows` (`Id`,`RuleKey`,`Enabled`,`Start`,`End`)
            VALUES
            (201,1,1,NULL,NULL),(202,2,1,NULL,NULL),(203,3,1,NULL,NULL),(204,4,1,NULL,NULL),(205,99,1,NULL,
            NULL),(206,1,0,NULL,NULL),(207,5,1,NULL,NULL)
            """,
            cancellationToken);

        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(RuleGraph));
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
        Assert.Equal(
            3,
            GraphSourceScope.Resolve(binding.Descriptor, source)
                .Count);

        Assert.Empty(boundary.CleanupFailures);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Includes an unscoped duration row only through its ordinary graph-scoped named edge.</summary>
    [Theory]
    [MemberData(nameof(DurationCases))]
    public async Task AcquireAsync_DurationMembership_RequiresItsExactOrdinaryEdgeOwner(
        string target,
        long rowId,
        bool expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureDurations,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await SeedParentsAsync(context, cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            """INSERT INTO `AuxiliaryParents` (`Id`,`GraphId`,`NodeKey`,`Enabled`) VALUES (41,7,4,1),(51,8,5,1)""",
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `AuxiliaryEdges` (`Id`,`GraphId`,`FromKey`,`ToKey`,`Enabled`)
            VALUES (1,7,1,4,1),(2,8,2,5,1),(3,7,1,4,0)
            """,
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `AuxiliaryDurations`
            (`Id`,`EdgeKey`,`Enabled`,`Start`,`End`,`Kind`,`Base`,`Origin`,`Change`,`Elapsed`)
            VALUES
            (301,1,1,NULL,NULL,0,'00:00:10','2026-01-01',0,1),(302,2,1,NULL,NULL,0,'00:00:10','2026-01-01',
            0,1),(303,3,1,NULL,NULL,0,'00:00:10','2026-01-01',0,1),(304,99,1,NULL,NULL,0,'00:00:10',
            '2026-01-01',0,1),(305,1,0,NULL,NULL,0,'00:00:10','2026-01-01',0,1)
            """,
            cancellationToken);

        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(DurationGraph));
        var source = binding.Descriptor.Sources.Single(item => item.Kind is GraphSourceKind.DurationSection);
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
            2,
            GraphSourceScope.Resolve(binding.Descriptor, source)
                .Count);

        Assert.Empty(boundary.CleanupFailures);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
