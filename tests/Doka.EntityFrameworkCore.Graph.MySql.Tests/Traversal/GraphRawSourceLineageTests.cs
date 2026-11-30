namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Separates observed physical row lineage from an independently injective graph identity.</summary>
public sealed class GraphRawSourceLineageTests
{
    // WHY: The static model callback that reads this probe is shared by every test in the process and receives no test
    // context; AsyncLocal scopes the probe to the current test's asynchronous flow.
    private static readonly AsyncLocal<NullReadState?> s_nullReads = new();
    private readonly GraphDatabaseFixture _servers;

    public GraphRawSourceLineageTests(
        GraphDatabaseFixture servers
    )
    {
        _servers = servers;
    }

    /// <summary>Uses two actual page bounds on each selected native server.</summary>
    public static TheoryData<string, int> Pages
    {
        get
        {
            var result = new TheoryData<string, int>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                result.Add(target.Alias, 1);
                result.Add(target.Alias, 2);
            }

            return result;
        }
    }

    /// <summary>Runs native access-path and authority controls once per selected server.</summary>
    public static TheoryData<string> NativeTargets
    {
        get
        {
            var result = new TheoryData<string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                result.Add(target.Alias);
            }

            return result;
        }
    }

    /// <summary>Pairs actual table-sharing and discriminator models with each native server.</summary>
    public static TheoryData<string, string> ModelShapes
    {
        get
        {
            var result = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                result.Add(target.Alias, "optional");
                result.Add(target.Alias, "tph");
            }

            return result;
        }
    }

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

    /// <summary>The wire wrapper preserves complete native point access and only bounded derived work.</summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task ReadLinearJsonAsync_WireProjection_KeepsCompletePrimaryPointAccess(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken, textLocator: true);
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
        using var observation = database.Probe.Observe();
        using var current = features.Open(source);
        using var page = await current.ReadAsync(1, cancellationToken)
            ?? throw new InvalidOperationException("The genuine point-plan source row is missing.");

        await PrepareRelationAsync(features, page, cancellationToken);
        using var direct = MySqlGraphDirectQuery.Create(
            frame,
            binding.Descriptor,
            source,
            page.NativeRelation.Query,
            MySqlGraphSourceQuery.Locator(source),
            1);

        await using var command = direct.CreateDbCommand();

        // WHY: Release the producer's page, reader, features and scope before the frame completes and the same native
        // command runs EXPLAIN; the using declarations still release them on a failure path.
        // ReSharper disable once DisposeOnUsingVariable
        page.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        direct.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        features.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        scope.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // Act
        // WHY: EXPLAIN owns no Graph evidence and runs after its producer frame has completed.
        // The Host transaction still owns the exact prepared connection, parameters and snapshot.
        command.CommandText = $$"""EXPLAIN FORMAT=JSON {{command.CommandText}}""";
        var json = await MySqlExplainFacts.ReadLinearJsonAsync(command, cancellationToken);
        using var plan = JsonDocument.Parse(json);
        var tables = PlanTables(plan.RootElement)
            .ToArray();

        // Assert
        Assert.Contains(
            tables,
            table => table.TryGetProperty("key", out var key)
                && key.GetString() == "PRIMARY"
                && table.TryGetProperty("used_key_parts", out var parts)
                && parts
                    .EnumerateArray()
                    .Select(part => part.GetString())
                    .SequenceEqual(["Storage"])
                && table.TryGetProperty("access_type", out var access)
                && access.GetString() is "const" or "eq_ref" or "ref" or "range");

        Assert.DoesNotContain(
            tables,
            table => table.TryGetProperty("table_name", out var name)
                && name.GetString() == "p"
                && table.TryGetProperty("access_type", out var access)
                && access.GetString() == "ALL");

        Assert.All(
            tables.Where(table => table.TryGetProperty("table_name", out var name)
                && name
                    .GetString()
                    ?.StartsWith("<derived", StringComparison.Ordinal) is true),
            table => Assert.True(!table.TryGetProperty("rows", out var rows) || rows.GetInt64() <= 2));

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    /// <summary>A page cannot lend raw authority after disposal or to a different genuine frame or source.</summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task Value_RawPageAndRelation_RejectForeignAndDisposedOwners(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken, modelShape: "tph");
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(TphRawLineageGraph));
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
        var otherSource = binding.Descriptor.Sources.Single(value => value.Kind is GraphSourceKind.Node);
        using var observation = database.Probe.Observe();
        using var current = features.Open(source);
        using var page = await current.ReadAsync(1, cancellationToken)
            ?? throw new InvalidOperationException("The genuine raw authority source row is missing.");

        await PrepareRelationAsync(features, page, cancellationToken);
        var native = page.NativePage;
        var relation = page.NativeRelation;
        var property = MySqlGraphSourceQuery
            .Locator(source)[0];

        var leased = native.ProviderOperand(0, property);
        await using var otherContext = database.CreateContext();
        await using var otherTransaction = await otherContext.Database.BeginTransactionAsync(cancellationToken);
        var otherBinding = GraphBinding.Create(otherContext, typeof(TphRawLineageGraph));
        var foreignBinding = GraphBinding.Create(context, typeof(RawLineageGraph));
        var otherExecution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 2048 },
            cancellationToken);

        var otherBoundary = new MySqlGraphMutationBoundary();
        await using var otherFrame = await MySqlGraphMutationScope.OpenAsync(
            otherBinding,
            otherExecution,
            otherBoundary,
            cancellationToken);

        using var dependent = MySqlGraphDirectQuery.Create(
            frame,
            binding.Descriptor,
            source,
            relation.Query,
            MySqlGraphSourceQuery.Locator(source),
            1,
            MySqlGraphNativeReadDependency.FromPoints(relation));

        // Act
        var initialCount = page.Count;
        var initialValue = page.Root.Value(
            page[0],
            source.Metadata.FindProperty(nameof(RawLineageEdge.Id))!);

        var ownConnection = frame.Lease.NativeConnection;
        var otherConnection = otherFrame.Lease.NativeConnection;

        // WHY: Record.Exception runs this callback synchronously before the captured value is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var foreignFrame = Record.Exception(() => native.RequireCurrent(otherFrame, source));

        // WHY: Record.Exception runs this callback synchronously before the captured value is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var foreignSource = Record.Exception(() => native.RequireCurrent(frame, otherSource));
        var foreignDependency = Record.Exception(() =>

            // WHY: Record.Exception runs this callback synchronously before the captured value is disposed.
            // ReSharper disable once AccessToDisposedClosure
            relation.RequireCurrent(otherFrame, otherBinding.Descriptor));

        var foreignDefinition = Record.Exception(() =>

            // WHY: Record.Exception runs this callback synchronously before the captured value is disposed.
            // ReSharper disable once AccessToDisposedClosure
            relation.RequireCurrent(frame, foreignBinding.Descriptor));

        // WHY: Release the dependent root before exercising its detached dependency under the original frame.
        // ReSharper disable once DisposeOnUsingVariable
        dependent.Dispose();
        dependent.RequireDependency();
        await otherFrame.CompleteAsync(cancellationToken);
        execution.Retain(1);
        object? retainedValue;
        Exception? releasedOperand;
        Exception? releasedPosition;
        Exception? releasedRelation;
        Exception? releasedDependency;

        try
        {
            var position = leased.Snapshot(frame);

            // WHY: The detached position must retain its witness when the source page no longer owns native values.
            // ReSharper disable once DisposeOnUsingVariable
            page.Dispose();
            position.RequireCurrent(frame);
            var retained = position.Parameter(property, "detached_position");
            await using var parameterCommand = frame.Lease.NativeConnection.CreateCommand();
            var bound = MySqlGraphCommand.BindNativeParameter(parameterCommand, retained);
            retainedValue = bound.Value;
            releasedOperand = Record.Exception(() => native.ProviderOperand(0, property));
            releasedPosition = Record.Exception(() => leased.Parameter(property, "disposed_position"));
            releasedRelation = Record.Exception(() => relation.Query);
            releasedDependency = Record.Exception(dependent.RequireDependency);
        }
        finally
        {
            execution.Release(1);
        }

        // WHY: Complete all source/feature ownership before observing the final native-frame retention ledger.
        // ReSharper disable once DisposeOnUsingVariable
        features.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        scope.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(1, initialCount);
        Assert.Equal(11L, Assert.IsType<long>(initialValue));
        Assert.NotSame(ownConnection, otherConnection);
        Assert.Same(binding.Descriptor, otherBinding.Descriptor);
        Assert.Same(binding.Descriptor.Workset.Model, foreignBinding.Descriptor.Workset.Model);
        Assert.NotSame(binding.Descriptor, foreignBinding.Descriptor);
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(foreignFrame)
                .Reason);

        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(foreignSource)
                .Reason);

        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(foreignDependency)
                .Reason);

        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(foreignDefinition)
                .Reason);

        Assert.Equal(101L, Assert.IsType<long>(retainedValue));
        Assert.IsType<ObjectDisposedException>(releasedOperand);
        Assert.IsType<ObjectDisposedException>(releasedPosition);
        Assert.IsType<ObjectDisposedException>(releasedRelation);
        Assert.IsType<ObjectDisposedException>(releasedDependency);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0L, otherExecution.RetainedRecords);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>A later typed command cannot redirect the raw point while reusing its ordinal.</summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task ProjectScalarsAsync_TypedProjection_RejectsNativePointParameterRedirection(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        var redirect = new TypedPointRedirect();
        await using var context = database.CreateContext(interceptor: redirect);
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
        using var current = features.Open(source);
        using var page = await current.ReadAsync(1, cancellationToken)
            ?? throw new InvalidOperationException("The genuine typed-redirection source row is missing.");

        var row = Expression.Parameter(source.Metadata.ClrType, "typedRedirect");
        Expression[] reads =
        [
            GraphRelationalProjection.Property(row, source.Metadata.FindProperty(nameof(RawLineageEdge.Id))!),
        ];

        using (var baseline = await features.ProjectScalarsAsync(page, row, reads, cancellationToken))
        {
            Assert.Equal(11L, baseline[0][0]);
        }

        using var observation = database.Probe.Observe();
        redirect.Armed = true;
        long? observed = null;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var projected = await features.ProjectScalarsAsync(page, row, reads, cancellationToken);
            observed = (long)projected[0][0]!;
        });

        // WHY: Release source/feature view ownership before completing or compensating the native frame and checking
        // the retained-state ledger.
        // ReSharper disable once DisposeOnUsingVariable
        features.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        scope.Dispose();

        if (failure is null)
        {
            await frame.CompleteAsync(cancellationToken);
        }
        else
        {
            await frame.CompensateAsync(failure, CancellationToken.None);
        }

        // Assert
        Assert.Equal(1, redirect.RewrittenCommands);
        Assert.True(
            failure is GraphMutationRejectedException,
            "A redirected typed projection returned "
            + observed?.ToString(CultureInfo.InvariantCulture)
            + " for the original native storage101 page. FailureType="

            // WHY: Build the failure message safely even when the result is null and the type predicate is false.
            // ReSharper disable once ConditionalAccessQualifierIsNonNullableAccordingToAPIContract
            + failure?.GetType()
                .FullName
            + Environment.NewLine
            + (failure?.ToString() ?? "<none>"));

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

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

    private static async ValueTask PrepareRelationAsync(
        MySqlGraphFeatureSource features,
        MySqlGraphWriteProtection.CurrentPage page,
        CancellationToken cancellationToken
    )
    {
        var row = Expression.Parameter(page.Source.Metadata.ClrType, "relationPreparation");
        using var prepared = await features.ProjectScalarsAsync(
            page,
            row,
            Array.Empty<Expression>(),
            cancellationToken);

        Assert.Equal(page.Count, prepared.Count);
    }

    private static IEnumerable<JsonElement> PlanTables(
        JsonElement value
    )
    {
        if (value.ValueKind is JsonValueKind.Object)
        {
            if (value.TryGetProperty("table_name", out _))
            {
                yield return value;
            }

            // WHY: Walk the JSON element enumerator directly while recursively yielding tables from the same document.
            // ReSharper disable once ForeachCanBePartlyConvertedToQueryUsingAnotherGetEnumerator
            foreach (var property in value.EnumerateObject())
            {
                foreach (var table in PlanTables(property.Value))
                {
                    yield return table;
                }
            }
        }
        else if (value.ValueKind is JsonValueKind.Array)
        {
            // WHY: Walk the JSON element enumerator directly while recursively yielding tables from the same document.
            // ReSharper disable once ForeachCanBePartlyConvertedToQueryUsingAnotherGetEnumerator
            foreach (var item in value.EnumerateArray())
            {
                foreach (var table in PlanTables(item))
                {
                    yield return table;
                }
            }
        }
    }

    private async Task<NativeDatabase> CreateAsync(
        string target,
        CancellationToken cancellationToken,
        bool textLocator = false,
        bool nullableModel = false,
        string? modelShape = null,
        bool braceIdentifiers = false
    )
    {
        Action<ModelBuilder> configure = modelShape switch
        {
            "optional" => ConfigureOptionalModel,
            "tph" => ConfigureTphModel,
            _ => braceIdentifiers switch
            {
                true => ConfigureBraceIdentifiers,
                _ when textLocator => ConfigureTextLocator,
                _ when nullableModel => ConfigureNullableModel,
                _ => Configure,
            },
        };

        var database = await _servers.CreateDatabaseAsync(
            target,
            configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        try
        {
            await using var context = database.CreateContext();
            await context.Database.OpenConnectionAsync(cancellationToken);
            await MaintenanceFixture.ExecuteAsync(
                context,
                "INSERT INTO `RawLineageGraphs` (`Id`) VALUES (7), (8)",
                cancellationToken);

            await MaintenanceFixture.ExecuteAsync(
                context,
                """INSERT INTO `RawLineageNodes` (`Id`, `GraphId`) VALUES (1, 7), (2, 7), (3, 8), (4, 8)""",
                cancellationToken);

            var edgeTable = braceIdentifiers
                ? "`Odd{0}`"
                : "`RawLineageEdges`";

            var storageColumn = braceIdentifiers
                ? "`Storage{1}`"
                : "`Storage`";

            var graphColumn = braceIdentifiers
                ? "`Graph{3}`"
                : "`GraphId`";

            var idColumn = braceIdentifiers
                ? "`Id{2}`"
                : "`Id`";

            await MaintenanceFixture.ExecuteAsync(
                context,
                $$"""
                INSERT INTO {{edgeTable}} ({{storageColumn}}, {{graphColumn}}, {{idColumn}}, `From`, `To`,
                `Cost`, `Visible`, `Enabled`)
                VALUES (100, 7, 90, 1, 2, 0, 0, 1), (101, 7, 11, 1, 2, 0, 1, 1), (102, 7, 12, 1, 2, 0, 1,
                1), (103, 7, 13, 1, 2, 0, 1, 1), (104, 7, 91, 1, 2, 0, 1, 0), (105, 7, 92, 1, 2, 0, 0, 1),
                (106, 8, 93, 3, 4, 0, 1, 1)
                """,
                cancellationToken);

            if (modelShape is "optional")
            {
                await MaintenanceFixture.ExecuteAsync(
                    context,
                    """
                    INSERT INTO `RawLineageEdges` (`Storage`, `GraphId`, `Id`, `From`, `To`, `Cost`,
                    `Visible`, `Enabled`, `NullableNumber`)
                    VALUES (107, 7, 94, 1, 2, NULL, 1, 1, 99)
                    """,
                    cancellationToken);
            }
            else if (modelShape is "tph")
            {
                await MaintenanceFixture.ExecuteAsync(
                    context,
                    """
                    INSERT INTO `RawLineageEdges` (`Storage`, `GraphId`, `Id`, `From`, `To`, `Cost`,
                    `Visible`, `Enabled`, `EntryKind`)
                    VALUES (107, 7, 95, 1, 2, 0, 1, 1, 'BASE')
                    """,
                    cancellationToken);
            }

            return database;
        }
        catch
        {
            await database.DisposeAsync();

            throw;
        }
    }

    private static void ConfigureTextLocator(
        ModelBuilder model
    )
    {
        Configure(model);
        model
            .Entity<RawLineageEdge>()
            .Property(row => row.Storage)
            .HasColumnType("varchar(16)")
            .HasMaxLength(16)
            .HasConversion(
                new ValueConverter<long, string>(
                    value => value.ToString(CultureInfo.InvariantCulture),
                    value => 100L));
    }

    private static void ConfigureBraceIdentifiers(
        ModelBuilder model
    )
    {
        Configure(model);
        model
            .Entity<RawLineageEdge>()
            .ToTable("Odd{0}");

        model
            .Entity<RawLineageEdge>()
            .Property(row => row.Storage)
            .HasColumnName("Storage{1}");

        model
            .Entity<RawLineageEdge>()
            .Property(row => row.GraphId)
            .HasColumnName("Graph{3}");

        model
            .Entity<RawLineageEdge>()
            .Property(row => row.Id)
            .HasColumnName("Id{2}");
    }

    private static void ConfigureNullableModel(
        ModelBuilder model
    )
    {
        Configure(model);
        model
            .Entity<RawLineageEdge>()
            .Property<int?>("NullableNumber")
            .HasConversion(new NullFallbackConverter());
    }

    private static void ConfigureOptionalModel(
        ModelBuilder model
    )
    {
        ConfigureNullableModel(model);
        model
            .Entity<RawLineagePrincipal>()
            .ToTable("RawLineageEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(value => value.Storage);

        model
            .Entity<RawLineagePrincipal>()
            .Property(value => value.Storage)
            .ValueGeneratedNever()
            .HasConversion(new ValueConverter<long, long>(value => value, value => 100L));

        model
            .Entity<RawLineagePrincipal>()
            .Property(value => value.SharedNumber)
            .HasColumnName("NullableNumber")
            .HasConversion(new NullFallbackConverter());

        model
            .Entity<RawLineagePrincipal>()
            .HasOne(value => value.Detail)
            .WithOne()
            .HasForeignKey<RawLineageEdge>(value => value.Storage);

        model
            .Entity<RawLineagePrincipal>()
            .Navigation(value => value.Detail)
            .IsRequired(false);
    }

    private static void ConfigureTphModel(
        ModelBuilder model
    )
    {
        ConfigureNullableModel(model);
        model
            .Entity<RawLineageEdge>()
            .HasDiscriminator<string>("EntryKind")
            .HasValue<RawLineageEdge>("BASE")
            .HasValue<DerivedRawLineageEdge>("EDGE");

        model
            .Entity<RawLineageEdge>()
            .Property<string>("EntryKind")
            .HasMaxLength(16)
            .HasDefaultValue("EDGE");

        model
            .Entity<DerivedRawLineageEdge>()
            .Property<int?>("DerivedNumber");

        model.HasGraph<TphRawLineageGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph();

            graph.Instances<RawLineageInstance>(source => source.HasGraphKey(value => value.Id));
            graph.Nodes<RawLineageNode>(source => source
                .HasGraphKey(value => value.GraphId)
                .HasNodeKey(value => value.Id));

            graph.Edges<DerivedRawLineageEdge>(source =>
            {
                source
                    .HasGraphKey(value => value.GraphId)
                    .HasEdgeKey(value => value.Id)
                    .HasSource(value => value.From)
                    .HasTarget(value => value.To)
                    .WhereSource(value => value.Enabled);

                source.Costs(GraphCosts.Int64("zero"), cost => cost.Read(value => value.Cost));
            });
        });
    }

    private static void Configure(
        ModelBuilder model
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<RawLineageInstance>()
            .ToTable("RawLineageGraphs")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<RawLineageInstance>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<RawLineageNode>()
            .ToTable("RawLineageNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<RawLineageNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<RawLineageEdge>()
            .ToTable("RawLineageEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Storage);

        model
            .Entity<RawLineageEdge>()
            .Property(row => row.Storage)
            .ValueGeneratedNever()
            .HasConversion(new ValueConverter<long, long>(value => value, value => 100L));

        model
            .Entity<RawLineageEdge>()
            .HasQueryFilter(row => row.Visible);

        model.HasGraph<RawLineageGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph();

            graph.Instances<RawLineageInstance>(source => source.HasGraphKey(row => row.Id));
            graph.Nodes<RawLineageNode>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<RawLineageEdge>(source =>
            {
                source
                    .HasGraphKey(row => row.GraphId)
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.From)
                    .HasTarget(row => row.To)
                    .WhereSource(row => row.Enabled);

                source.Costs(GraphCosts.Int64("zero"), cost => cost.Read(row => row.Cost));
            });
        });
    }

    private sealed class NullReadState
    {
        internal int Calls;
        internal Exception? Failure;
    }

    /// <summary>Uses the public null-conversion contract without changing converter expressions at runtime.</summary>
    public sealed class NullFallbackConverter : ValueConverter<int?, int>
    {
        public NullFallbackConverter()
            : base(
                value => value ?? -1,
                value => Read(value)) { }

        /// <summary>Gets the null-conversion behavior consumed by ordinary EF and the native model reader.</summary>
        public override bool ConvertsNulls => true;

        /// <summary>Reads the actual default provider value and records one model conversion.</summary>
        public static int? Read(
            int value
        )
        {
            if (s_nullReads.Value is { } state)
            {
                Interlocked.Increment(ref state.Calls);

                if (state.Failure is { } failure)
                {
                    throw failure;
                }
            }

            return value == 0
                ? 17
                : value;
        }
    }

    private sealed class TypedPointRedirect : DbCommandInterceptor
    {
        internal bool Armed { get; set; }
        internal int RewrittenCommands { get; private set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (!Armed
                || !command.CommandText.Contains("`Id`", StringComparison.Ordinal))
            {
                return ValueTask.FromResult(result);
            }

            var points = command
                .Parameters
                .Cast<DbParameter>()
                .Where(parameter =>
                    parameter
                        .ParameterName
                        .TrimStart('@')
                        .StartsWith("doka_point_0_", StringComparison.Ordinal))
                .ToArray();

            if (points.Length != 0)
            {
                foreach (var point in points)
                {
                    point.Value = 102L;
                }

                Armed = false;
                RewrittenCommands++;
            }

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Keeps original graph identities injective despite an unrelated lossy physical locator.</summary>
    public sealed class RawLineageGraph : GraphAccess<long, int, long>;

    /// <summary>Selects only the declared derived source in one physical discriminator table.</summary>
    public sealed class TphRawLineageGraph : GraphAccess<long, int, long>;

    /// <summary>Supplies actual optional table-sharing ownership with an independently stored shared field.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class RawLineagePrincipal : INativeHostEntity
    {
        /// <summary>Records forbidden entity construction during observation.</summary>
        public RawLineagePrincipal()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the shared physical key.</summary>
        public long Storage { get; set; }

        /// <summary>Gets or sets the principal-shared nullable field.</summary>
        public int? SharedNumber { get; set; }

        /// <summary>Gets or sets the optional dependent presence.</summary>
        public RawLineageEdge? Detail { get; set; }
    }

    /// <summary>Supplies a genuine derived discriminator branch without materializing any Host instance.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class DerivedRawLineageEdge : RawLineageEdge;

    /// <summary>Supplies actual graph population storage.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class RawLineageInstance : INativeHostEntity
    {
        /// <summary>Records forbidden entity construction during observation.</summary>
        public RawLineageInstance()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the graph key.</summary>
        public long Id { get; set; }
    }

    /// <summary>Supplies independent structural endpoint identities.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class RawLineageNode : INativeHostEntity
    {
        /// <summary>Records forbidden entity construction during observation.</summary>
        public RawLineageNode()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the structural identity.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets the graph scope.</summary>
        public long GraphId { get; set; }
    }

    /// <summary>Maps several genuine native addresses to one model locator without merging graph identities.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public class RawLineageEdge : INativeHostEntity
    {
        /// <summary>Records forbidden entity construction during observation.</summary>
        public RawLineageEdge()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the deliberately lossy physical locator.</summary>
        public long Storage { get; set; }

        /// <summary>Gets or sets the graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the independently injective logical original identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the source endpoint identity.</summary>
        public int From { get; set; }

        /// <summary>Gets or sets the target endpoint identity.</summary>
        public int To { get; set; }

        /// <summary>Gets or sets one actual scalar consumer input.</summary>
        public long Cost { get; set; }

        /// <summary>Gets or sets ordinary Host filter participation.</summary>
        public bool Visible { get; set; }

        /// <summary>Gets or sets graph source filter participation.</summary>
        public bool Enabled { get; set; }
    }
}
