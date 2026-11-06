namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderOnlineRebuildTests
{
    private static readonly string[] s_expectedProviderOnlineRebuildCleanup1 =
        new[] { "ActiveGeneration", "OnlinePhase", "OnlineRevision" };

    /// <summary>Creates independently interrupted bounded cleanup cases on every selected provider.</summary>
    public static TheoryData<string, string> CleanupInterruptions
    {
        get
        {
            var cases = new TheoryData<string, string>();

            foreach (var target in ProviderTarget.Selected())
            {
                cases.Add(target.Alias, "rollback");
                cases.Add(target.Alias, "cancel");
                cases.Add(target.Alias, "lost-response");
            }

            return cases;
        }
    }

    /// <summary>Retired compact witnesses cannot restrict active original or node retirement between batches.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task CompactCleanupWithdrawsOnlyAffectedRetiredDependenciesBeforeActiveNodeDetach(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, token, compact: true);
        await using var caller = CleanupContext(database, true);
        RequireCompactCleanupTables(caller);
        var changed = false;
        var detached = GraphRemoveOutcome.AlreadyAbsent;
        var validDuringCleanup = false;
        var incompleteRetired = false;

        // Act
        await Scope(caller)
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, cancellation) =>
                {
                    await using (var host = CleanupContext(database, true))
                    await using (var transaction = await host.Database.BeginTransactionAsync(
                        phase.RequiredIsolation,
                        cancellation))
                    {
                        await phase.ExecuteAsync(Scope(host), cancellation);
                        await transaction.CommitAsync(cancellation);
                    }

                    if (phase.Kind is GraphRebuildPhaseKind.Cleanup
                        && !changed)
                    {
                        changed = true;
                        await using var writer = CleanupContext(database, true);
                        await writer.Database.OpenConnectionAsync(cancellation);
                        var node = await RetiredCompactEndpointAsync(writer, cancellation);
                        await using var transaction = await writer.Database.BeginTransactionAsync(
                            ProviderTarget.MutationIsolation,
                            cancellation);

                        detached = (await Scope(writer)
                            .Mutations()
                            .Node(node)
                            .DetachAsync(cancellation)).Outcome;

                        validDuringCleanup = (await Scope(writer)
                            .Maintenance()
                            .ValidateAsync(cancellation)).IsValid;

                        await transaction.CommitAsync(cancellation);
                        incompleteRetired = (await CleanupStateAsync(database, cancellation, compact: true)).RetiredRows
                            > 0;
                    }
                },
                token);

        var final = await CleanupStateAsync(database, token, compact: true);

        // Assert
        Assert.True(changed);
        Assert.Equal(GraphRemoveOutcome.Removed, detached);
        Assert.True(validDuringCleanup);
        Assert.True(incompleteRetired);
        Assert.Equal((byte)4, final.Phase);
        Assert.Equal(0L, final.RetiredRows);
    }

    /// <summary>Bounds physical retirement while active Graph and Host writers continue between commits.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task CleanupBatchesBoundPhysicalDeletesAndKeepActiveWritersComplete(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, token);
        await using var caller = Context(database);
        var batches = new List<(CleanupState Before, CleanupState After)>();
        var validDuringCleanup = false;
        var readDuringCleanup = false;
        var hostSaved = 0;

        // Act
        await Scope(caller)
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, cancellation) =>
                {
                    if (phase.Kind is not GraphRebuildPhaseKind.Cleanup)
                    {
                        await ExecuteAsync(database, phase, cancellation);

                        return;
                    }

                    var before = await CleanupStateAsync(database, cancellation);
                    await ExecuteAsync(database, phase, cancellation);
                    var after = await CleanupStateAsync(database, cancellation);
                    batches.Add((before, after));

                    if (batches.Count == 1)
                    {
                        await using var writer = Context(database);
                        await using var transaction = await writer.Database.BeginTransactionAsync(
                            ProviderTarget.MutationIsolation,
                            cancellation);

                        await Scope(writer)
                            .Mutations()
                            .Edge(20L)
                            .RemoveAsync(cancellation);

                        await Scope(writer)
                            .Mutations()
                            .AddNamedEdgeAsync(500L, new EdgeInput<long>(1, 80), cancellation);

                        var changed = await writer.Edges.SingleAsync(row => row.Id == 30, cancellation);
                        changed.Target = 75;
                        hostSaved = await writer.SaveGraphHostChangesAsync(writer.SaveChangesAsync, cancellation);
                        validDuringCleanup = (await Scope(writer)
                            .Maintenance()
                            .ValidateAsync(cancellation)).IsValid;

                        readDuringCleanup = await Scope(writer)
                            .CanReachAsync(1, 80, cancellation);

                        await transaction.CommitAsync(cancellation);
                    }
                },
                token);

        var final = await CleanupStateAsync(database, token);

        // Assert
        Assert.True(batches.Count >= 3);
        Assert.All(
            batches,
            batch =>
            {
                Assert.InRange(batch.Before.RetiredRows - batch.After.RetiredRows, 0, 64);
                Assert.Equal(batch.Before.Revision + 1, batch.After.Revision);
                Assert.Equal(batch.Before.Active, batch.After.Active);
            });

        Assert.All(batches.Take(batches.Count - 1), batch => Assert.Equal((byte)6, batch.After.Phase));
        Assert.Equal((byte)4, final.Phase);
        Assert.Equal(0L, final.RetiredRows);
        Assert.True(validDuringCleanup);
        Assert.True(readDuringCleanup);
        Assert.Equal(1, hostSaved);
    }

    /// <summary>Committed partial progress survives cancellation, lost replies and a rolled-back next batch.</summary>
    [Theory]
    [MemberData(nameof(CleanupInterruptions))]
    public async Task InterruptedCleanupResumesFromCommittedRowsAndRequiresEachBatchCommit(
        string target,
        string scenario
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        using var forward = CancellationTokenSource.CreateLinkedTokenSource(token);
        await using var database = await CreateAsync(target, token);
        await using var caller = Context(database);
        var lost = new InvalidOperationException("A committed cleanup response was lost.");
        var cleanupCount = 0;
        CleanupState? committed = null;
        var recoveryCount = 0;

        // Act
        var failure = await Record.ExceptionAsync(() => Scope(caller)
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, cancellation) =>
                {
                    if (phase.Kind is GraphRebuildPhaseKind.Cleanup
                        && ++cleanupCount == 2
                        && scenario == "rollback")
                    {
                        await using var host = Context(database);
                        await using var transaction = await host.Database.BeginTransactionAsync(
                            phase.RequiredIsolation,
                            cancellation);

                        await phase.ExecuteAsync(Scope(host), cancellation);
                        await transaction.RollbackAsync(cancellation);

                        return;
                    }

                    await ExecuteAsync(database, phase, cancellation);

                    if (phase.Kind is GraphRebuildPhaseKind.Cleanup)
                    {
                        committed = await CleanupStateAsync(database, cancellation);

                        if (scenario == "cancel")
                        {
                            forward.Cancel();
                        }

                        if (scenario == "lost-response")
                        {
                            throw lost;
                        }
                    }
                },
                forward.Token));

        var interrupted = await CleanupStateAsync(database, token);
        var pending = await Scope(caller)
            .Maintenance()
            .InspectOnlineRebuildAsync(token);

        var recovered = await Scope(caller)
            .Maintenance()
            .RecoverOnlineRebuildAsync(
                async (phase, cancellation) =>
                {
                    recoveryCount++;
                    await ExecuteAsync(database, phase, cancellation);
                },
                token);

        var final = await CleanupStateAsync(database, token);
        await using var read = await caller.Database.BeginTransactionAsync(ProviderTarget.MutationIsolation, token);
        var valid = (await Scope(caller)
            .Maintenance()
            .ValidateAsync(token)).IsValid;

        // Assert
        Assert.NotNull(failure);

        if (scenario == "lost-response")
        {
            Assert.Same(lost, failure);
        }
        else if (scenario == "cancel")
        {
            Assert.IsAssignableFrom<OperationCanceledException>(failure);
        }
        else
        {
            Assert.IsType<InvalidOperationException>(failure);
            Assert.Equal(2, cleanupCount);
        }

        Assert.NotNull(committed);
        Assert.Equal(committed, interrupted);
        Assert.Equal((byte)6, interrupted.Phase);
        Assert.True(interrupted.RetiredRows > 0);
        Assert.Equal(GraphRebuildActivationState.ReplacementActive, pending.Activation);
        Assert.Equal(GraphRecoveryRequirement.Required, pending.Recovery);
        Assert.Equal(GraphRebuildPhaseKind.Cleanup, pending.RequiredPhase);
        Assert.True(recoveryCount >= 2);
        Assert.Equal(GraphRecoveryRequirement.NotRequired, recovered.Recovery);
        Assert.Equal((byte)4, final.Phase);
        Assert.Equal(0L, final.RetiredRows);
        Assert.True(valid);
    }

    private static async Task<CleanupState> CleanupStateAsync(
        ProviderDatabase database,
        CancellationToken token,
        bool compact = false
    )
    {
        await using var host = CleanupContext(database, compact);
        await host.Database.OpenConnectionAsync(token);
        var sql = host.GetService<ISqlGenerationHelper>();
        var tables = CleanupTables(host);
        var scope = tables.Single(table => table.Name == "OnlineAdjacencyScope");
        var scopeName = sql.DelimitIdentifier(scope.Name, scope.Schema);
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = "SELECT "
            + string.Join(
                ",",
                s_expectedProviderOnlineRebuildCleanup1
                    .Select(sql.DelimitIdentifier))
            + " FROM "
            + scopeName;

        ulong active;
        byte phase;
        ulong revision;

        await using (var reader = await command.ExecuteReaderAsync(token))
        {
            if (!await reader.ReadAsync(token))
            {
                throw new InvalidOperationException("The seeded cleanup scope must have one durable owner.");
            }

            active = Convert.ToUInt64(reader.GetValue(0), CultureInfo.InvariantCulture);
            phase = Convert.ToByte(reader.GetValue(1), CultureInfo.InvariantCulture);
            revision = Convert.ToUInt64(reader.GetValue(2), CultureInfo.InvariantCulture);
        }

        long rows = 0;

        foreach (var table in tables)
        {
            if (ReferenceEquals(table, scope))
            {
                continue;
            }

            command.CommandText = "SELECT COUNT(*) FROM "
                + sql.DelimitIdentifier(table.Name, table.Schema)
                + " WHERE "
                + sql.DelimitIdentifier("Generation")
                + " <> (SELECT "
                + sql.DelimitIdentifier("ActiveGeneration")
                + " FROM "
                + scopeName
                + ")";

            rows += Convert.ToInt64(await command.ExecuteScalarAsync(token), CultureInfo.InvariantCulture);
        }

        return new CleanupState(active, phase, revision, rows);
    }

    /// <summary>Selects an actual remaining retired dependency rather than assuming allocator order.</summary>
    private static async Task<long> RetiredCompactEndpointAsync(
        OnlineContext host,
        CancellationToken token
    )
    {
        var sql = host.GetService<ISqlGenerationHelper>();
        var tables = CleanupTables(host);
        var map = tables.Single(table => table.Name == "OnlineAdjacencyCompactNode");
        var arc = tables.Single(table => table.Name == "OnlineAdjacencyMultiArc");
        var scope = tables.Single(table => table.Name == "OnlineAdjacencyScope");

        string Map(
            string column
        ) => "m." + sql.DelimitIdentifier(column);

        string Arc(
            string column
        ) => "a." + sql.DelimitIdentifier(column);

        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = "SELECT MIN("
            + Map("N0")
            + ") FROM "
            + sql.DelimitIdentifier(map.Name, map.Schema)
            + " m INNER JOIN "
            + sql.DelimitIdentifier(arc.Name, arc.Schema)
            + " a ON "
            + Map("Generation")
            + " = "
            + Arc("Generation")
            + " AND ("
            + Map("Node")
            + " = "
            + Arc("FromNode")
            + " OR "
            + Map("Node")
            + " = "
            + Arc("ToNode")
            + ") WHERE "
            + Map("Generation")
            + " <> (SELECT "
            + sql.DelimitIdentifier("ActiveGeneration")
            + " FROM "
            + sql.DelimitIdentifier(scope.Name, scope.Schema)
            + ")";

        var actual = await command.ExecuteScalarAsync(token);

        if (actual is null or DBNull)
        {
            throw new InvalidOperationException("The bounded first batch must leave a real compact arc dependency.");
        }

        return Convert.ToInt64(actual, CultureInfo.InvariantCulture);
    }

    /// <summary>Uses actual physical EF tables belonging to this fixture's explicit adjacency prefix.</summary>
    private static ITable[] CleanupTables(
        OnlineContext host
    ) => host
        .Model
        .GetRelationalModel()
        .Tables
        .Where(table => table.Name.StartsWith("OnlineAdjacency", StringComparison.Ordinal))
        .ToArray();

    /// <summary>Rejects a fixture that did not install both intended private map relationships.</summary>
    private static void RequireCompactCleanupTables(
        OnlineContext host
    )
    {
        var tables = CleanupTables(host);

        if (!tables.Any(table => table.Name == "OnlineAdjacencyCompactNode")
            || !tables.Any(table => table.Name == "OnlineAdjacencyCompactOriginal"))
        {
            throw new InvalidOperationException("The compact cleanup fixture must install both actual EF map tables.");
        }
    }

    private sealed record CleanupState(
        ulong Active,
        byte Phase,
        ulong Revision,
        long RetiredRows
    );
}
