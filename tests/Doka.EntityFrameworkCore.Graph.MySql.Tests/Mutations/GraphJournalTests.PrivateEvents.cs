namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphJournalTests
{
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_FailedCallback_AllowsFreshCaptureOnSameSession(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await InstallAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var rejected = new InvalidOperationException("Reject the first capture.");
        var failure = await Record.ExceptionAsync(async () => await Capture(host)
            .ExecuteAsync(
                async (_, writeCancellationToken) =>
                {
                    await host
                        .Set<Link>()
                        .Where(link => link.Source == "B")
                        .ExecuteDeleteAsync(writeCancellationToken);

                    throw rejected;
                },
                (_, _) => throw new InvalidOperationException("A failed callback must not publish."),
                cancellationToken));

        var result = new Result();
        using var observation = database.Probe.Observe();

        // Act
        await Capture(host)
            .RemoveEdgeAsync("b", "c", result.ReadAsync, cancellationToken);

        var journalRows = await JournalRowsAsync(host, cancellationToken);

        // Assert
        Assert.Same(rejected, failure);
        AssertCaptured(database);
        Assert.Equal([("A", "C"), ("B", "C")], result.Removed);
        Assert.Empty(result.Added);
        Assert.Equal(0, journalRows);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_ReplacedEventWorkspace_RejectsPublicationAndPreservesReplacement(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await InstallAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var published = false;
        var replaced = false;

        // Act
        var failure = await Record.ExceptionAsync(async () => await Capture(host)
            .ExecuteAsync(
                async (_, writeCancellationToken) =>
                {
                    await host
                        .Set<Link>()
                        .Where(link => link.Source == "B")
                        .ExecuteDeleteAsync(writeCancellationToken);

                    // WHY: Replace the target with a plausible empty event table. A successful DROP
                    // by name alone could publish an empty delta and also destroy another owner's table.
                    await host.Database.ExecuteSqlRawAsync(
                        """
                        DROP TEMPORARY TABLE doka_graph_changes;
                        CREATE TEMPORARY TABLE doka_graph_changes (
                            id BIGINT PRIMARY KEY, owner_id BIGINT, kind CHAR(1), old_source VARCHAR(64),
                            old_target VARCHAR(64), new_source VARCHAR(64), new_target VARCHAR(64), replacement INT
                        ) ENGINE=InnoDB
                        """,
                        writeCancellationToken);

                    replaced = true;
                },
                (_, _) =>
                {
                    published = true;

                    return Task.CompletedTask;
                },
                cancellationToken));

        var replacementRows = await host
            .Database
            .SqlQueryRaw<long>("SELECT COUNT(*) AS Value FROM doka_graph_changes")
            .SingleAsync(cancellationToken);

        // WHY: The test owns the replacement and removes it even after cancellation, so no later
        // session on a reused connection can observe it.
        await host.Database.ExecuteSqlRawAsync("DROP TEMPORARY TABLE doka_graph_changes", CancellationToken.None);

        // Assert
        Assert.True(replaced);
        Assert.NotNull(failure);
        Assert.Equal(
            GraphRollbackDisposition.HostRollbackRequired,
            GraphFailures.Inspect(failure)
                ?.Disposition);

        Assert.False(published);
        Assert.Equal(0L, replacementRows);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_DurableEventEscapesPrivateCapture_RejectsBeforeConsumer(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await InstallAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var published = false;
        long escaped = 0;

        // Act
        var failure = await Record.ExceptionAsync(async () => await Capture(host)
            .ExecuteAsync(
                async (_, writeCancellationToken) =>
                {
                    // WHY: Recreate the exact private role after forcing an event to the durable target.
                    // The operation column alone cannot distinguish this route from a legitimate empty capture.
                    var declaration = await ReadDefinitionAsync(host, writeCancellationToken);
                    await host.Database.ExecuteSqlRawAsync(
                        "DROP TEMPORARY TABLE doka_graph_changes",
                        writeCancellationToken);

                    await host
                        .Set<Link>()
                        .Where(link => link.Source == "B")
                        .ExecuteDeleteAsync(writeCancellationToken);

                    escaped = await host
                        .Database
                        .SqlQueryRaw<long>(
                            "SELECT COUNT(*) AS Value FROM doka_graph_changes WHERE owner_id = CONNECTION_ID()")
                        .SingleAsync(writeCancellationToken);

                    await host.Database.ExecuteSqlRawAsync(declaration, writeCancellationToken);
                },
                (_, _) =>
                {
                    published = true;

                    return Task.CompletedTask;
                },
                cancellationToken));

        var remainingLinks = await host
            .Set<Link>()
            .CountAsync(cancellationToken);

        var journalRows = await JournalRowsAsync(host, cancellationToken);

        // Assert
        Assert.Equal(1, escaped);
        Assert.IsType<GraphMutationRejectedException>(failure);
        Assert.False(published);
        Assert.Equal(3, remainingLinks);
        Assert.Equal(0, journalRows);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_StaleEventTable_NeverAdoptsOrDropsForeignRole(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await InstallAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            "CREATE TEMPORARY TABLE doka_graph_changes AS SELECT 42 AS previous_owner",
            cancellationToken);

        var result = new Result();
        long captures = -1;

        // Act
        var failure = await Record.ExceptionAsync(async () => await Capture(host)
            .ExecuteAsync(
                async (_, writeCancellationToken) => captures = await CapturesAsync(host, writeCancellationToken),
                result.ReadAsync,
                cancellationToken));

        var prior = await host
            .Database
            .SqlQueryRaw<int>("SELECT previous_owner AS Value FROM doka_graph_changes")
            .SingleAsync(cancellationToken);

        await host.Database.ExecuteSqlRawAsync("DROP TEMPORARY TABLE doka_graph_changes", CancellationToken.None);

        // Assert
        Assert.Equal(42, prior);

        // WHY: Engines exposing the stale role in the catalog can reject admission before CREATE.
        // A collision during CREATE must instead stop the group before the callback.
        Assert.Equal(
            failure is null
                ? 0
                : -1,
            captures);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_CanceledAfterFirstEvent_RemovesWorkspaceAndRevertsWrite(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var source = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await InstallAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var result = new Result();

        // Act
        var failure = await Record.ExceptionAsync(async () => await Capture(host)
            .ExecuteAsync(
                async (_, writeCancellationToken) =>
                {
                    await host
                        .Set<Link>()
                        .Where(link => link.Source == "B")
                        .ExecuteDeleteAsync(writeCancellationToken);

                    await source.CancelAsync();
                    writeCancellationToken.ThrowIfCancellationRequested();
                },
                result.ReadAsync,
                source.Token));

        var declaration = await ReadDefinitionAsync(host, cancellationToken);
        var remainingLinks = await host
            .Set<Link>()
            .CountAsync(cancellationToken);

        var journalRows = await JournalRowsAsync(host, cancellationToken);

        // Assert
        Assert.IsAssignableFrom<OperationCanceledException>(failure);
        Assert.DoesNotContain("TEMPORARY", declaration, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(3, remainingLinks);
        Assert.Equal(0, journalRows);
    }

    private static async Task<string> ReadDefinitionAsync(
        NativeContext host,
        CancellationToken cancellationToken
    )
    {
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = "SHOW CREATE TABLE doka_graph_changes";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        return await reader.ReadAsync(cancellationToken)
            ? reader.GetString(1)
            : throw new InvalidOperationException("The private event table was not found.");
    }
}
