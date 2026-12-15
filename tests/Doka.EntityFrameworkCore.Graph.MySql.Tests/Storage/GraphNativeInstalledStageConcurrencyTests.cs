namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises the actual installed preparation and ownership producers on two native Host frames.</summary>
public sealed class GraphNativeInstalledStageConcurrencyTests
{
    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public GraphNativeInstalledStageConcurrencyTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Uses every selected actual MariaDB server.</summary>
    public static TheoryData<string> Targets => GraphDirectReadTests.SelectedTargets;

    /// <summary>Distinct operation IDs need schema MDL, rather than mutually blocking absent-owner row gaps.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task WhenAll_DistinctActualInstalledPreparations_CanClaimAfterTheSameDispatchBarrier(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var operation = TestExecutionPolicy.CreateWatchdog(cancellationToken);
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var inventory = database.CreateContext();
        var declared = GraphBinding.Create(inventory, typeof(ConcurrentStageGraph));
        var layout = Layout(declared);
        var storage = declared.Descriptor.Workset.InstalledObserved(layout);
        var sql = inventory.GetService<ISqlGenerationHelper>();
        var ownerAddress = sql.DelimitIdentifier(storage.Owner.GetTableName()!, storage.Owner.GetSchema());
        var rowsAddress = sql.DelimitIdentifier(storage.Rows.GetTableName()!, storage.Rows.GetSchema());
        await inventory.Database.OpenConnectionAsync(cancellationToken);
        var connection = Assert.IsType<MySqlConnection>(inventory.Database.GetDbConnection());
        foreach (var address in new[] { ownerAddress, rowsAddress })
        {
            await using var command = connection.CreateCommand();
            command.CommandText = $$"""SELECT COUNT(*) FROM {{address}}""";
            Assert.Equal(
                0L,
                Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture));
        }

        var barrier = new OwnerClaimBarrier(ownerAddress);
        var firstId = new Guid("00000000-0000-0000-0000-000000000001");
        var secondId = new Guid("00000000-0000-0000-0000-000000000002");
        using var observed = database.Probe.Observe();

        // Act
        var results = await Task.WhenAll(
            RunAsync(database, barrier, firstId, operation.Token),
            RunAsync(database, barrier, secondId, operation.Token));

        _output.WriteLine(
            JsonSerializer.Serialize(
                new
                {
                    entered = barrier.Entered,
                    failures = results
                        .Select(result => result?.ToString())
                        .ToArray(),
                }));

        List<long> counts = [];
        foreach (var address in new[] { ownerAddress, rowsAddress })
        {
            await using var command = connection.CreateCommand();
            command.CommandText = $$"""SELECT COUNT(*) FROM {{address}}""";
            counts.Add(
                Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture));
        }

        // Assert
        Assert.Equal(2, barrier.Entered);
        Assert.All(results, Assert.Null);
        Assert.Equal(new long[] { 0, 0 }, counts);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    private static async Task<Exception?> RunAsync(
        NativeDatabase database,
        OwnerClaimBarrier barrier,
        Guid operationId,
        CancellationToken cancellationToken
    )
    {
        return await Record.ExceptionAsync(async () =>
        {
            await using var context = database.CreateContext(interceptor: barrier);
            await using var host = await context.Database.BeginTransactionAsync(
                IsolationLevel.RepeatableRead,
                cancellationToken);

            var binding = GraphBinding.Create(context, typeof(ConcurrentStageGraph));
            var layout = Layout(binding);
            var storage = binding.Descriptor.Workset.InstalledObserved(layout);
            var execution = new GraphExecutionScope(
                new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
                cancellationToken);

            var boundary = new MySqlGraphMutationBoundary();
            await using var frame = await MySqlGraphMutationScope.OpenAsync(
                binding,
                execution,
                boundary,
                cancellationToken);

            using var range = await MySqlGraphPhysicalSource.AcquireAsync(
                frame,
                layout.Source.Metadata,
                new Dictionary<IProperty, object?>(),
                cancellationToken);

            MySqlGraphNativeColumnFacts.ProtectedColumns columns;
            using (var observation = frame.BeginNativeScalarObservation(cancellationToken))
            {
                columns = await MySqlGraphNativeColumnFacts.ReadProtectedAsync(
                    frame,
                    observation,
                    binding,
                    layout.Source,
                    range.RequireLocator(frame, layout.Source.Metadata),
                    layout
                        .Fields
                        .Select(field => field.Origin)
                        .ToArray(),
                    cancellationToken);
            }

            using var protectedColumns = columns;
            var pending = await MySqlGraphInstalledObservedClaim.CreatePendingAsync(
                frame,
                binding,
                storage,
                operationId,
                cancellationToken);

            MySqlGraphNativeColumnFacts.StageDomains? domains = null;
            Exception? primary = null;
            try
            {
                domains = await MySqlGraphNativeColumnFacts.StageDomains.CreateInstalledAsync(
                    frame,
                    binding,
                    layout,
                    columns,
                    pending,
                    cancellationToken);

                pending.RequireCurrent(frame, binding);
                domains.RequireCurrent(frame, binding, domains.Table, layout);
                Assert.Same(host, context.Database.CurrentTransaction);
            }
            catch (Exception failure)
            {
                primary = failure;
            }
            finally
            {
                var failure = await Record.ExceptionAsync(async () => await pending.DisposeAsync());
                if (failure is not null)
                {
                    primary = primary is null
                        ? failure
                        : new AggregateException(primary, failure);
                }

                primary = GraphReadCleanup.Capture(domains, primary);
            }

            columns.Dispose();

            // WHY: Release range before the following parent proof/frame finalization (if (primary is not null));
            // otherwise retained child ownership changes the tested completion/accounting boundary.
            // ReSharper disable once DisposeOnUsingVariable
            range.Dispose();
            if (primary is not null)
            {
                using var cleanupClock = TestExecutionPolicy.CreateCleanupWatchdog();
                var cleanup =
                    await Record.ExceptionAsync(async () => await frame.CompensateAsync(primary, cleanupClock.Token));

                GraphReadCleanup.Throw(
                    cleanup is null
                        ? primary
                        : new AggregateException(primary, cleanup));
            }

            await frame.CompleteAsync(cancellationToken);
            Assert.Equal(0L, execution.RetainedRecords);
            Assert.Empty(boundary.CleanupFailures);
            await host.CommitAsync(cancellationToken);
        });
    }

    private static GraphObservedRelationLayout Layout(
        GraphBinding binding
    )
    {
        var dependent = binding.Descriptor.Sources.Single(source => source.SourceKey is not null);

        return GraphWorksetDescriptor.ObservedLayout(binding.Descriptor, dependent, dependent.SourceKey!);
    }

    private static void Configure(
        ModelBuilder model
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_bin");

        model
            .Entity<ConcurrentNode>()
            .ToTable("ConcurrentStageNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<ConcurrentNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<ConcurrentNode>()
            .Property(row => row.Value)
            .HasMaxLength(32)
            .IsRequired();

        model
            .Entity<ConcurrentEdge>()
            .ToTable("ConcurrentStageEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<ConcurrentEdge>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<ConcurrentEdge>()
            .HasOne(row => row.From)
            .WithMany()
            .HasForeignKey(row => row.FromId)
            .OnDelete(DeleteBehavior.Restrict);

        model
            .Entity<ConcurrentEdge>()
            .HasOne(row => row.To)
            .WithMany()
            .HasForeignKey(row => row.ToId)
            .OnDelete(DeleteBehavior.Restrict);

        model.HasGraph<ConcurrentStageGraph>(graph =>
        {
            graph
                .HasIdentity("stage.installed.concurrent")
                .IsDirected()
                .FixedInstance(7L);

            graph.HostNodes<ConcurrentNode>(source => source.HasNodeKey(row => row.Value));
            graph.Edges<ConcurrentEdge>(source => source
                .HasSourceReference(row => row.From)
                .HasTargetReference(row => row.To));

            graph.UseInstalledWorksets("ConcurrentStage");
        });
    }

    /// <summary>Declares the actual migrated principal purpose used by both independent operations.</summary>
    public sealed class ConcurrentStageGraph : GraphAccess<long, string>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ConcurrentNode : INativeHostEntity
    {
        public long Id { get; set; }
        public required string Value { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ConcurrentEdge : INativeHostEntity
    {
        public long Id { get; set; }
        public long FromId { get; set; }
        public long ToId { get; set; }
        public required ConcurrentNode From { get; set; }
        public required ConcurrentNode To { get; set; }
    }

    private sealed class OwnerClaimBarrier : DbCommandInterceptor
    {
        private readonly string _ownerAddress;

        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _entered;

        public OwnerClaimBarrier(
            string ownerAddress
        )
        {
            _ownerAddress = ownerAddress;
        }

        internal int Entered => Volatile.Read(ref _entered);

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            if (command.CommandText.StartsWith($$"""INSERT INTO {{_ownerAddress}} """, StringComparison.Ordinal))
            {
                if (Interlocked.Increment(ref _entered) == 2)
                {
                    _release.TrySetResult();
                }

                await _release.Task.WaitAsync(cancellationToken);
            }

            return result;
        }
    }
}
