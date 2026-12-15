namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class SharedTableReadBasisTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Genuine protected pages retain complete native PK positions and exact EF admission.</summary>
    [Theory]
    [MemberData(nameof(Shapes))]
    public async Task InspectAsync_SharedSources_MatchOrdinaryEfAcrossNativePages(
        string target,
        bool required,
        bool principal,
        bool configured
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, required, principal, configured, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        using var counter = new PayloadCounter();
        var expected = principal
            ? await context
                .Set<Principal>()
                .Where(row => row.GraphId == 7 && row.Enabled)
                .OrderBy(row => row.Id)
                .Select(row => new object?[]
                {
                    row.Id, row.Storage, row.Payload, EF.Property<int?>(row, "payload"),
                })
                .ToListAsync(cancellationToken)
            : await context
                .Set<Detail>()
                .Where(row => row.GraphId == 7 && row.Enabled)
                .OrderBy(row => row.Id)
                .Select(row => new object?[]
                {
                    row.Id, row.Storage, row.Payload, EF.Property<int?>(row, "payload"),
                })
                .ToListAsync(cancellationToken);

        var expectedCalls = counter.Calls;
        counter.Calls = 0;
        var binding = GraphBinding.Create(context, typeof(SharedGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var guard = configured
            ? new MySqlGraphNativeProofGuard(frame)
            : null;

        if (guard is not null)
        {
            var proof = Assert.Single(binding.Descriptor.HostReadProofs);
            await guard.ProtectAsync(
                [new MySqlGraphHostDomainProtection.DomainRequest(binding, proof, GraphInstanceKey.Of(7L), [])],
                cancellationToken);
        }

        List<object?[]> actual = [];
        var properties = new[]
        {
            source.Metadata.FindProperty(nameof(Detail.Id))!,
            source.Metadata.FindProperty(nameof(Detail.Storage))!,
            source.Metadata.FindProperty(nameof(Detail.Payload))!,
            source.Metadata.FindProperty("payload")!,
        };

        using var observation = database.Probe.Observe();

        // Act
        using (var scope = await MySqlGraphWriteProtection.InspectAsync(
            frame,
            binding,
            7L,
            [source],
            guard,
            cancellationToken))
        {
            using var current = scope.OpenSource(source, properties);
            var ended = false;

            for (var turn = 0; turn < 8; turn++)
            {
                using var page = await current.ReadAsync(1, cancellationToken);

                if (page is null)
                {
                    ended = true;

                    break;
                }

                Assert.Equal(1, page.Count);
                actual.Add(
                    properties
                        .Select(property => page.Root.Value(page[0], property))

                        // WHY: Keep this eager materialization explicit instead of using a spread.
                        // ReSharper disable once UseCollectionExpression
                        .ToArray());
            }

            Assert.True(ended);
            await scope.ValidateCapturedProofsAsync(cancellationToken);
        }

        await CompleteGuardAsync(frame, guard, cancellationToken);

        // Assert
        Assert.Equal(
            principal && !required
                ? new long[] { 11, 12, 13, 94 }
                : [11L, 12L, 13L],
            expected.Select(row => (long)row[0]!));

        Assert.Equal(expected.Count, actual.Count);
        Assert.Equal(expectedCalls, counter.Calls);
        actual = actual
            .OrderBy(row => (long)row[0]!)

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToList();

        for (var index = 0; index < actual.Count; index++)
        {
            Assert.Equal(expected[index], actual[index]);
            Assert.Equal(100L, actual[index][1]);
        }

        Assert.Throws<GraphQueryException>(() => MySqlGraphWriterSourceQuery.ValidatePhysicalShape(source.Metadata));
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>A source used only inside membership still requires fresh presence facts after native MDL.</summary>
    [Theory]
    [MemberData(nameof(Populations))]
    public async Task InspectAsync_MembershipOnlySource_RequiresFreshNativePresenceFacts(
        string target,
        bool drift
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, false, false, false, cancellationToken);
        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);

        if (drift)
        {
            await MaintenanceFixture.ExecuteAsync(
                context,
                "ALTER TABLE `SharedRows` MODIFY `PresenceMarker` int unsigned NULL",
                cancellationToken);
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(SharedGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        List<int> admitted = [];
        var composed = false;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var scope = await MySqlGraphWriteProtection.InspectAsync(
                frame,
                binding,
                7L,
                [source],
                null,
                cancellationToken);

            using var current = scope.OpenSource(source);
            var inner = current.CurrentQuery();
            var edge = Expression.Parameter(inner.ElementType, "membershipEdge");
            var node = Expression.Parameter(typeof(Node), "membershipNode");
            var match = Expression.Equal(
                Expression.Property(edge, nameof(Detail.From)),
                Expression.Property(node, nameof(Node.Id)));

            var nodes = MySqlGraphSourceQuery.Where(
                context.Set<Node>(),
                Expression.Lambda(MySqlGraphSourceQuery.Any(inner, Expression.Lambda(match, edge)), node));

            var selected = MySqlGraphSourceQuery.Select<int>(
                nodes,
                Expression.Lambda(Expression.Property(node, nameof(Node.Id)), node));

            composed = true;
            using var rows = await MySqlGraphRows<int>.ReadAsync(
                selected,
                execution,
                8,
                lease: frame.Lease,
                cancellationToken: cancellationToken);

            if (rows is not null)
            {
                admitted.AddRange(rows.Rows);
            }
        });

        if (failure is null)
        {
            await frame.CompleteAsync(cancellationToken);
        }
        else
        {
            await frame.CompensateAsync(failure, CancellationToken.None);
        }

        // Assert
        if (drift)
        {
            Assert.IsType<GraphQueryException>(failure);
            Assert.False(composed);
            Assert.Empty(admitted);
        }
        else
        {
            Assert.Null(failure);
            Assert.True(composed);
            Assert.Equal([1], admitted);
        }

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    /// <summary>Nullable unshared columns contribute an OR group alongside the required-column conjunction.</summary>
    [Theory]
    [MemberData(nameof(Populations))]
    public async Task InspectAsync_NullableUnsharedPresence_MatchesTheOrdinaryEfSource(
        string target,
        bool configured
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(
            target,
            false,
            false,
            configured,
            cancellationToken,
            nullablePresence: true);

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var expected = await context
            .Set<Detail>()
            .Where(row => row.GraphId == 7 && row.Enabled)
            .OrderBy(row => row.Id)
            .Select(row => new object?[] { row.Id, row.Payload })
            .ToListAsync(cancellationToken);

        var binding = GraphBinding.Create(context, typeof(SharedGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var guard = configured
            ? new MySqlGraphNativeProofGuard(frame)
            : null;

        if (guard is not null)
        {
            await guard.ProtectAsync(
                [
                    new MySqlGraphHostDomainProtection.DomainRequest(
                        binding,
                        Assert.Single(binding.Descriptor.HostReadProofs),
                        GraphInstanceKey.Of(7L),
                        []),
                ],
                cancellationToken);
        }

        var properties = new[]
        {
            source.Metadata.FindProperty(nameof(Detail.Id))!, source.Metadata.FindProperty(nameof(Detail.Payload))!,
        };

        List<object?[]> actual = [];

        // Act
        using (var scope = await MySqlGraphWriteProtection.InspectAsync(
            frame,
            binding,
            7L,
            [source],
            guard,
            cancellationToken))
        {
            using var current = scope.OpenSource(source, properties);
            using var page = await current.ReadAsync(8, cancellationToken)
                ?? throw new InvalidOperationException("The nullable-presence source is absent.");

            for (var index = 0; index < page.Count; index++)
            {
                actual.Add(
                    properties
                        .Select(property => page.Root.Value(page[index], property))

                        // WHY: Keep this eager materialization explicit instead of using a spread.
                        // ReSharper disable once UseCollectionExpression
                        .ToArray());
            }
        }

        await CompleteGuardAsync(frame, guard, cancellationToken);

        // Assert
        Assert.Equal([11L, 12L, 13L], expected.Select(row => (long)row[0]!));
        AssertSameRows(expected, actual);
        AssertNullablePresence(source.Metadata);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    private static void AssertSameRows(
        List<object?[]> expected,
        List<object?[]> actual
    )
    {
        Assert.Equal(expected.Count, actual.Count);
        actual = actual
            .OrderBy(row => (long)row[0]!)

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToList();

        for (var index = 0; index < expected.Count; index++)
        {
            Assert.Equal(expected[index], actual[index]);
        }
    }

    private static void AssertNullablePresence(
        IEntityType entity
    )
    {
        var presence = GraphModelFactSelection.ImplicitPresence(entity);
        Assert.Equal(
            "NullablePresence",
            Assert.Single(presence.AnyNonNull)
                .Name);

        Assert.DoesNotContain(
            presence.Required,
            property => property.Name is nameof(Detail.Cost) or nameof(Detail.PresenceMarker));
    }
}
