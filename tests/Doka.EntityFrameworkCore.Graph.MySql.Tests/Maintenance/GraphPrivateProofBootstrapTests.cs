namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Verifies private-proof bootstrap with independent declared source dependencies.</summary>
public sealed class GraphPrivateProofBootstrapTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphPrivateProofBootstrapTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Pairs actual native profiles with a preexisting Host repeatable-read snapshot.</summary>
    public static TheoryData<string, bool> Cases
    {
        get
        {
            var result = new TheoryData<string, bool>();
            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                result.Add(target.Alias, false);
                result.Add(target.Alias, true);
            }

            return result;
        }
    }

    /// <summary>Distinguishes current participating owners from an incompatible old native read view.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task
        InitializePrivateProofsAsync_MissingPrivateDomainBootstrap_UsesCurrentPopulationOrActualNativeHostAbort(
            string target,
            bool oldSnapshot
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.ExecuteSqlRawAsync(
            "INSERT INTO `BootstrapPolicies` (`Id`, `Enabled`) VALUES (1, 1)",
            cancellationToken);

        await host.Database.ExecuteSqlRawAsync(
            "INSERT INTO `BootstrapNodes` (`Id`, `PolicyId`) VALUES (1, 1)",
            cancellationToken);

        await host.Database.OpenConnectionAsync(cancellationToken);
        var strictSnapshot = await MySqlTestSessionFacts.ReadSnapshotProfileAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        if (oldSnapshot)
        {
            Assert.True(
                await host
                    .Set<BootstrapPolicy>()
                    .Select(row => row.Enabled)
                    .SingleAsync(cancellationToken));
        }

        await using (var other = database.CreateContext())
        {
            await other.Database.ExecuteSqlRawAsync("UPDATE `BootstrapPolicies` SET `Enabled` = 0", cancellationToken);
        }

        var graph = host
            .Graph<BootstrapGraph>()
            .InGraph(7L)
            .Structural();

        GraphPrivateProofInitializationReceipt<long>? receipt = null;

        // Act
        var failure = await Record.ExceptionAsync(async () => receipt = await graph
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken));

        await using var oracle = database.CreateContext();
        var current = await oracle
            .Set<BootstrapNode>()
            .CountAsync(row => row.Policy.Enabled, cancellationToken);

        var initialized = await oracle
            .Database
            .SqlQueryRaw<long>("SELECT COUNT(*) AS Value FROM `BootstrapNodeProofs`")
            .SingleAsync(cancellationToken);

        // Assert
        // WHY: Strict snapshot checks are a session setting, not a MariaDB family guarantee.
        // Older supported defaults admit the current locking population without native error 1020.
        if (oldSnapshot && strictSnapshot is true)
        {
            Assert.Equal(
                1020,
                Assert.IsType<MySqlException>(failure)
                    .Number);

            Assert.Equal(GraphRollbackDisposition.HostAlreadyRolledBack, GraphFailures.Inspect(failure)!.Disposition);
            Assert.Null(receipt);
        }
        else
        {
            Assert.Null(failure);
            Assert.Equal(1L, receipt!.InitializedOwners.Value);
            Assert.Same(transaction, host.Database.CurrentTransaction);
        }

        Assert.Equal(0, current);
        Assert.Equal(0, initialized);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Never promotes an own newly created proof stamp into an ordinary Host snapshot baseline.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task
        InitializePrivateProofsAsync_CreatedSelectedOwner_RequiresANewHostTransactionBeforeDependencyReads(
            string target
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedParticipatingAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = host
            .Graph<BootstrapGraph>()
            .InGraph(7L)
            .Structural();

        // Act
        var receipt = await graph
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken);

        var sameEpoch = await Record.ExceptionAsync(() => graph
            .Mutations()
            .Node(1L)
            .ReadVersionAsync(cancellationToken));

        await transaction.CommitAsync(cancellationToken);
        await using var renewed = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var version = await graph
            .Mutations()
            .Node(1L)
            .ReadVersionAsync(cancellationToken);

        // Assert
        Assert.Equal(2L, receipt.InitializedOwners.Value);
        var incompatible = Assert.IsType<GraphQueryException>(sameEpoch);
        Assert.Equal(GraphQueryFailureReason.IncompatibleReadView, incompatible.Reason);
        Assert.Contains("without an ordinary baseline", incompatible.Message, StringComparison.Ordinal);
        Assert.Equal(1L, version.NodeKey);
        Assert.Same(renewed, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Restores the real created-owner journal after failure following native proof insertion.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task
        InitializePrivateProofsAsync_FailureAfterCreatedOwnerPublication_RestoresTheHostEpochAndPrivatePrefix(
            string target
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var expected = new InvalidOperationException("Injected initialized-owner validation failure.");
        var interceptor = new FailInitializedValidation(expected);
        await using var host = database.CreateContext(interceptor: interceptor);
        await SeedParticipatingAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = host
            .Graph<BootstrapGraph>()
            .InGraph(7L)
            .Structural();

        // Act
        var failure = await Record.ExceptionAsync(() => graph
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken));

        var remaining = await MaintenanceFixture.ScalarAsync(
            host,
            "SELECT COUNT(*) FROM `BootstrapInstanceProofs`",
            cancellationToken);

        var retry = await graph
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken);

        var sameEpoch = await Record.ExceptionAsync(() => graph
            .Mutations()
            .Node(1L)
            .ReadVersionAsync(cancellationToken));

        // Assert
        Assert.Same(expected, failure);
        Assert.True(interceptor.Failed);
        Assert.Equal(0, remaining);
        Assert.Equal(GraphRollbackDisposition.ScopeRolledBackHostUsable, GraphFailures.Inspect(expected)!.Disposition);
        Assert.Equal(2L, retry.InitializedOwners.Value);
        var incompatible = Assert.IsType<GraphQueryException>(sameEpoch);
        Assert.Equal(GraphQueryFailureReason.IncompatibleReadView, incompatible.Reason);
        Assert.Contains("without an ordinary baseline", incompatible.Message, StringComparison.Ordinal);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static async Task SeedParticipatingAsync(
        NativeContext host,
        CancellationToken cancellationToken
    )
    {
        await host.Database.ExecuteSqlRawAsync(
            "INSERT INTO `BootstrapPolicies` (`Id`, `Enabled`) VALUES (1, 1)",
            cancellationToken);

        await host.Database.ExecuteSqlRawAsync(
            "INSERT INTO `BootstrapNodes` (`Id`, `PolicyId`) VALUES (1, 1)",
            cancellationToken);
    }

    private static void Configure(
        ModelBuilder model
    )
    {
        model
            .Entity<BootstrapPolicy>()
            .ToTable("BootstrapPolicies")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<BootstrapPolicy>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<BootstrapNode>()
            .ToTable("BootstrapNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<BootstrapNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<BootstrapNode>()
            .HasOne(row => row.Policy)
            .WithMany()
            .HasForeignKey(row => row.PolicyId);

        model.HasGraph<BootstrapGraph>(graph =>
        {
            graph
                .IsDirected()
                .FixedInstance(7L)
                .PrivateInstanceProofs(proof => proof
                    .Version()
                    .Incarnation()
                    .ToTable("BootstrapInstanceProofs"));

            graph.HostNodes<BootstrapNode>(node => node
                .HasNodeKey(row => row.Id)
                .WhereSource(row => row.Policy.Enabled)
                .PrivateProofs(proof => proof
                    .Version()
                    .Incarnation()
                    .ToTable("BootstrapNodeProofs")));

            graph.HasHostReadProof<long>(
                "bootstrap",
                proof => proof
                    .FromPrivateInstance()
                    .HostNodes<BootstrapNode>()
                    .FixedDependency<BootstrapPolicy>());
        });
    }

    /// <summary>Uses a declared private proof owner for an independent policy dependency.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class BootstrapGraph : GraphAccess<long, long>;

    /// <summary>Supplies a separately mapped dependency that can change before protection acquisition.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class BootstrapPolicy : INativeHostEntity
    {
        /// <summary>Gets or sets the actual dependency identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets current source participation.</summary>
        public bool Enabled { get; set; }
    }

    /// <summary>Declares participation through the separately mapped policy row.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class BootstrapNode : INativeHostEntity
    {
        /// <summary>Gets or sets the canonical node identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the complete policy reference.</summary>
        public long PolicyId { get; set; }

        /// <summary>Gets or sets the mapped policy navigation.</summary>
        public BootstrapPolicy Policy { get; set; } = new();
    }

    private sealed class FailInitializedValidation : DbCommandInterceptor
    {
        private readonly Exception _failure;

        private bool _inserted;

        public FailInitializedValidation(
            Exception failure
        )
        {
            _failure = failure;
        }

        internal bool Failed { get; private set; }

        public override ValueTask<int> NonQueryExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result,
            CancellationToken cancellationToken = default
        )
        {
            _inserted |= command.CommandText.StartsWith(
                "INSERT INTO `BootstrapInstanceProofs`",
                StringComparison.Ordinal);

            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (_inserted
                && !Failed
                && command.CommandText.Contains("`BootstrapNodeProofs`", StringComparison.Ordinal))
            {
                Failed = true;
                throw _failure;
            }

            return ValueTask.FromResult(result);
        }
    }
}
