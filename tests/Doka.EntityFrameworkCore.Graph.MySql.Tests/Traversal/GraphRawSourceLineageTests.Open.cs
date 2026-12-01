namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphRawSourceLineageTests
{
    /// <summary>A lossy physical codec cannot repeat or skip independently named ordinary source rows.</summary>
    [Theory]
    [MemberData(nameof(Pages))]
    public async Task Open_CurrentPages_SeekByObservedNativePhysicalPosition(
        string target,
        int maximum
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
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

        using var features = new MySqlGraphFeatureSource(scope);
        var source = binding.Descriptor.Sources.Single(value => value.Kind is GraphSourceKind.Edge);
        var logical = source.Metadata.FindProperty(nameof(RawLineageEdge.Id))!;
        var locator = source.Metadata.FindProperty(nameof(RawLineageEdge.Storage))!;
        List<long> identities = [];
        List<long> decodedLocators = [];
        var ended = false;
        using var observation = database.Probe.Observe();

        // Act
        using (var current = features.Open(source))
        {
            // WHY: A broken seek must fail this bounded test instead of running an endless old-position loop.
            for (var turn = 0; turn < 4; turn++)
            {
                using var page = await current.ReadAsync(maximum, cancellationToken);

                if (page is null)
                {
                    ended = true;

                    break;
                }

                for (var index = 0; index < page.Count; index++)
                {
                    identities.Add((long)page.Root.Value(page[index], logical)!);
                    decodedLocators.Add((long)page.Root.Value(page[index], locator)!);
                }
            }
        }

        // WHY: Release source/feature view ownership before completing or compensating the native frame and checking
        // the retained-state ledger.
        // ReSharper disable once DisposeOnUsingVariable
        features.Dispose();

        // WHY: The scope is released before the native frame completes or compensates and the ledger is checked.
        // ReSharper disable once DisposeOnUsingVariable
        scope.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(new long[] { 11, 12, 13 }, identities);
        Assert.True(ended);
        Assert.All(decodedLocators, value => Assert.Equal(100L, value));
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>Scalar correspondence uses native page ordinals while model reads retain their actual codec.</summary>
    [Theory]
    [MemberData(nameof(Pages))]
    public async Task Open_ScalarProjection_PreservesNativePageOrdinalWithoutReencodingTheLocator(
        string target,
        int maximum
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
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

        using var features = new MySqlGraphFeatureSource(scope);
        var source = binding.Descriptor.Sources.Single(value => value.Kind is GraphSourceKind.Edge);
        var row = Expression.Parameter(source.Metadata.ClrType, "rawLineage");
        Expression[] reads =
        [
            GraphRelationalProjection.Property(row, source.Metadata.FindProperty(nameof(RawLineageEdge.Id))!),
            GraphRelationalProjection.Property(row, source.Metadata.FindProperty(nameof(RawLineageEdge.Storage))!),
            Expression.Constant(TimeSpan.FromTicks(-1), typeof(TimeSpan)),
            Expression.Constant(null, typeof(long?)),
        ];

        List<long> identities = [];
        List<long> decodedLocators = [];
        List<TimeSpan> durations = [];
        List<object?> missing = [];
        List<int> ordinals = [];
        using var observation = database.Probe.Observe();

        // Act
        using (var current = features.Open(source))
        {
            using var page = await current.ReadAsync(maximum, cancellationToken)
                ?? throw new InvalidOperationException("The real participating source page is missing.");

            using var projected = await features.ProjectScalarsAsync(page, row, reads, cancellationToken);

            for (var index = 0; index < projected.Count; index++)
            {
                identities.Add((long)projected[index][0]!);
                decodedLocators.Add((long)projected[index][1]!);
                durations.Add((TimeSpan)projected[index][2]!);
                missing.Add(projected[index][3]);
                ordinals.Add((int)projected[index][4]!);
            }
        }

        // WHY: Release source/feature view ownership before completing or compensating the native frame and checking
        // the retained-state ledger.
        // ReSharper disable once DisposeOnUsingVariable
        features.Dispose();

        // WHY: The scope is released before the native frame completes or compensates and the ledger is checked.
        // ReSharper disable once DisposeOnUsingVariable
        scope.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(new long[] { 11, 12 }.Take(maximum), identities);
        Assert.All(decodedLocators, value => Assert.Equal(100L, value));
        Assert.All(durations, value => Assert.Equal(-1L, value.Ticks));
        Assert.All(missing, Assert.Null);
        Assert.Equal(Enumerable.Range(0, maximum), ordinals);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>Composite SQL parameters preserve braces in actual quoted table and column identifiers.</summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task Open_NativeSourceAndPointParameters_PreserveLiteralIdentifierBraces(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken, braceIdentifiers: true);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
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

        using var features = new MySqlGraphFeatureSource(scope);
        var source = binding.Descriptor.Sources.Single(value => value.Kind is GraphSourceKind.Edge);
        var row = Expression.Parameter(source.Metadata.ClrType, "braceIdentifier");
        Expression[] reads =
        [
            GraphRelationalProjection.Property(row, source.Metadata.FindProperty(nameof(RawLineageEdge.Id))!),
            GraphRelationalProjection.Property(row, source.Metadata.FindProperty(nameof(RawLineageEdge.Storage))!),
        ];

        List<long> identities = [];
        var ended = false;
        using var observation = database.Probe.Observe();

        // Act
        using (var current = features.Open(source))
        {
            for (var turn = 0; turn < 4; turn++)
            {
                using var page = await current.ReadAsync(1, cancellationToken);

                if (page is null)
                {
                    ended = true;

                    break;
                }

                using var values = await features.ProjectScalarsAsync(page, row, reads, cancellationToken);
                Assert.Single(values.Rows);
                identities.Add(Assert.IsType<long>(values[0][0]));
                Assert.Equal(100L, Assert.IsType<long>(values[0][1]));
                Assert.Equal(0, Assert.IsType<int>(values[0][2]));
            }
        }

        // WHY: Release source/feature view ownership before completing or compensating the native frame and checking
        // the retained-state ledger.
        // ReSharper disable once DisposeOnUsingVariable
        features.Dispose();

        // WHY: The scope is released before the native frame completes or compensates and the ledger is checked.
        // ReSharper disable once DisposeOnUsingVariable
        scope.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(new long[] { 11, 12, 13 }, identities);
        Assert.True(ended);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }
}
