namespace Doka.EntityFrameworkCore.Graph.Migrations.Tests;

/// <summary>Shared physical evidence for ordinary EF and guarded journal migrations.</summary>
public static class JournalMigrationEvidence
{
    /// <summary>Checks enrollment on the actual transaction rather than accepting a fallback delta.</summary>
    public static async Task<long> CaptureCountAsync(
        GraphMigrationDatabase database,
        GraphMigrationChain chain,
        CancellationToken cancellationToken
    )
    {
        await using var context = database.CreateContext(chain.Stage, chain.Assembly);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var writer = context
            .Graph<JournalMigrationAccess>()
            .InGraph(1L)
            .Structural()
            .Mutations();

        var delta = writer
            .ReachabilityDelta()
            .Structural()
            .IncludingCyclicSelfPairs();

        long captures = 0;

        // WHY: A correct delta alone cannot distinguish the complete fallback from journal admission.
        // ExecuteAsync awaits the callback before the transaction and context leave this scope.
        await writer
            .WithReachabilityDelta(delta)
            .WithDirectChanges()
            .ExecuteAsync(
                async (_, innerCancellationToken) =>
                {
                    // ReSharper disable once AccessToDisposedClosure
                    captures = await context
                        .Database
                        .SqlQueryRaw<long>(
                            """
                            SELECT COUNT(*) AS Value FROM doka_graph_capture
                            WHERE owner_id = CONNECTION_ID() AND inventory = 1
                            """)
                        .SingleAsync(innerCancellationToken);
                },
                static (_, _) => Task.CompletedTask,
                cancellationToken);

        await transaction.RollbackAsync(cancellationToken);

        return captures;
    }

    /// <summary>Counts the two journal tables and nine triggers in the isolated database.</summary>
    public static async Task<long> JournalObjectCountAsync(
        GraphMigrationDatabase database,
        CancellationToken cancellationToken
    )
    {
        await using var context = database.CreateContext(GraphMigrationStage.JournalHost);

        return await context
            .Database
            .SqlQueryRaw<long>(
                """
                SELECT (SELECT COUNT(*) FROM information_schema.TRIGGERS
                    WHERE TRIGGER_SCHEMA = DATABASE() AND TRIGGER_NAME LIKE 'doka_graph_%')
                    + (SELECT COUNT(*) FROM information_schema.TABLES
                    WHERE TABLE_SCHEMA = DATABASE()
                        AND TABLE_NAME IN ('doka_graph_capture', 'doka_graph_changes')) AS Value
                """)
            .SingleAsync(cancellationToken);
    }
}
