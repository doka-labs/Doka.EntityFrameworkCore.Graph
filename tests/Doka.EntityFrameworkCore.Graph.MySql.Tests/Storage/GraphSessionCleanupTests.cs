namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Isolates the synthetic native-exception constructor's shared counter from other tests.</summary>

// WHY: The reflected constructor has process-wide state, unlike the independently owned test databases.
[CollectionDefinition("Native session cleanup constructor state", DisableParallelization = true)]
public sealed class GraphSessionCleanupIsolation;

[Collection("Native session cleanup constructor state")]
public sealed class GraphSessionCleanupTests
{
    private static int s_invalidConstructorCalls;
    private readonly GraphDatabaseFixture _fixture;

    public GraphSessionCleanupTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    public static TheoryData<string, bool> CompletionFaults
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ContainsNodeAsync_DuplicateCountFallback_RevalidatesTheHostTransactionBeforeClassifyingTheAnswer(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureFiltered,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            seed.Add(new NativeGraphInstance { Id = 7 });
            seed.AddRange(
                new NativeNode
                {
                    GraphId = 7,
                    Id = 11,
                    Enabled = true,
                },
                new NativeNode
                {
                    GraphId = 7,
                    Id = 11,
                    Enabled = true,
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        NativeContext? current = null;
        IDbContextTransaction? replacement = null;
        var interceptor = new NativeReadBoundaryInterceptor(
            sql => sql.Contains("COUNT(*)", StringComparison.Ordinal)
                && sql.Contains("`NativeNodes`", StringComparison.Ordinal),
            () =>
            {
                // WHY: The interceptor deliberately uses the current context assigned before dispatch and replaces
                // its transaction.
                // ReSharper disable once AccessToModifiedClosure
                var previous = current!.Database.CurrentTransaction!;
                previous.Rollback();
                previous.Dispose();

                // WHY: The interceptor deliberately uses the current context assigned before dispatch and replaces
                // its transaction.
                // ReSharper disable once AccessToModifiedClosure
                replacement = current.Database.BeginTransaction(IsolationLevel.RepeatableRead);
            });

        await using var context = database.CreateContext(interceptor: interceptor);
        current = context;
        await using var original = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()

            // WHY: The native row helper reserves its one container in addition to the one retained result.
            .WithQueryOptions(new GraphQueryOptions { MaxRetainedSearchStates = 2 });

        // Act
        var error = await Record.ExceptionAsync(() => scope.ContainsNodeAsync(11, cancellationToken));
        await using var replacementCleanup = replacement;

        // Assert
        Assert.True(interceptor.Triggered);
        Assert.Equal(
            GraphQueryFailureReason.SessionChanged,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.NotNull(replacement);
        Assert.NotSame(original, replacement);
        Assert.Same(replacement, context.Database.CurrentTransaction);
        Assert.Equal(
            ConnectionState.Open,
            context.Database.GetDbConnection()
                .State);

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ObserveRentalAsync_StaleReadScopeCleanup_CannotCloseOrDecrementANewPoolRentalConnection(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        async Task<(NativeContext First, NativeContext Second, DbContextId FirstRental, DbContextId SecondRental,
            Exception? CleanupError, ConnectionState AfterCleanup, Exception? CommandError, object? Answer,
            long FreshKey, ConnectionState[] HostCloses, Exception? DeferredCleanupError)> ObserveRentalAsync(
            bool cleanupBeforeObservation,
            CancellationToken operationCancellationToken
        )
        {
            var services = new ServiceCollection();

            // WHY: The local provider and all pooled rentals are disposed before the enclosing database.
            // ReSharper disable once AccessToDisposedClosure
            services.AddDbContextPool<NativeContext>(options => database.ConfigureOptions(options, false, true), 1);
            await using var provider = services.BuildServiceProvider();
            var firstLease = provider.CreateAsyncScope();
            var first = firstLease.ServiceProvider.GetRequiredService<NativeContext>();
            var binding = first
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Binding;

            var firstRental = first.ContextId;
            await first.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, operationCancellationToken);
            var execution = new GraphExecutionScope(new GraphQueryOptions(), operationCancellationToken);
            var stale = await MySqlGraphReadScope.OpenAsync(binding, execution, true, operationCancellationToken);
            await firstLease.DisposeAsync();
            await using var secondLease = provider.CreateAsyncScope();
            var second = secondLease.ServiceProvider.GetRequiredService<NativeContext>();
            await second.Database.OpenConnectionAsync(operationCancellationToken);
            var secondRental = second.ContextId;
            var cleanupError = cleanupBeforeObservation
                ? await Record.ExceptionAsync(async () => await stale.DisposeAsync())
                : null;

            var stateAfterCleanup = second.Database.GetDbConnection()
                .State;

            await using var command = second
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.CommandText = "SELECT 1";
            object? answer = null;
            var commandError = await Record.ExceptionAsync(async () =>
                answer = await command.ExecuteScalarAsync(operationCancellationToken));

            var fresh = second
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Reference;

            var closeStates = new List<ConnectionState>();

            // WHY: These are the transaction, graph lease and new-rental opens; none of the raw probes opens EF.
            for (var close = 0; close < 3; close++)
            {
                await second.Database.CloseConnectionAsync();
                var state = second.Database.GetDbConnection()
                    .State;

                closeStates.Add(state);

                if (state is ConnectionState.Closed)
                {
                    break;
                }
            }

            var deferredCleanupError = cleanupBeforeObservation
                ? null
                : await Record.ExceptionAsync(async () => await stale.DisposeAsync());

            return (first, second, firstRental, secondRental, cleanupError, stateAfterCleanup, commandError, answer,

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                fresh.Key, closeStates.ToArray(), deferredCleanupError);
        }

        // Act
        var baseline = await ObserveRentalAsync(
            cleanupBeforeObservation: false,
            operationCancellationToken: cancellationToken);

        var subject = await ObserveRentalAsync(
            cleanupBeforeObservation: true,
            operationCancellationToken: cancellationToken);

        // Assert
        Assert.Same(baseline.First, baseline.Second);
        Assert.Same(subject.First, subject.Second);
        Assert.NotEqual(baseline.FirstRental, baseline.SecondRental);
        Assert.NotEqual(subject.FirstRental, subject.SecondRental);
        Assert.Null(baseline.CleanupError);
        Assert.Equal(
            GraphErrorCode.LifetimeExpired,
            Assert.IsType<GraphException>(baseline.DeferredCleanupError)
                .Code);

        Assert.Equal(
            GraphErrorCode.LifetimeExpired,
            Assert.IsType<GraphException>(subject.CleanupError)
                .Code);

        Assert.Equal(ConnectionState.Open, baseline.AfterCleanup);
        Assert.Equal(ConnectionState.Open, subject.AfterCleanup);
        Assert.Null(baseline.CommandError);
        Assert.Null(subject.CommandError);
        Assert.Equal(1, Convert.ToInt32(baseline.Answer, CultureInfo.InvariantCulture));
        Assert.Equal(1, Convert.ToInt32(subject.Answer, CultureInfo.InvariantCulture));
        Assert.Equal(7, baseline.FreshKey);
        Assert.Equal(7, subject.FreshKey);
        Assert.Contains(ConnectionState.Closed, baseline.HostCloses);
        Assert.Equal(baseline.HostCloses.Length, subject.HostCloses.Length);
        Assert.Equal(baseline.HostCloses, subject.HostCloses);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task
        ContainsNodeAsync_MissingParticipatingPrincipal_IsIntegrityFailureBeforeAnyInvalidCanonicalConstructor(
            string target
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureStrict,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            seed.Add(new NativeGraphInstance { Id = 7 });
            seed.AddRange(
                new StrictNode
                {
                    GraphId = 7,
                    Value = 11,
                    Enabled = true,
                },
                new StrictNode
                {
                    GraphId = 7,
                    Value = 22,
                    Enabled = false,
                },
                new StrictNode
                {
                    GraphId = 7,
                    Value = 33,
                    Enabled = true,
                });

            seed.Add(
                new StrictEdge
                {
                    GraphId = 7,
                    From = 11,
                    To = 22,
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = context
            .Graph<StrictGraph>()
            .InGraph(7)
            .Structural();

        var source = new StrictKey(11);
        var targetKey = new StrictKey(33);
        Volatile.Write(ref s_invalidConstructorCalls, 0);
        using var observation = database.Probe.Observe();

        // Act
        var sourcePresent = await scope.ContainsNodeAsync(source, cancellationToken);
        var targetPresent = await scope.ContainsNodeAsync(targetKey, cancellationToken);
        var error = await Record.ExceptionAsync(() => scope
            .PathsBetween(source, targetKey)
            .FindAsync(cancellationToken));

        var invalidCalls = Volatile.Read(ref s_invalidConstructorCalls);

        // Assert
        Assert.True(sourcePresent);
        Assert.True(targetPresent);
        Assert.Equal(
            GraphQueryFailureReason.EndpointIntegrityViolation,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Equal(0, invalidCalls);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    private static void ConfigureFiltered(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model.HasGraph<NativeDirectedGraph>(graph => graph.Nodes<NativeNode>(node => node
            .WhereSource(row => row.Enabled)));
    }

    private static void ConfigureStrict(
        ModelBuilder model
    )
    {
        model
            .Entity<NativeGraphInstance>()
            .ToTable("NativeGraphs")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<NativeGraphInstance>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<StrictNode>()
            .ToTable("StrictNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<StrictEdge>()
            .ToTable("StrictEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        var key = GraphKey.Components((StrictKey value) => new { value.Value }, parts => new StrictKey(parts.Value));
        model.HasGraph<StrictGraph>(graph =>
        {
            graph
                .HasIdentity("native.strict-principal")
                .IsDirected();

            graph.Instances<NativeGraphInstance>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<StrictNode>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(key, row => new { row.Value })
                .WhereSource(row => row.Enabled));

            graph.Edges<StrictEdge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasSource(key, row => new { Value = row.From })
                .HasTarget(key, row => new { Value = row.To }));
        });
    }

    /// <summary>A canonical key whose constructor rejects absent native values.</summary>
    public readonly record struct StrictKey
    {
        /// <summary>Creates a valid canonical key.</summary>
        public StrictKey(
            long value
        )
        {
            if (value <= 0)
            {
                Interlocked.Increment(ref s_invalidConstructorCalls);
                throw new ArgumentOutOfRangeException(nameof(value));
            }

            Value = value;
        }

        /// <summary>Gets the canonical native component.</summary>
        public long Value { get; }
    }

    /// <summary>Declares the strict canonical key profile.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class StrictGraph : GraphAccess<long, StrictKey>;

    /// <summary>An existing host node with conditional participation.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class StrictNode : INativeHostEntity
    {
        /// <summary>Gets or sets the physical locator.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the graph identity.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the canonical native value.</summary>
        public long Value { get; set; }

        /// <summary>Gets or sets actual graph participation.</summary>
        public bool Enabled { get; set; }
    }

    /// <summary>A physically valid edge whose endpoint can be outside the declared participation.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class StrictEdge : INativeHostEntity
    {
        /// <summary>Gets or sets the physical locator.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the graph identity.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the physical source component.</summary>
        public long From { get; set; }

        /// <summary>Gets or sets the physical target component.</summary>
        public long To { get; set; }
    }
}

/// <summary>Constructs deterministic faults with the pinned driver's actual error and transience semantics.</summary>
internal static class NativeCompletionFault
{
    internal static Exception Create(
        bool nativeTimeout,
        string message
    )
    {
        if (!nativeTimeout)
        {
            return new InvalidOperationException(message);
        }

        // WHY: The pinned driver has no public constructor; preserve its real timeout classification in this probe.
        var constructor = typeof(MySqlException).GetConstructor(
                BindingFlags.Instance | BindingFlags.NonPublic,
                [typeof(MySqlErrorCode), typeof(string)])
            ?? throw new InvalidOperationException("The pinned MySqlConnector fault constructor is unavailable.");

        return (MySqlException)constructor.Invoke([MySqlErrorCode.CommandTimeoutExpired, message]);
    }
}
