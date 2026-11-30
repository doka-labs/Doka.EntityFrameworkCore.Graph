namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Requires ordinary auxiliary membership to include its actual scoped parent and proof header.</summary>
public sealed class GraphHostAuxiliaryParticipationTests
{
    private static readonly string[] s_expectedStringChildParent = ["child", "parent"];
    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Initializes the service with the borrowed Host context.</summary>
    /// <param name="fixture">Supplies isolated real native databases on each selected Testcontainers target.</param>
    public GraphHostAuxiliaryParticipationTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Provides real interval rows whose parent, child or complete physical address differs.</summary>
    public static TheoryData<string, bool, string> IntervalCases
    {
        get
        {
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            var scenarios = new[]
            {
                "member",
                "foreign-parent",
                "filtered-parent",
                "orphan",
                "filtered-child",
                "missing",
            };

            var result = new TheoryData<string, bool, string>();

            foreach (var targetValue in targets)
            {
                foreach (var scenarioValue in scenarios)
                {
                    result.Add(targetValue.Alias, false, scenarioValue);
                    result.Add(targetValue.Alias, true, scenarioValue);
                }
            }

            return result;
        }
    }

    /// <summary>Includes ambiguous rule identities whose first physical parent belongs to another graph.</summary>
    public static TheoryData<string, long, bool> RuleWindowCases
    {
        get
        {
            var result = new TheoryData<string, long, bool>();
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            var rows = new (long Id, bool Expected)[]
            {
                (201, true),
                (202, false),
                (203, false),
                (204, false),
                (205, false),
                (206, false),
                (207, true),
            };

            foreach (var targetValue in targets)
            {
                for (var row = 0; row < rows.Length; row++)
                {
                    result.Add(targetValue.Alias, rows[row].Id, rows[row].Expected);
                }
            }

            return result;
        }
    }

    /// <summary>Provides valid, foreign, excluded and absent duration owners and child rows.</summary>
    public static TheoryData<string, long, bool> DurationCases
    {
        get
        {
            var result = new TheoryData<string, long, bool>();
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            foreach (var targetValue in targets)
            {
                result.Add(targetValue.Alias, 301, true);
                result.Add(targetValue.Alias, 302, false);
                result.Add(targetValue.Alias, 303, false);
                result.Add(targetValue.Alias, 304, false);
                result.Add(targetValue.Alias, 305, false);
            }

            return result;
        }
    }

    /// <summary>Exercises a Host codec whose stored layout cannot supply server-decomposed endpoints.</summary>
    public static TheoryData<string, long, bool> AtomicOwnerCases
    {
        get
        {
            var result = new TheoryData<string, long, bool>();
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            foreach (var targetValue in targets)
            {
                result.Add(targetValue.Alias, 401, true);
                result.Add(targetValue.Alias, 402, true);
                result.Add(targetValue.Alias, 403, false);
                result.Add(targetValue.Alias, 404, false);
                result.Add(targetValue.Alias, 405, false);
                result.Add(targetValue.Alias, 406, false);
                result.Add(targetValue.Alias, 407, false);
            }

            return result;
        }
    }

    /// <summary>Requires an explicit captured parent declaration without widening the child's own coverage.</summary>
    public static TheoryData<string, bool> HeaderUnionCases
    {
        get
        {
            var result = new TheoryData<string, bool>();
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            foreach (var targetValue in targets)
            {
                result.Add(targetValue.Alias, false);
                result.Add(targetValue.Alias, true);
            }

            return result;
        }
    }

    /// <summary>Provides externally deleted or newly admitted parents under a fixed ordinary RR view.</summary>
    public static TheoryData<string, bool> HistoricalParentCases
    {
        get
        {
            var result = new TheoryData<string, bool>();
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            foreach (var targetValue in targets)
            {
                result.Add(targetValue.Alias, false);
                result.Add(targetValue.Alias, true);
            }

            return result;
        }
    }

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

    /// <summary>Uses one authentic source read whose child and parent each retain their own explicit proof.</summary>
    [Theory]
    [MemberData(nameof(HeaderUnionCases))]
    public async Task ProtectAsync_SeparateExplicitChildAndParentHeaders_FormOneAuthenticOrdinaryUnion(
        string target,
        bool closeParent
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, ownGraphScope: false, separateProofs: true),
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
        var address = new MySqlGraphHostDomainProtection.SourceAddress(source, [101L]);
        var child = binding.Descriptor.HostReadProofs.Single(proof => proof.Name is "child");
        var parent = binding.Descriptor.HostReadProofs.Single(proof => proof.Name is "parent");
        List<MySqlGraphHostDomainProtection.DomainRequest> requests =
        [
            new(binding, child, GraphInstanceKey.Of(7L), [address]),
        ];

        if (closeParent)
        {
            requests.Add(
                new MySqlGraphHostDomainProtection.DomainRequest(binding, parent, GraphInstanceKey.Of(7L), []));
        }

        var execution = new GraphExecutionScope(
            binding.QueryOptions with { MaxRetainedSearchStates = 1000 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var guard = new MySqlGraphNativeProofGuard(frame);
        var membership = false;
        var headerCount = 0;
        var names = Array.Empty<string>();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            await guard.ProtectAsync(requests, cancellationToken);
            using var maintenance = await MySqlGraphWriteProtection.InspectAsync(
                frame,
                binding,
                7L,
                [source],
                guard,
                cancellationToken);

            var read = await guard.OpenSourceReadAsync(maintenance.Protection, source, cancellationToken);
            using var page = await guard.ObserveSourceBeforeAsync(read, [address], cancellationToken);
            membership = page.Participates(0);
            headerCount = read.Observations.Count;
            names = read
                .Observations
                .Select(observation => observation.Request.Proof.Name)
                .Order()

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray();

            // WHY: Release page before the following parent proof/frame finalization (guard.SealSourceBefore(););
            // otherwise retained child ownership changes the tested completion/accounting boundary.
            // ReSharper disable once DisposeOnUsingVariable
            page.Dispose();
            guard.SealSourceBefore();
            await guard.VerifyUnchangedAsync(cancellationToken);
            await frame.CompleteAsync(cancellationToken);
            guard.Complete(frame);
        });

        if (failure is not null)
        {
            await frame.CompensateAsync(failure, cancellationToken);
        }

        // WHY: The Act phase deliberately closes guard and frame before Assert.Single(child.SourcePaths); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        guard.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Single(child.SourcePaths);
        Assert.Single(parent.SourcePaths);
        Assert.DoesNotContain(source.Path, parent.SourcePaths);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);

        if (closeParent)
        {
            Assert.Null(failure);
            Assert.True(membership);
            Assert.Equal(2, headerCount);
            Assert.Equal(s_expectedStringChildParent, names);
        }
        else
        {
            Assert.Equal(
                GraphMutationRejectionReason.StateInvariantViolation,
                Assert.IsType<GraphMutationRejectedException>(failure)
                    .Reason);

            Assert.Same(failure, boundary.PrimaryFailure);
            Assert.False(membership);
            Assert.Equal(0, headerCount);
        }
    }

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

    private static async Task SeedAsync(
        DbContext context,
        CancellationToken cancellationToken
    )
    {
        await SeedParentsAsync(context, cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `AuxiliaryWindows` (`Id`,`GraphId`,`ParentKey`,`Enabled`,`Start`,`End`)
            VALUES
            (101,7,1,1,NULL,NULL),(102,7,2,1,NULL,NULL),(103,7,3,1,NULL,NULL),(104,7,4,1,NULL,NULL),(105,7,
            1,0,NULL,NULL)
            """,
            cancellationToken);
    }

    private static async Task SeedParentsAsync(
        DbContext context,
        CancellationToken cancellationToken
    )
    {
        // WHY: These committed real baseline rows precede the tested Host frame. Seeding
        // must not fabricate a selected-proof save permission or bypass the native coordinator.
        await context.Database.ExecuteSqlRawAsync(
            """INSERT INTO `AuxiliaryOwners` (`Id`,`Version`,`Incarnation`) VALUES (7,0,70),(8,0,80)""",
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `AuxiliaryParents` (`Id`,`GraphId`,`NodeKey`,`Enabled`)
            VALUES (11,7,1,1),(21,8,2,1),(31,7,3,0)
            """,
            cancellationToken);
    }

    private static void Configure(
        ModelBuilder model,
        bool ownGraphScope,
        bool separateProofs = false
    )
    {
        ConfigureParents(model);
        model
            .Entity<Window>()
            .ToTable("AuxiliaryWindows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Window>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model.HasGraph<AuxiliaryGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<OwnerEntity>(owner => owner
                .HasGraphKey(row => row.Id)
                .HasVersion(row => row.Version)
                .HasIncarnation(row => row.Incarnation));

            graph.HostNodes<Parent>(parent => parent
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.NodeKey)
                .WhereSource(row => row.Enabled)
                .Validity(validity => validity
                    .MultipleIntervals()
                    .Intervals<Window>(window =>
                    {
                        window
                            .HasNodeKey(row => row.ParentKey)
                            .WhereSource(row => row.Enabled)
                            .HasWindow(row => row.Start, row => row.End);

                        if (ownGraphScope)
                        {
                            window.HasGraphKey(row => row.GraphId);
                        }
                    })));

            if (separateProofs)
            {
                graph.HasHostReadProof<long>(
                    "child",
                    proof => proof
                        .FromInstance<OwnerEntity>()
                        .Windows<Window>());

                graph.HasHostReadProof<long>(
                    "parent",
                    proof => proof
                        .FromInstance<OwnerEntity>()
                        .HostNodes<Parent>());
            }
            else
            {
                graph.HasHostReadProof<long>(
                    "auxiliary-domain",
                    proof => proof
                        .FromInstance<OwnerEntity>()
                        .HostNodes<Parent>()
                        .Windows<Window>());
            }
        });
    }

    private static void ConfigureParents(
        ModelBuilder model
    )
    {
        model
            .Entity<OwnerEntity>()
            .ToTable("AuxiliaryOwners")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<OwnerEntity>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<Parent>()
            .ToTable("AuxiliaryParents")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Parent>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<Parent>()
            .HasIndex(row => new
            {
                row.GraphId,
                row.NodeKey,
            })
            .IsUnique();
    }

    private static void ConfigureRules(
        ModelBuilder model
    )
    {
        ConfigureParents(model);
        model
            .Entity<Rule>()
            .ToTable("AuxiliaryRules")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Rule>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<RuleWindow>()
            .ToTable("AuxiliaryRuleWindows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<RuleWindow>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model.HasGraph<RuleGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<OwnerEntity>(owner => owner
                .HasGraphKey(row => row.Id)
                .HasVersion(row => row.Version)
                .HasIncarnation(row => row.Incarnation));

            graph.HostNodes<Parent>(parent => parent
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.NodeKey)
                .WhereSource(row => row.Enabled)
                .Validity(validity => validity
                    .MultipleIntervals()
                    .Recurring<Rule>(rule => rule
                        .HasNodeKey(row => row.ParentKey)
                        .HasRuleKey(row => row.RuleKey)
                        .WhereSource(row => row.Enabled)
                        .OnClearDeleteRow()
                        .Read(row => new GraphRecurrence.UtcPeriodic(
                            new GraphTimeWindow(row.FirstFrom, row.FirstUntil),
                            row.Period,
                            new GraphRecurrenceBounds(null, null, null)))
                        .Exceptions<RuleWindow>(window => window
                            .HasRuleKey(row => row.RuleKey)
                            .WhereSource(row => row.Enabled)
                            .HasWindow(row => row.Start, row => row.End)))));

            graph.HasHostReadProof<long>(
                "rule-domain",
                proof => proof
                    .FromInstance<OwnerEntity>()
                    .HostNodes<Parent>()
                    .Recurrences<Rule>()
                    .Windows<RuleWindow>());
        });
    }

    private static void ConfigureDurations(
        ModelBuilder model
    )
    {
        ConfigureParents(model);
        model
            .Entity<Edge>()
            .ToTable("AuxiliaryEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Edge>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<Duration>()
            .ToTable("AuxiliaryDurations")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Duration>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<Duration>()
            .Property(row => row.Kind)
            .HasConversion<byte>();

        model.HasGraph<DurationGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph();

            graph.Instances<OwnerEntity>(owner => owner
                .HasGraphKey(row => row.Id)
                .HasVersion(row => row.Version)
                .HasIncarnation(row => row.Incarnation));

            graph.HostNodes<Parent>(parent => parent
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.NodeKey)
                .WhereSource(row => row.Enabled));

            graph.Edges<Edge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.FromKey)
                .HasTarget(row => row.ToKey)
                .WhereSource(row => row.Enabled)
                .Durations(
                    DurationGraph.Travel,
                    duration => duration.Segments<Duration>(section => section
                        .HasEdgeKey(row => row.EdgeKey)
                        .WhereSource(row => row.Enabled)
                        .HasWindow(row => row.Start, row => row.End)
                        .HasKind(row => row.Kind)
                        .HasBaseDuration(row => row.Base)
                        .HasLinearOrigin(row => row.Origin)
                        .HasLinearRate(row => row.Change, row => row.Elapsed))));

            graph.HasHostReadProof<long>(
                "duration-domain",
                proof => proof
                    .FromInstance<OwnerEntity>()
                    .HostNodes<Parent>()
                    .Edges<Edge>()
                    .DurationSections<Duration>());
        });
    }

    private static void ConfigureAtomic(
        ModelBuilder model
    )
    {
        ConfigureParents(model);
        model
            .Entity<SimpleEdge>()
            .ToTable("AuxiliarySimpleEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<SimpleEdge>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<SimpleEdge>()
            .Property(row => row.Direction)
            .HasMaxLength(16)
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<AtomicWindow>()
            .ToTable("AuxiliaryAtomicWindows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<AtomicWindow>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<AtomicWindow>()
            .Property(row => row.Owner)
            .HasConversion(
                new ValueConverter<SimpleEdgeKey<long>, string>(
                    value => AtomicGraph.Encode(value),
                    value => AtomicGraph.Decode(value)))
            .HasMaxLength(96)
            .UseCollation("utf8mb4_unicode_ci");

        model.HasGraph<AtomicGraph>(graph =>
        {
            graph.IsMixed();
            graph.Instances<OwnerEntity>(owner => owner
                .HasGraphKey(row => row.Id)
                .HasVersion(row => row.Version)
                .HasIncarnation(row => row.Incarnation));

            graph.HostNodes<Parent>(parent => parent
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.NodeKey)
                .WhereSource(row => row.Enabled));

            graph.Edges<SimpleEdge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.FromKey)
                .HasTarget(row => row.ToKey)
                .HasKind(row => row.Direction, "outbound", "mutual")
                .WhereSource(row => row.Enabled)
                .Validity(validity => validity
                    .MultipleIntervals()
                    .Intervals<AtomicWindow>(window => window
                        .HasEdgeKey(row => row.Owner)
                        .WhereSource(row => row.Enabled)
                        .HasWindow(row => row.Start, row => row.End))));

            graph.HasHostReadProof<long>(
                "atomic-domain",
                proof => proof
                    .FromInstance<OwnerEntity>()
                    .HostNodes<Parent>()
                    .Edges<SimpleEdge>()
                    .Windows<AtomicWindow>());
        });
    }

    /// <summary>Uses separate mapped instance, public node and physical row identities.</summary>
    public sealed class AuxiliaryGraph : GraphAccess<long, long>;

    /// <summary>
    /// Uses two inherited auxiliary levels with a physical rule identity distinct from its canonical key.
    /// </summary>
    public sealed class RuleGraph : GraphAccess<long, long>;

    /// <summary>Uses a named original edge as the independent parent of a duration profile.</summary>
    public sealed class DurationGraph : GraphAccess<long, long, long>
    {
        /// <summary>Identifies the explicitly configured duration profile.</summary>
        public static readonly GraphDurations Travel = new("travel");
    }

    /// <summary>Uses an opaque Host converter for an auxiliary simple-edge owner.</summary>
    public sealed class AtomicGraph : GraphAccess<long, long>
    {
        /// <summary>Encodes the Host representation with reversed hexadecimal endpoint positions.</summary>
        /// <param name="value">The complete typed canonical owner.</param>
        /// <returns>The reversible Host storage value.</returns>
        public static string Encode(
            SimpleEdgeKey<long> value
        ) => FormattableString.Invariant($"v:{(int)value.Kind}:{value.Second:X}:{value.First:X}");

        /// <summary>Decodes only the Host-owned representation through its actual configured converter.</summary>
        /// <param name="value">The stored Host value.</param>
        /// <returns>The complete typed canonical owner.</returns>
        public static SimpleEdgeKey<long> Decode(
            string value
        )
        {
            var parts = value.Split(':');

            if (parts is not ["v", _, _, _])
            {
                throw new ArgumentException("The Host owner value has an invalid complete shape.", nameof(value));
            }

            return new SimpleEdgeKey<long>(
                long.Parse(parts[3], NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                long.Parse(parts[2], NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                (EdgeKind)int.Parse(parts[1], CultureInfo.InvariantCulture));
        }
    }

    /// <summary>Stores the actual selected mapped proof components.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class OwnerEntity
    {
        /// <summary>Gets or sets the complete graph identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the selected Host version.</summary>
        public long Version { get; set; }

        /// <summary>Gets or sets the independent selected Host incarnation.</summary>
        public long Incarnation { get; set; }
    }

    /// <summary>Stores a scoped parent independently of its public node key.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Parent
    {
        /// <summary>Gets or sets the complete physical primary key.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the actual graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the canonical node key referenced by interval rows.</summary>
        public long NodeKey { get; set; }

        /// <summary>Gets or sets ordinary parent source participation.</summary>
        public bool Enabled { get; set; }
    }

    /// <summary>Stores interval rows with no independent graph-scope column.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Window
    {
        /// <summary>Gets or sets the complete physical primary key.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the optional explicitly mapped graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the declared canonical parent node identity.</summary>
        public long ParentKey { get; set; }

        /// <summary>Gets or sets ordinary child source participation.</summary>
        public bool Enabled { get; set; }

        /// <summary>Gets or sets the inclusive lower interval bound.</summary>
        public DateTime? Start { get; set; }

        /// <summary>Gets or sets the exclusive upper interval bound.</summary>
        public DateTime? End { get; set; }
    }

    /// <summary>Stores recurrence owners whose complete graph scope is inherited from their nodes.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Rule
    {
        /// <summary>Gets or sets the complete physical row identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the canonical rule identity referenced by exception intervals.</summary>
        public long RuleKey { get; set; }

        /// <summary>Gets or sets the canonical parent node key.</summary>
        public long ParentKey { get; set; }

        /// <summary>Gets or sets ordinary rule source participation.</summary>
        public bool Enabled { get; set; }

        /// <summary>Gets or sets the first available interval's start.</summary>
        public DateTime FirstFrom { get; set; }

        /// <summary>Gets or sets the first available interval's end.</summary>
        public DateTime FirstUntil { get; set; }

        /// <summary>Gets or sets the elapsed repeat period.</summary>
        public TimeSpan Period { get; set; }
    }

    /// <summary>Stores an exception interval with no direct graph or node address.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class RuleWindow
    {
        /// <summary>Gets or sets the complete physical row identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the declared canonical recurrence owner.</summary>
        public long RuleKey { get; set; }

        /// <summary>Gets or sets ordinary exception source participation.</summary>
        public bool Enabled { get; set; }

        /// <summary>Gets or sets the inclusive lower interval bound.</summary>
        public DateTime? Start { get; set; }

        /// <summary>Gets or sets the exclusive upper interval bound.</summary>
        public DateTime? End { get; set; }
    }

    /// <summary>Stores a named original with explicit graph scope and ordinary source participation.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Edge
    {
        /// <summary>Gets or sets the actual original identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the source node key.</summary>
        public long FromKey { get; set; }

        /// <summary>Gets or sets the target node key.</summary>
        public long ToKey { get; set; }

        /// <summary>Gets or sets ordinary original source participation.</summary>
        public bool Enabled { get; set; }
    }

    /// <summary>Stores finite duration rows whose graph scope is inherited from their named original.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Duration
    {
        /// <summary>Gets or sets the complete physical row identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the declared canonical edge owner.</summary>
        public long EdgeKey { get; set; }

        /// <summary>Gets or sets ordinary duration source participation.</summary>
        public bool Enabled { get; set; }

        /// <summary>Gets or sets the inclusive departure bound.</summary>
        public DateTime? Start { get; set; }

        /// <summary>Gets or sets the exclusive departure bound.</summary>
        public DateTime? End { get; set; }

        /// <summary>Gets or sets the finite duration section kind.</summary>
        public GraphDurationSectionKind Kind { get; set; }

        /// <summary>Gets or sets the reference duration.</summary>
        public TimeSpan Base { get; set; }

        /// <summary>Gets or sets the reference instant for a linear section.</summary>
        public DateTime Origin { get; set; }

        /// <summary>Gets or sets the signed rate numerator.</summary>
        public long Change { get; set; }

        /// <summary>Gets or sets the positive elapsed-tick denominator.</summary>
        public long Elapsed { get; set; }
    }

    /// <summary>Stores actual mixed simple originals with custom textual structural-kind constants.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SimpleEdge
    {
        /// <summary>Gets or sets the complete physical row identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the first canonical endpoint.</summary>
        public long FromKey { get; set; }

        /// <summary>Gets or sets the second canonical endpoint.</summary>
        public long ToKey { get; set; }

        /// <summary>Gets or sets the custom mapped structural kind.</summary>
        public string Direction { get; set; } = string.Empty;

        /// <summary>Gets or sets ordinary original participation.</summary>
        public bool Enabled { get; set; }
    }

    /// <summary>Stores an auxiliary row whose complete owner is one converted atomic property.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class AtomicWindow
    {
        /// <summary>Gets or sets the complete physical row identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the typed atomic canonical owner.</summary>
        public SimpleEdgeKey<long> Owner { get; set; }

        /// <summary>Gets or sets ordinary child participation.</summary>
        public bool Enabled { get; set; }

        /// <summary>Gets or sets the inclusive availability bound.</summary>
        public DateTime? Start { get; set; }

        /// <summary>Gets or sets the exclusive availability bound.</summary>
        public DateTime? End { get; set; }
    }
}
