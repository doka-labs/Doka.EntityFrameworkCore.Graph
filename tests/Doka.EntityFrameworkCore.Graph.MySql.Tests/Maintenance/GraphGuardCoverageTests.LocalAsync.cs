namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphGuardCoverageTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Compares real captured nodes and originals while preserving independent reader cleanup.</summary>
    [Theory]
    [MemberData(nameof(EndpointReaderFailures))]
    public async Task LocalAsync_ProtectedEndpointComparison_RetainsPrimaryCleanupAndSnapshotOwnership(
        string target,
        string stage,
        bool cleanupOnly
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = stage is "same-physical"
            ? await CreateAliasDatabaseAsync(target, cancellationToken)
            : await MaintenanceFixture.CreateAsync(_servers, target, "both", true, cancellationToken);

        var localCancellationToken = new CancellationToken(canceled: true);
        var primary = new OperationCanceledException(
            "Actual protected endpoint comparison failed.",
            localCancellationToken);

        var cleanup = new IOException("Actual protected endpoint reader cleanup failed.");
        var fault = new AcquisitionReaderFault(
            stage,
            cleanupOnly
                ? null
                : primary,
            cleanup,
            database.Target.IsMariaDb);

        await using var context = database.CreateContext(interceptor: fault);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (stage is not "same-physical")
        {
            await InitializeAsync(context, true, cancellationToken);
        }

        var binding = stage is "same-physical"
            ? context
                .Graph<AliasGraph>()
                .InGraph(7L)
                .Mutations()
                .Binding
            : context
                .Graph<MaintenanceFixture.NamedGraph>()
                .InGraph(7L)
                .Mutations()
                .Binding;

        var request = new GraphEdgeAddRequest<long, string, Guid>(
            binding,
            Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"),
            new EdgeInput<string>("first", "second", EdgeKind.Directed),
            default);

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding.HostBinding,
            execution,
            boundary,
            cancellationToken);

        var protection = stage is "same-node"
            ? await MySqlGraphWriteProtection.LocalAsync(frame, request, cancellationToken)
            : null;

        fault.Armed = true;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            if (protection is null)
            {
                protection = await MySqlGraphWriteProtection.LocalAsync(frame, request, cancellationToken);
            }
            else
            {
                var original = protection.Originals.Single();
                await protection.RequireClaimedStructureAsync(original, EdgeKind.Directed, cancellationToken);
            }
        });

        fault.Armed = false;
        protection?.Dispose();
        var retained = execution.RetainedRecords;
        var recorded = boundary.CleanupFailures.ToArray();
        var native = await MaintenanceFixture.ScalarAsync(context, "SELECT 1", cancellationToken);
        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The injected fault was lost."),
            CancellationToken.None);

        // Assert
        Assert.Same(
            cleanupOnly
                ? cleanup
                : primary,
            failure);

        if (cleanupOnly)
        {
            Assert.Empty(recorded);
        }
        else
        {
            Assert.Same(cleanup, Assert.Single(recorded));
        }

        Assert.True(fault.Reader?.InnerDisposed);
        Assert.Equal(0L, retained);
        Assert.Equal(1L, native);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Raw literal reads bypass synthetic wrapper reads while preserving actual owner cleanup.</summary>
    [Theory]
    [MemberData(nameof(LiteralReaderFailures))]
    public async Task LocalAsync_NativeLiteralReader_BypassesWrapperReadsAndPreservesActualOwnerCleanup(
        string target,
        bool cleanupOnly
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            ConfigureLiteralGraph,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var primary = new OperationCanceledException(
            "Actual canonical literal read failed.",
            new CancellationToken(canceled: true));

        var cleanup = new IOException("Actual canonical literal reader cleanup failed.");
        var fault = new AcquisitionReaderFault(
            "literal",
            cleanupOnly
                ? null
                : primary,
            cleanup,
            database.Target.IsMariaDb);

        await using var context = database.CreateContext(interceptor: fault);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            context,
            "INSERT INTO `MaintGraphs` (`Id`) VALUES (7)",
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            context,
            """
            INSERT INTO `MaintNodes` (`StorageId`, `GraphId`, `Id`, `Enabled`, `Payload`)
            VALUES (UNHEX('11111111111111111111111111111111'), 7, 'first', 1, 'ok'),
            (UNHEX('22222222222222222222222222222222'), 7, 'second', 1, 'ok')
            """,
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = context
            .Graph<LiteralGraph>()
            .InGraph(7L)
            .Mutations()
            .Binding;

        var request = new GraphEdgeAddRequest<long, LiteralNodeKey, Guid>(
            binding,
            Guid.NewGuid(),
            new EdgeInput<LiteralNodeKey>(new LiteralNodeKey(3, "first"), new LiteralNodeKey(3, "second")),
            default);

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding.HostBinding,
            execution,
            boundary,
            cancellationToken);

        fault.Armed = true;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var protection = await MySqlGraphWriteProtection.LocalAsync(frame, request, cancellationToken);
        });

        fault.Armed = false;
        var retained = execution.RetainedRecords;
        var recorded = boundary.CleanupFailures.ToArray();
        var native = await MaintenanceFixture.ScalarAsync(context, "SELECT 1", cancellationToken);
        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The injected fault was lost."),
            CancellationToken.None);

        // Assert
        Assert.Same(cleanup, failure);
        Assert.Empty(recorded);
        Assert.Equal(0, fault.Reader?.ReadCalls);
        Assert.True(fault.Reader?.InnerDisposed);
        Assert.Equal(0L, retained);
        Assert.Equal(1L, native);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
