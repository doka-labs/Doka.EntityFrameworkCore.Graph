namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Verifies native initialization, version ownership, stale no-ops and remove/reinsert incarnations.</summary>
public sealed class GraphPublicVersionTests
{
    private static readonly GraphData<string> s_payload = new("version.payload");
    private readonly GraphDatabaseFixture _fixture;

    public GraphPublicVersionTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Pairs real native profiles with actual Host-owned revision generation and its absent control.</summary>
    public static TheoryData<string, bool> MappedRevisionCases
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
                result.Add(target.Alias, true);
                result.Add(target.Alias, false);
            }

            return result;
        }
    }

    /// <summary>Initializes every existing actual private owner and preserves all already initialized stamps.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task InitializePrivateProofsAsync_ExplicitInitialization_IsCompleteIdempotentAndReceiptOnly(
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
        await SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = host
            .Graph<VersionGraph>()
            .InGraph(7L)
            .Structural();

        // Act
        var initialized = await graph
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken);

        var before = await graph
            .Mutations()
            .Node("Alpha")
            .ReadVersionAsync(cancellationToken);

        var actualStampHex = await NativeStampHexAsync(host, cancellationToken);
        var transportedStampHex = await host
            .Database
            .SqlQueryRaw<string>(
                "SELECT HEX({0}) AS Value",
                before.State.Version.Value!)
            .SingleAsync(cancellationToken);

        var repeated = await graph
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken);

        var after = await graph
            .Mutations()
            .Node("ALPHA")
            .ReadVersionAsync(cancellationToken);

        var report = await graph
            .Maintenance()
            .ValidateAsync(
                new GraphValidationOptions
                {
                    Areas = GraphValidationAreas.VersionProofs,
                },
                cancellationToken);

        // Assert
        Assert.Equal(4L, initialized.InitializedOwners.Value);
        Assert.Equal(0L, initialized.ExistingOwners.Value);
        Assert.Equal(0L, repeated.InitializedOwners.Value);
        Assert.Equal(4L, repeated.ExistingOwners.Value);
        Assert.Equal(before.Export(), after.Export());
        Assert.Equal(actualStampHex, transportedStampHex);
        Assert.True(report.IsValid);
        Assert.Equal(GraphMaintenanceReadBasis.QualifiedWriteScope, initialized.Observation.Kind);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Requires original native 64-bit integer headers and exact boundary values.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteReaderAsync_IntegralWire_PreservesNative64BitHeadersAndCompleteSignedUnsignedLimits(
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
        await host.Database.OpenConnectionAsync(cancellationToken);
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = $$"""
            SELECT {{
                MySqlGraphDirectQuery.IntegralWireSql("@small", unsigned: false)
            }} AS Small,{{
                MySqlGraphDirectQuery.IntegralWireSql("@minimum", unsigned: false)
            }} AS Minimum,{{
                MySqlGraphDirectQuery.IntegralWireSql("@maximum", unsigned: false)
            }} AS Maximum,{{
                MySqlGraphDirectQuery.IntegralWireSql("@unsigned", unsigned: true)
            }} AS UnsignedMaximum
            """;

        command.Parameters.Add(new MySqlParameter("small", MySqlDbType.Int32) { Value = 2 });
        command.Parameters.Add(new MySqlParameter("minimum", MySqlDbType.Int64) { Value = long.MinValue });
        command.Parameters.Add(new MySqlParameter("maximum", MySqlDbType.Int64) { Value = long.MaxValue });
        command.Parameters.Add(new MySqlParameter("unsigned", MySqlDbType.UInt64) { Value = ulong.MaxValue });
        Type[] types;
        object[] values;
        Type readerType;
        bool first;
        bool more;

        // Act
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            readerType = reader.GetType();
            first = await reader.ReadAsync(cancellationToken);
            types = Enumerable
                .Range(0, reader.FieldCount)
                .Select(reader.GetFieldType)

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray();

            values = first
                ? Enumerable
                    .Range(0, reader.FieldCount)
                    .Select(reader.GetValue)

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray()
                : [];

            more = first && await reader.ReadAsync(cancellationToken);
        }

        // Assert
        Assert.Equal(typeof(MySqlDataReader), readerType);
        Assert.True(first);
        Assert.Equal([typeof(long), typeof(long), typeof(long), typeof(ulong)], types);
        Assert.Equal([2L, long.MinValue, long.MaxValue, ulong.MaxValue], values);
        Assert.False(more);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Requires lossless actual ASCII comparison for imported canonical identity scalars.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ImportNodeVersion_NativeAsciiIdentity_RoundtripNeverAliasesAnUnrepresentableTokenScalar(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                Configure(model);
                model
                    .Entity<VersionNode>()
                    .Property(row => row.Id)
                    .UseCollation("ascii_bin");

                model
                    .Entity<VersionEdge>()
                    .Property(row => row.From)
                    .UseCollation("ascii_bin");

                model
                    .Entity<VersionEdge>()
                    .Property(row => row.To)
                    .UseCollation("ascii_bin");
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.ExecuteSqlRawAsync("INSERT INTO `VersionNodes` (`Id`) VALUES ('?')", cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = host
            .Graph<VersionGraph>()
            .InGraph(7L)
            .Structural();

        await graph
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken);

        var writer = graph.Mutations();
        var before = await writer
            .Node("?")
            .ReadVersionAsync(cancellationToken);

        var state = before.State;
        var identity = state.LogicalIdentity[0];
        var foreign = new GraphVersionState(
            state.Role,
            state.Domain,
            state.Graph,
            state.Source,
            state.Address,
            state.Version,
            state.Incarnation,
            state.InstanceIncarnation,
            [
                identity with { Values = [new GraphVersionField(identity.Values[0].Property, "\u03A9")] },
            ],
            state.Kind);

        var transported = new GraphNodeVersion<long, string>(foreign, before.Graph, "\u03A9").Export();
        using var observation = database.Probe.Observe();

        // Act
        var imported = writer.ImportNodeVersion(transported);
        var valid = await writer
            .Node("?")
            .IfVersion(before)
            .EnsureAsync(cancellationToken);

        var rejected = await Record.ExceptionAsync(() => writer
            .Node("?")
            .IfVersion(imported)
            .EnsureAsync(cancellationToken));

        var catalogReads = database.Probe.Commands.Count(command => command.Sql.Contains(
            "FROM information_schema.COLLATIONS",
            StringComparison.Ordinal));

        // Assert
        Assert.Equal(GraphAddOutcome.AlreadyPresent, valid.Outcome);
        Assert.Equal("\u03A9", imported.NodeKey);
        Assert.Equal(
            GraphMutationRejectionReason.VersionConflict,
            Assert.IsType<GraphMutationRejectedException>(rejected)
                .Reason);

        Assert.Equal(2, catalogReads);
        Assert.Equal(
            1,
            await host
                .Set<VersionNode>()
                .CountAsync(cancellationToken));

        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Preserves native aliases and no-ops while rejecting stale proofs after real reinsertion.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task EnsureAsync_ImportedEdgeProof_ChecksNativeAliasNoopStaleAndAba(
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

        byte[] exported;
        await using (var first = database.CreateContext())
        {
            await SeedAsync(first, cancellationToken);
            await using var firstTransaction = await first.Database.BeginTransactionAsync(
                IsolationLevel.RepeatableRead,
                cancellationToken);

            var graph = first
                .Graph<VersionGraph>()
                .InGraph(7L)
                .Structural();

            await graph
                .Maintenance()
                .InitializePrivateProofsAsync(cancellationToken);

            exported = (await graph
                .Mutations()
                .Edge(Key())
                .ReadVersionAsync(cancellationToken)).Export();

            await firstTransaction.CommitAsync(cancellationToken);
        }

        await using var host = database.CreateContext();
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var writer = host
            .Graph<VersionGraph>()
            .InGraph(7L)
            .Structural()
            .Mutations();

        var imported = writer.ImportEdgeVersion(exported);
        Array.Clear(exported);

        // Act
        var noop = await writer
            .Edge(Key("ALPHA", "beta"))
            .IfVersion(imported)
            .EnsureAsync(new EdgeInput<string>("alpha", "BETA"), cancellationToken);

        var unchanged = await writer
            .Edge(Key())
            .ReadVersionAsync(cancellationToken);

        await writer
            .Edge(Key())
            .IfVersion(imported)
            .RemoveAsync(cancellationToken);

        var staleAbsent = await Record.ExceptionAsync(() => writer
            .Edge(Key())
            .IfVersion(imported)
            .RemoveAsync(cancellationToken));

        await writer
            .Edge(Key())
            .EnsureAsync(new EdgeInput<string>("Alpha", "Beta"), cancellationToken);

        var recreated = await writer
            .Edge(Key())
            .ReadVersionAsync(cancellationToken);

        var staleRecreated = await Record.ExceptionAsync(() => writer
            .Edge(Key())
            .IfVersion(imported)
            .EnsureAsync(new EdgeInput<string>("Alpha", "Beta"), cancellationToken));

        var actual = await host
            .Set<VersionEdge>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphAddOutcome.AlreadyPresent, noop.Outcome);
        Assert.Equal(imported.Export(), unchanged.Export());
        Assert.IsType<GraphMutationRejectedException>(staleAbsent);
        Assert.IsType<GraphMutationRejectedException>(staleRecreated);
        Assert.NotEqual(imported.Export(), recreated.Export());
        Assert.Equal(1, actual);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>An unrelated edge mutation invalidates an instance precondition before a no-op.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task EnsureAsync_InstanceVersion_IsRecheckedBeforeNativeNoop(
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
        await SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = host
            .Graph<VersionGraph>()
            .InGraph(7L)
            .Structural();

        await graph
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken);

        var writer = graph.Mutations();
        var before = await writer.ReadVersionAsync(cancellationToken);
        await writer
            .Edge(Key("Beta", "Alpha"))
            .EnsureAsync(new EdgeInput<string>("Beta", "Alpha"), cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => writer
            .IfVersion(before)
            .Edge(Key())
            .EnsureAsync(new EdgeInput<string>("Alpha", "Beta"), cancellationToken));

        var current = await writer.ReadVersionAsync(cancellationToken);

        // Assert
        Assert.IsType<GraphMutationRejectedException>(failure);
        Assert.NotEqual(before.Export(), current.Export());
        Assert.Equal(
            2,
            await host
                .Set<VersionEdge>()
                .CountAsync(cancellationToken));

        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Consumes actual native revision output and atomically rejects a missing Host-owned successor.</summary>
    [Theory]
    [MemberData(nameof(MappedRevisionCases))]
    public async Task ReplaceAsync_MappedRevision_UsesActualHostGeneratorAndRejectsUnchangedSuccessor(
        string target,
        bool generator
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, mapped: true),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        if (generator)
        {
            await MaintenanceFixture.ExecuteAsync(
                host,
                """
                CREATE TRIGGER `VersionRevision` BEFORE UPDATE ON `VersionEdges` FOR EACH ROW
                SET NEW.`Revision` = UUID()
                """,
                cancellationToken);
        }

        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = host
            .Graph<VersionGraph>()
            .InGraph(7L)
            .Structural();

        await graph
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken);

        var edge = graph
            .Mutations()
            .Edge(Key());

        var before = await edge.ReadVersionAsync(cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => edge
            .WithData(s_payload)
            .IfVersion(before)
            .ReplaceAsync("changed", cancellationToken));

        var value = await host
            .Set<VersionEdge>()
            .Select(row => row.Payload)
            .SingleAsync(cancellationToken);

        var after = await edge.ReadVersionAsync(cancellationToken);

        // Assert
        if (generator)
        {
            Assert.Null(failure);
            Assert.Equal("changed", value);
            Assert.NotEqual(before.Export(), after.Export());
        }
        else
        {
            Assert.IsType<GraphMutationRejectedException>(failure);
            Assert.Equal("before", value);
            Assert.Equal(before.Export(), after.Export());
        }

        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Reads native node aliases and rejects old tokens across actual Host removal and readdition.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task EnsureAsync_NodeVersion_PreservesNoopAndRejectsActualRemoveReaddAba(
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
        await SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = host
            .Graph<VersionGraph>()
            .InGraph(7L)
            .Structural();

        await graph
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken);

        var writer = graph.Mutations();
        await writer
            .Edge(Key())
            .RemoveAsync(cancellationToken);

        var before = await writer
            .Node("Alpha")
            .ReadVersionAsync(cancellationToken);

        var imported = writer.ImportNodeVersion(before.Export());

        // Act
        var noop = await writer
            .Node("ALPHA")
            .IfVersion(imported)
            .EnsureAsync(cancellationToken);

        var unchanged = await writer
            .Node("alpha")
            .ReadVersionAsync(cancellationToken);

        await writer
            .Node("Alpha")
            .IfVersion(imported)
            .RemoveUsingHostAsync(
                callbackCancellationToken =>
                    host.Database.ExecuteSqlRawAsync(
                        "DELETE FROM `VersionNodes` WHERE `Id` = 'Alpha'",
                        callbackCancellationToken),
                cancellationToken);

        var staleAbsent = await Record.ExceptionAsync(() => writer
            .Node("Alpha")
            .IfVersion(imported)
            .EnsureAsync(cancellationToken));

        await writer
            .Node("Alpha")
            .AddUsingHostAsync(
                callbackCancellationToken =>
                    host.Database.ExecuteSqlRawAsync(
                        "INSERT INTO `VersionNodes` (`Id`) VALUES ('Alpha')",
                        callbackCancellationToken),
                cancellationToken);

        var after = await writer
            .Node("Alpha")
            .ReadVersionAsync(cancellationToken);

        var staleReadded = await Record.ExceptionAsync(() => writer
            .Node("Alpha")
            .IfVersion(imported)
            .EnsureAsync(cancellationToken));

        // Assert
        Assert.Equal(GraphAddOutcome.AlreadyPresent, noop.Outcome);
        Assert.Equal(before.Export(), unchanged.Export());
        Assert.IsType<GraphMutationRejectedException>(staleAbsent);
        Assert.IsType<GraphMutationRejectedException>(staleReadded);
        Assert.NotEqual(before.Export(), after.Export());
        Assert.Equal(
            2,
            await host
                .Set<VersionNode>()
                .CountAsync(cancellationToken));

        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Compensates a real private insert and preserves its failure and usable Host scope.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task InitializePrivateProofsAsync_InitializationFailureAfterActualPrivateInsert_RestoresCompletePrefix(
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

        var expected = new InvalidOperationException("Injected after actual private proof insertion.");
        var interceptor = new FailPrivateInsert(expected);
        await using var host = database.CreateContext(interceptor: interceptor);
        await SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = host
            .Graph<VersionGraph>()
            .InGraph(7L)
            .Structural();

        // Act
        var failure = await Record.ExceptionAsync(() => graph
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken));

        var nodes = await MaintenanceFixture.ScalarAsync(
            host,
            "SELECT COUNT(*) FROM `VersionNodes`",
            cancellationToken);

        var proofs =
            await MaintenanceFixture.ScalarAsync(host, "SELECT COUNT(*) FROM `VersionNodeProofs`", cancellationToken);

        // Assert
        Assert.Same(expected, failure);
        Assert.Equal(1, interceptor.Effects);
        Assert.Equal(2, nodes);
        Assert.Equal(0, proofs);
        Assert.Equal(GraphRollbackDisposition.ScopeRolledBackHostUsable, GraphFailures.Inspect(expected)!.Disposition);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Consumes the outer instance proof once while independently supplied stale states reject.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteAsync_GroupInstancePrecondition_IsScopedAndDoesNotIgnoreNewStaleTokens(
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
        await SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = host
            .Graph<VersionGraph>()
            .InGraph(7L)
            .Structural();

        await graph
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken);

        var writer = graph.Mutations();
        var initial = await writer.ReadVersionAsync(cancellationToken);

        // Act
        var receipt = await writer
            .IfVersion(initial)
            .ExecuteAsync(
                async (group, callbackCancellationToken) =>
                {
                    await group
                        .Edge(Key("Beta", "Alpha"))
                        .EnsureAsync(new EdgeInput<string>("Beta", "Alpha"), callbackCancellationToken);

                    await group
                        .Edge(Key())
                        .EnsureAsync(new EdgeInput<string>("Alpha", "Beta"), callbackCancellationToken);
                },
                cancellationToken);

        var current = await writer.ReadVersionAsync(cancellationToken);
        var failure = await Record.ExceptionAsync(() => writer
            .IfVersion(current)
            .ExecuteAsync(
                async (group, callbackCancellationToken) =>
                {
                    await group
                        .Edge(Key("Beta", "Alpha"))
                        .RemoveAsync(callbackCancellationToken);

                    var independent = writer.ImportInstanceVersion(current.Export());
                    await writer
                        .IfVersion(independent)
                        .Edge(Key())
                        .EnsureAsync(new EdgeInput<string>("Alpha", "Beta"), callbackCancellationToken);
                },
                cancellationToken));

        var restored = await writer.ReadVersionAsync(cancellationToken);

        // Assert
        Assert.Equal(2, receipt.CompletedOperationCount);
        Assert.True(receipt.HasDirectChanges);
        Assert.IsType<GraphMutationRejectedException>(failure);
        Assert.Equal(current.Export(), restored.Export());
        Assert.Equal(
            2,
            await host
                .Set<VersionEdge>()
                .CountAsync(cancellationToken));

        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Resolves split proof owners and binds surviving Host nodes to the actual instance lifetime.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task RemoveAsync_SplitInstanceProofs_AdvanceAndRejectOldNodeTokensAfterEndAndReinitialization(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, mapped: false, splitInstance: true),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            host,
            "INSERT INTO `VersionInstances` (`Id`) VALUES (7)",
            cancellationToken);

        await SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = host
            .Graph<VersionGraph>()
            .InGraph(7L)
            .Structural();

        var initialized = await graph
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken);

        var writer = graph.Mutations();
        var before = await writer.ReadVersionAsync(cancellationToken);
        var nodeBefore = await writer
            .Node("Alpha")
            .ReadVersionAsync(cancellationToken);

        // Act
        await writer
            .Edge(Key())
            .RemoveAsync(cancellationToken);

        var afterEdgeChange = await writer.ReadVersionAsync(cancellationToken);
        await writer.Instance.EndUsingHostAsync(
            async callbackCancellationToken =>
                await host.Database.ExecuteSqlRawAsync(
                    "UPDATE `VersionInstances` SET `Active` = 0 WHERE `Id` = 7",
                    callbackCancellationToken),
            cancellationToken);

        await host.Database.ExecuteSqlRawAsync(
            "UPDATE `VersionInstances` SET `Active` = 1 WHERE `Id` = 7",
            cancellationToken);

        await graph
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken);

        var nodeAfter = await writer
            .Node("Alpha")
            .ReadVersionAsync(cancellationToken);

        var stale = await Record.ExceptionAsync(() => writer
            .Node("Alpha")
            .IfVersion(nodeBefore)
            .EnsureAsync(cancellationToken));

        // Assert
        Assert.Equal(5L, initialized.InitializedOwners.Value);
        Assert.NotEqual(before.State.Version.Entity, before.State.Incarnation.Entity);
        Assert.NotEqual(before.State.Version.Value, afterEdgeChange.State.Version.Value);
        Assert.Equal(before.State.Incarnation.Value, afterEdgeChange.State.Incarnation.Value);
        Assert.Equal(nodeBefore.State.Version.Value, nodeAfter.State.Version.Value);
        Assert.Equal(nodeBefore.State.Incarnation.Value, nodeAfter.State.Incarnation.Value);
        Assert.NotEqual(nodeBefore.State.InstanceIncarnation!.Value, nodeAfter.State.InstanceIncarnation!.Value);
        Assert.IsType<GraphMutationRejectedException>(stale);
        Assert.Equal(
            2,
            await host
                .Set<VersionNode>()
                .CountAsync(cancellationToken));

        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Retains native opaque proof bytes even when the Host converter collapses two real revisions.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReplaceAsync_LossyHostProofConverter_DoesNotNormalizeNativeTokenOrSuccessor(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                Configure(model, mapped: true);
                model
                    .Entity<VersionEdge>()
                    .Property(row => row.Revision)
                    .HasConversion(
                        new ValueConverter<string, string>(
                            value => value.ToLowerInvariant(),
                            value => value.ToLowerInvariant()))
                    .UseCollation("utf8mb4_bin");
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            host,
            "UPDATE `VersionEdges` SET `Revision` = 'REV-A'",
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            host,
            """
            CREATE TRIGGER `VersionRevision` BEFORE UPDATE ON `VersionEdges` FOR EACH ROW
            SET NEW.`Revision` = LOWER(OLD.`Revision`)
            """,
            cancellationToken);

        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = host
            .Graph<VersionGraph>()
            .InGraph(7L)
            .Structural();

        await graph
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken);

        var writer = graph.Mutations();
        var before = await writer
            .Edge(Key())
            .ReadVersionAsync(cancellationToken);

        // Act
        var receipt = await writer
            .Edge(Key())
            .IfVersion(writer.ImportEdgeVersion(before.Export()))
            .WithData(s_payload)
            .ReplaceAsync("changed", cancellationToken);

        var after = await writer
            .Edge(Key())
            .ReadVersionAsync(cancellationToken);

        var stale = await Record.ExceptionAsync(() => writer
            .Edge(Key())
            .IfVersion(before)
            .EnsureAsync(new EdgeInput<string>("Alpha", "Beta"), cancellationToken));

        // Assert
        Assert.Equal(GraphChangeOutcome.Changed, receipt.Outcome);
        Assert.Equal("REV-A", Assert.IsType<string>(before.State.Version.Value));
        Assert.Equal("rev-a", Assert.IsType<string>(after.State.Version.Value));
        Assert.IsType<GraphMutationRejectedException>(stale);
        Assert.Equal(
            "changed",
            await host
                .Set<VersionEdge>()
                .Select(row => row.Payload)
                .SingleAsync(cancellationToken));

        Assert.Equal(
            "rev-a",
            await host
                .Set<VersionEdge>()
                .Select(row => row.Revision)
                .SingleAsync(cancellationToken));

        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static SimpleEdgeKey<string> Key(
        string first = "Alpha",
        string second = "Beta"
    ) => new(first, second, EdgeKind.Directed);

    private static async Task<string> NativeStampHexAsync(
        NativeContext context,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = "SELECT HEX(`PrivateVersion`) FROM `VersionNodeProofs` WHERE `OwnerAddress0` = 'Alpha'";

        return Assert.IsType<string>(await command.ExecuteScalarAsync(cancellationToken));
    }

    internal static async Task SeedAsync(
        NativeContext context,
        CancellationToken cancellationToken
    )
    {
        await context.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            context,
            "INSERT INTO `VersionNodes` (`Id`) VALUES ('Alpha'), ('Beta')",
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            context,
            "INSERT INTO `VersionEdges` (`Id`, `From`, `To`) VALUES (1, 'Alpha', 'Beta')",
            cancellationToken);
    }

    internal static void Configure(
        ModelBuilder model
    ) => Configure(model, mapped: false);

    private static void Configure(
        ModelBuilder model,
        bool mapped
    ) => Configure(model, mapped, splitInstance: false);

    internal static void Configure(
        ModelBuilder model,
        bool mapped,
        bool splitInstance,
        bool filtered = false
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<VersionNode>()
            .ToTable("VersionNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<VersionNode>()
            .Property(row => row.Id)
            .HasMaxLength(64)
            .ValueGeneratedNever();

        model
            .Entity<VersionNode>()
            .Property(row => row.GraphId)
            .HasDefaultValue(7L);

        model
            .Entity<VersionEdge>()
            .ToTable("VersionEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<VersionEdge>()
            .Property(row => row.Id)
            .ValueGeneratedOnAdd();

        model
            .Entity<VersionEdge>()
            .Property(row => row.From)
            .HasMaxLength(64);

        model
            .Entity<VersionEdge>()
            .Property(row => row.To)
            .HasMaxLength(64);

        model
            .Entity<VersionEdge>()
            .Property(row => row.Payload)
            .HasMaxLength(64)
            .HasDefaultValue("before");

        model
            .Entity<VersionEdge>()
            .Property(row => row.Revision)
            .HasMaxLength(64)
            .HasDefaultValue("initial");

        model
            .Entity<VersionEdge>()
            .Property(row => row.GraphId)
            .HasDefaultValue(7L);

        if (splitInstance)
        {
            model
                .Entity<VersionInstance>()
                .ToTable("VersionInstances")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            model
                .Entity<VersionInstance>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<VersionInstance>()
                .Property(row => row.Active)
                .HasDefaultValue(true);
        }

        model.HasGraph<VersionGraph>(graph =>
        {
            graph.IsDirected();
            if (splitInstance)
            {
                graph.PrivateInstanceProofs(proof => proof
                    .Incarnation()
                    .ToTable("VersionInstanceProofs"));

                graph.Instances<VersionInstance>(instance => instance
                    .HasGraphKey(row => row.Id)
                    .WhereSource(row => row.Active)
                    .PrivateProofs(proof => proof
                        .Version()
                        .ToTable("VersionOwnerProofs"))
                    .GraphOwned());
            }
            else
            {
                graph
                    .FixedInstance(7L)
                    .PrivateInstanceProofs(proof => proof
                        .Version()
                        .Incarnation()
                        .ToTable("VersionInstanceProofs"));
            }

            graph.HostNodes<VersionNode>(node =>
            {
                node
                    .HasNodeKey(row => row.Id)
                    .PrivateProofs(proof => proof
                        .Version()
                        .Incarnation()
                        .ToTable("VersionNodeProofs"));

                if (splitInstance)
                {
                    node.HasGraphKey(row => row.GraphId);
                }
            });

            graph.Edges<VersionEdge>(edge =>
            {
                edge
                    .HasSource(row => row.From)
                    .HasTarget(row => row.To)
                    .HasData(s_payload, data => data.Map(value => value, row => row.Payload));

                if (filtered)
                {
                    edge.WhereSource(row => row.Payload != "withdrawn");
                }

                if (splitInstance)
                {
                    edge.HasGraphKey(row => row.GraphId);
                }

                if (mapped)
                {
                    edge
                        .HasVersion(row => row.Revision)
                        .PrivateProofs(proof => proof
                            .Incarnation()
                            .ToTable("VersionEdgeProofs"));
                }
                else
                {
                    edge.PrivateProofs(proof => proof
                        .Version()
                        .Incarnation()
                        .ToTable("VersionEdgeProofs"));
                }
            });
        });
    }

    /// <summary>Uses graph-owned private stamps with actual native case-insensitive string identities.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class VersionGraph : GraphAccess<long, string>;

    /// <summary>Supplies a native canonical principal.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class VersionNode : INativeHostEntity
    {
        /// <summary>Gets or sets the complete native node identity.</summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>Gets or sets the complete graph-instance key.</summary>
        public long GraphId { get; set; }
    }

    /// <summary>Supplies an original with independent generated physical identity.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class VersionEdge : INativeHostEntity
    {
        /// <summary>Gets or sets the original's physical identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the source identity.</summary>
        public string From { get; set; } = string.Empty;

        /// <summary>Gets or sets the target identity.</summary>
        public string To { get; set; } = string.Empty;

        /// <summary>Gets or sets the independently mapped payload.</summary>
        public string Payload { get; set; } = string.Empty;

        /// <summary>Gets or sets the opaque revision advanced only by the actual Host-owned generator.</summary>
        public string Revision { get; set; } = string.Empty;

        /// <summary>Gets or sets the complete graph-instance key.</summary>
        public long GraphId { get; set; }
    }

    /// <summary>Supplies the authoritative lifetime owner with private version supplementation.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class VersionInstance : INativeHostEntity
    {
        /// <summary>Gets or sets the complete instance identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets authoritative instance participation without deleting retained Host rows.</summary>
        public bool Active { get; set; } = true;
    }

    private sealed class FailPrivateInsert : DbCommandInterceptor
    {
        private readonly Exception _failure;

        public FailPrivateInsert(
            Exception failure
        )
        {
            _failure = failure;
        }

        internal int Effects { get; private set; }

        public override ValueTask<int> NonQueryExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result,
            CancellationToken cancellationToken = default
        )
        {
            if (command.CommandText.StartsWith("INSERT INTO `VersionNodeProofs`", StringComparison.Ordinal)
                && Effects++ == 0)
            {
                throw _failure;
            }

            return ValueTask.FromResult(result);
        }
    }
}
