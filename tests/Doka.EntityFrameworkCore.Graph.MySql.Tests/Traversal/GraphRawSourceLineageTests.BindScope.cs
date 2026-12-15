namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphRawSourceLineageTests
{
    /// <summary>A nullable SQL slot invokes its null-converting codec with the actual default provider value.</summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task BindScope_JointModelNullableConverter_MatchesOrdinaryEfDefaultProviderSemantics(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken, nullableModel: true);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var state = new NullReadState();
        var previous = s_nullReads.Value;
        s_nullReads.Value = state;

        try
        {
            var expected = await context
                .Set<RawLineageEdge>()
                .Where(value => value.GraphId == 7 && value.Id == 11)
                .Select(value => EF.Property<int?>(value, "NullableNumber"))
                .SingleAsync(cancellationToken);

            Assert.Equal(17, expected);
            Assert.Equal(1, state.Calls);
            state.Calls = 0;
            var binding = GraphBinding.Create(context, typeof(RawLineageGraph));
            var execution = new GraphExecutionScope(
                new GraphQueryOptions { MaxRetainedSearchStates = 2048 },
                cancellationToken);

            var boundary = new MySqlGraphMutationBoundary();
            await using var frame = await MySqlGraphMutationScope.OpenAsync(
                binding,
                execution,
                boundary,
                cancellationToken);

            using var scope = await MySqlGraphWriteProtection.InspectAsync(
                frame,
                binding,
                7L,
                MySqlGraphFeatureSource.RequiredSources(binding.Descriptor),
                null,
                cancellationToken);

            var source = binding.Descriptor.Sources.Single(value => value.Kind is GraphSourceKind.Edge);
            var property = source.Metadata.FindProperty("NullableNumber")!;
            state.Calls = 0;
            using var observation = database.Probe.Observe();
            object? actual;

            // Act
            using (var current = MySqlGraphWriterSourceQuery.BindScope(
                frame,
                source,
                GraphInstanceKey.Of(7L),
                MySqlGraphWriterLock.Share))
            {
                using var rows = await current.ReadAsync(execution, 1, cancellationToken)
                    ?? throw new InvalidOperationException("The genuine nullable model source row is missing.");

                actual = current.Value(rows[0], property);
            }

            // WHY: Release source/feature view ownership before completing or compensating the native frame and
            // checking the retained-state ledger.
            // ReSharper disable once DisposeOnUsingVariable
            scope.Dispose();
            await frame.CompleteAsync(cancellationToken);

            // Assert
            Assert.Equal(expected, Assert.IsType<int>(actual));
            Assert.Equal(1, state.Calls);
            Assert.Equal(0L, execution.RetainedRecords);
            Assert.Empty(context.ChangeTracker.Entries());
            Assert.Equal(0, database.Probe.OpenReaders);
            Assert.Equal(0, database.Probe.HostConstructions);
            Assert.Equal(0, database.Probe.HostMaterializations);
        }
        finally
        {
            s_nullReads.Value = previous;
        }
    }

    /// <summary>A null-converter fault preserves identity and closes its original native page resources.</summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task BindScope_JointModelNullableConverterFailure_PreservesIdentityAndReleasesOwnership(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken, nullableModel: true);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var sentinel = new InvalidOperationException("Native nullable model converter fault.");
        var state = new NullReadState();
        var previous = s_nullReads.Value;
        s_nullReads.Value = state;

        try
        {
            var binding = GraphBinding.Create(context, typeof(RawLineageGraph));
            var execution = new GraphExecutionScope(
                new GraphQueryOptions { MaxRetainedSearchStates = 2048 },
                cancellationToken);

            var boundary = new MySqlGraphMutationBoundary();
            await using var frame = await MySqlGraphMutationScope.OpenAsync(
                binding,
                execution,
                boundary,
                cancellationToken);

            using var scope = await MySqlGraphWriteProtection.InspectAsync(
                frame,
                binding,
                7L,
                MySqlGraphFeatureSource.RequiredSources(binding.Descriptor),
                null,
                cancellationToken);

            var source = binding.Descriptor.Sources.Single(value => value.Kind is GraphSourceKind.Edge);
            state.Calls = 0;
            state.Failure = sentinel;
            using var observation = database.Probe.Observe();
            Exception? failure;

            // Act
            using (var current = MySqlGraphWriterSourceQuery.BindScope(
                frame,
                source,
                GraphInstanceKey.Of(7L),
                MySqlGraphWriterLock.Share))
            {
                failure = await Record.ExceptionAsync(async () =>
                {
                    using var rows = await current.ReadAsync(execution, 1, cancellationToken);
                });
            }

            state.Failure = null;

            // WHY: Release source/feature view ownership before completing or compensating the native frame and
            // checking the retained-state ledger.
            // ReSharper disable once DisposeOnUsingVariable
            scope.Dispose();
            Assert.NotNull(failure);
            await frame.CompensateAsync(failure, CancellationToken.None);

            // Assert
            Assert.Same(sentinel, failure);
            Assert.Same(sentinel, boundary.PrimaryFailure);
            Assert.Equal(1, state.Calls);
            Assert.Equal(0L, execution.RetainedRecords);
            Assert.Empty(context.ChangeTracker.Entries());
            Assert.Equal(0, database.Probe.OpenReaders);
            Assert.Equal(0, database.Probe.HostConstructions);
            Assert.Equal(0, database.Probe.HostMaterializations);
        }
        finally
        {
            s_nullReads.Value = previous;
        }
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Joint model reads preserve optional presence and actual TPH scope before physical projection.</summary>
    [Theory]
    [MemberData(nameof(ModelShapes))]
    public async Task BindScope_JointModelMaskedSources_MatchOrdinaryEfWithoutAdmittingPhysicalDecoys(
        string target,
        string shape
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken, modelShape: shape);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var expected = shape is "tph"
            ? await context
                .Set<DerivedRawLineageEdge>()
                .Where(value => value.GraphId == 7 && value.Enabled)
                .OrderBy(value => value.Id)
                .Select(value => new object?[] { value.Id, value.Storage, EF.Property<int?>(value, "NullableNumber") })
                .ToListAsync(cancellationToken)
            : await context
                .Set<RawLineageEdge>()
                .Where(value => value.GraphId == 7 && value.Enabled)
                .OrderBy(value => value.Id)
                .Select(value => new object?[] { value.Id, value.Storage, EF.Property<int?>(value, "NullableNumber") })
                .ToListAsync(cancellationToken);

        Assert.Equal(new long[] { 11, 12, 13 }, expected.Select(value => (long)value[0]!));
        var graphType = shape is "tph"
            ? typeof(TphRawLineageGraph)
            : typeof(RawLineageGraph);

        var binding = GraphBinding.Create(context, graphType);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 2048 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var scope = await MySqlGraphWriteProtection.InspectAsync(
            frame,
            binding,
            7L,
            MySqlGraphFeatureSource.RequiredSources(binding.Descriptor),
            null,
            cancellationToken);

        var source = binding.Descriptor.Sources.Single(value => value.Kind is GraphSourceKind.Edge);
        var fields = new[]
        {
            source.Metadata.FindProperty(nameof(RawLineageEdge.Id))!,
            source.Metadata.FindProperty(nameof(RawLineageEdge.Storage))!,
            source.Metadata.FindProperty("NullableNumber")!,
        };

        List<object?[]> actual = [];
        using var observation = database.Probe.Observe();

        // Act
        using (var current = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            GraphInstanceKey.Of(7L),
            MySqlGraphWriterLock.Share))
        {
            using var rows = await current.ReadAsync(execution, 8, cancellationToken)
                ?? throw new InvalidOperationException("The genuine masked model source rows are missing.");

            var sourceRows = rows.Rows;

            // WHY: Read the protected source row list while its owning result remains alive.
            // ReSharper disable once LoopCanBeConvertedToQuery
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var rowIndex = 0; rowIndex < sourceRows.Count; rowIndex++)
            {
                var row = sourceRows[rowIndex];
                actual.Add(
                    fields
                        .Select(field => current.Value(row, field))

                        // WHY: Keep this eager materialization explicit instead of using a spread.
                        // ReSharper disable once UseCollectionExpression
                        .ToArray());
            }
        }

        // WHY: Release source/feature view ownership before completing or compensating the native frame and checking
        // the retained-state ledger.
        // ReSharper disable once DisposeOnUsingVariable
        scope.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(expected.Count, actual.Count);

        for (var index = 0; index < actual.Count; index++)
        {
            Assert.Equal(expected[index], actual[index]);
            Assert.Equal(17, Assert.IsType<int>(actual[index][2]));
        }

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }
}
