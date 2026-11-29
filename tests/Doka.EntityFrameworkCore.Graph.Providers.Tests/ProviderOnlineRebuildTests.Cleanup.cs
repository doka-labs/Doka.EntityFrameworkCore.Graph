namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderOnlineRebuildTests
{
    private static readonly string[] s_expectedProviderOnlineRebuildCleanup1 =
        ["ActiveGeneration", "OnlinePhase", "OnlineRevision"];

    /// <summary>Creates independently interrupted bounded cleanup cases on every selected provider.</summary>
    public static TheoryData<string, string> CleanupInterruptions
    {
        get
        {
            var cases = new TheoryData<string, string>();

            var targets = ProviderTarget.Selected();

            // WHY: Keep the selected IReadOnlyList indexed while expanding its targets into theory cases in selection
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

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
    public async Task RebuildOnlineAsync_CompactCleanup_WithdrawsOnlyAffectedRetiredDependenciesBeforeActiveNodeDetach(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken, compact: true);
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
                async (phase, callbackCancellationToken) =>
                {
                    await using (var host = CleanupContext(database, true))
                    await using (var transaction = await host.Database.BeginTransactionAsync(
                        phase.RequiredIsolation,
                        callbackCancellationToken))
                    {
                        await phase.ExecuteAsync(Scope(host), callbackCancellationToken);
                        await transaction.CommitAsync(callbackCancellationToken);
                    }

                    if (phase.Kind is GraphRebuildPhaseKind.Cleanup
                        && !changed)
                    {
                        changed = true;
                        await using var writer = CleanupContext(database, true);
                        await writer.Database.OpenConnectionAsync(callbackCancellationToken);
                        var node = await RetiredCompactEndpointAsync(writer, callbackCancellationToken);
                        await using var transaction = await writer.Database.BeginTransactionAsync(
                            ProviderTarget.MutationIsolation,
                            callbackCancellationToken);

                        detached = (await Scope(writer)
                            .Mutations()
                            .Node(node)
                            .DetachAsync(callbackCancellationToken)).Outcome;

                        validDuringCleanup = (await Scope(writer)
                            .Maintenance()
                            .ValidateAsync(callbackCancellationToken)).IsValid;

                        await transaction.CommitAsync(callbackCancellationToken);
                        incompleteRetired =
                            (await CleanupStateAsync(database, callbackCancellationToken, compact: true)).RetiredRows
                            > 0;
                    }
                },
                cancellationToken);

        var final = await CleanupStateAsync(database, cancellationToken, compact: true);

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
    public async Task RebuildOnlineAsync_CleanupBatchesBoundPhysicalDeletesAnd_KeepActiveWritersComplete(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var caller = Context(database);
        var batches = new List<(CleanupState Before, CleanupState After)>();
        var validDuringCleanup = false;
        var readDuringCleanup = false;
        var hostSaved = 0;

        // Act
        await Scope(caller)
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, callbackCancellationToken) =>
                {
                    if (phase.Kind is not GraphRebuildPhaseKind.Cleanup)
                    {
                        await ExecuteAsync(database, phase, callbackCancellationToken);

                        return;
                    }

                    var before = await CleanupStateAsync(database, callbackCancellationToken);
                    await ExecuteAsync(database, phase, callbackCancellationToken);
                    var after = await CleanupStateAsync(database, callbackCancellationToken);
                    batches.Add((before, after));

                    if (batches.Count == 1)
                    {
                        await using var writer = Context(database);
                        await using var transaction = await writer.Database.BeginTransactionAsync(
                            ProviderTarget.MutationIsolation,
                            callbackCancellationToken);

                        await Scope(writer)
                            .Mutations()
                            .Edge(20L)
                            .RemoveAsync(callbackCancellationToken);

                        await Scope(writer)
                            .Mutations()
                            .AddNamedEdgeAsync(500L, new EdgeInput<long>(1, 80), callbackCancellationToken);

                        var changed = await writer.Edges.SingleAsync(row => row.Id == 30, callbackCancellationToken);
                        changed.Target = 75;
                        hostSaved = await writer.SaveGraphHostChangesAsync(
                            writer.SaveChangesAsync,
                            callbackCancellationToken);

                        validDuringCleanup = (await Scope(writer)
                            .Maintenance()
                            .ValidateAsync(callbackCancellationToken)).IsValid;

                        readDuringCleanup = await Scope(writer)
                            .CanReachAsync(1, 80, callbackCancellationToken);

                        await transaction.CommitAsync(callbackCancellationToken);
                    }
                },
                cancellationToken);

        var final = await CleanupStateAsync(database, cancellationToken);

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
    public async Task RebuildOnlineAsync_InterruptedCleanupResumesFromCommittedRowsAnd_RequiresEachBatchCommit(
        string target,
        string scenario
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var forward = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await using var database = await CreateAsync(target, cancellationToken);
        await using var caller = Context(database);
        var lost = new InvalidOperationException("A committed cleanup response was lost.");
        var cleanupCount = 0;
        CleanupState? committed = null;
        var recoveryCount = 0;

        // Act
        var failure = await Record.ExceptionAsync(() => Scope(caller)
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, callbackCancellationToken) =>
                {
                    if (phase.Kind is GraphRebuildPhaseKind.Cleanup
                        && ++cleanupCount == 2
                        && scenario == "rollback")
                    {
                        // WHY: RebuildOnlineAsync joins its phase callbacks, including recovery, before this outer
                        // resource is disposed.
                        // ReSharper disable once AccessToDisposedClosure
                        await using var host = Context(database);
                        await using var transaction = await host.Database.BeginTransactionAsync(
                            phase.RequiredIsolation,
                            callbackCancellationToken);

                        await phase.ExecuteAsync(Scope(host), callbackCancellationToken);
                        await transaction.RollbackAsync(callbackCancellationToken);

                        return;
                    }

                    // WHY: RebuildOnlineAsync joins its phase callbacks, including recovery, before this outer resource
                    // is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    await ExecuteAsync(database, phase, callbackCancellationToken);

                    if (phase.Kind is GraphRebuildPhaseKind.Cleanup)
                    {
                        // WHY: RebuildOnlineAsync joins its phase callbacks, including recovery, before this outer
                        // resource is disposed.
                        // ReSharper disable once AccessToDisposedClosure
                        committed = await CleanupStateAsync(database, callbackCancellationToken);

                        if (scenario == "cancel")
                        {
                            // WHY: RebuildOnlineAsync joins its phase callbacks, including recovery, before this outer
                            // resource is disposed.
                            // ReSharper disable once AccessToDisposedClosure
                            // WHY: Inject cancellation inline at this controlled callback phase before the boundary
                            // or pending read resumes.
                            // ReSharper disable once MethodHasAsyncOverload
                            forward.Cancel();
                        }

                        if (scenario == "lost-response")
                        {
                            throw lost;
                        }
                    }
                },
                forward.Token));

        var interrupted = await CleanupStateAsync(database, cancellationToken);
        var pending = await Scope(caller)
            .Maintenance()
            .InspectOnlineRebuildAsync(cancellationToken);

        var recovered = await Scope(caller)
            .Maintenance()
            .RecoverOnlineRebuildAsync(
                async (phase, callbackCancellationToken) =>
                {
                    recoveryCount++;
                    await ExecuteAsync(database, phase, callbackCancellationToken);
                },
                cancellationToken);

        var final = await CleanupStateAsync(database, cancellationToken);
        await using var read =
            await caller.Database.BeginTransactionAsync(ProviderTarget.MutationIsolation, cancellationToken);

        var valid = (await Scope(caller)
            .Maintenance()
            .ValidateAsync(cancellationToken)).IsValid;

        // Assert
        Assert.NotNull(failure);

        if (scenario == "lost-response")
        {
            Assert.Same(lost, failure);
        }
        else if (scenario == "cancel")
        {
            Assert.IsType<OperationCanceledException>(failure, exactMatch: false);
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
        CancellationToken cancellationToken,
        bool compact = false
    )
    {
        await using var host = CleanupContext(database, compact);
        await host.Database.OpenConnectionAsync(cancellationToken);
        var sql = host.GetService<ISqlGenerationHelper>();
        var tables = CleanupTables(host);
        var scope = tables.Single(table => table.Name == "OnlineAdjacencyScope");
        var scopeName = sql.DelimitIdentifier(scope.Name, scope.Schema);
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = $$"""
            SELECT {{
                string.Join(
                    ",",
                    s_expectedProviderOnlineRebuildCleanup1
                        .Select(sql.DelimitIdentifier))
            }}
            FROM {{scopeName}}
            """;

        ulong active;
        byte phase;
        ulong revision;

        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken))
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

            command.CommandText = $$"""
                SELECT COUNT(*)
                FROM {{sql.DelimitIdentifier(table.Name, table.Schema)}}
                WHERE {{sql.DelimitIdentifier("Generation")}} <> (SELECT {{sql.DelimitIdentifier("ActiveGeneration")}}
                FROM {{scopeName}})
                """;

            rows += Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
        }

        return new CleanupState(active, phase, revision, rows);
    }

    /// <summary>Selects an actual remaining retired dependency rather than assuming allocator order.</summary>
    private static async Task<long> RetiredCompactEndpointAsync(
        OnlineContext host,
        CancellationToken cancellationToken
    )
    {
        var sql = host.GetService<ISqlGenerationHelper>();
        var tables = CleanupTables(host);
        var map = tables.Single(table => table.Name == "OnlineAdjacencyCompactNode");
        var arc = tables.Single(table => table.Name == "OnlineAdjacencyMultiArc");
        var scope = tables.Single(table => table.Name == "OnlineAdjacencyScope");

        string Map(
            string column
        ) => $$"""m.{{sql.DelimitIdentifier(column)}}""";

        string Arc(
            string column
        ) => $$"""a.{{sql.DelimitIdentifier(column)}}""";

        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = $$"""
            SELECT MIN({{Map("N0")}})
            FROM {{sql.DelimitIdentifier(map.Name, map.Schema)}} m
            INNER JOIN {{sql.DelimitIdentifier(arc.Name, arc.Schema)}} a
            ON {{Map("Generation")}} = {{Arc("Generation")}}
            AND ({{Map("Node")}} = {{Arc("FromNode")}} OR {{Map("Node")}} = {{Arc("ToNode")}})
            WHERE {{Map("Generation")}} <> (SELECT {{sql.DelimitIdentifier("ActiveGeneration")}}
            FROM {{sql.DelimitIdentifier(scope.Name, scope.Schema)}})
            """;

        var actual = await command.ExecuteScalarAsync(cancellationToken);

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

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    /// <summary>Rejects a fixture that did not install both intended private map relationships.</summary>
    private static void RequireCompactCleanupTables(
        OnlineContext host
    )
    {
        var tables = CleanupTables(host);

        if (tables.All(table => table.Name != "OnlineAdjacencyCompactNode")
            || tables.All(table => table.Name != "OnlineAdjacencyCompactOriginal"))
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
