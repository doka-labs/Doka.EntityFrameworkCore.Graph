namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphOnlineRebuildTests
{
    /// <summary>Uses real compact-node and compact-original maps with both public key forms.</summary>
    public static TheoryData<string, bool> LifecycleCases
    {
        get
        {
            var cases = new TheoryData<string, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                cases.Add(targets[index].Alias, false);
                cases.Add(targets[index].Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Checks atomic ownership retirement before another online or ordinary target allocation.</summary>
    [Theory]
    [MemberData(nameof(LifecycleCases))]
    public async Task LifecycleAsync_RepeatedOnlineAndOrdinary_RebuildsRetireTerminalOwnershipAndPreserveLiveChanges(
        string target,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "both", named, false, cancellationToken);

        // Act
        var result = named
            ? await LifecycleAsync(database, NamedScope, true, cancellationToken)
            : await LifecycleAsync(database, SimpleScope, false, cancellationToken);

        _output.WriteLine(
            "ONLINE_REBUILD_LIFECYCLE "
            + JsonSerializer.Serialize(
                new
                {
                    Target = target,
                    Server = database.ServerFacts.Version,
                    Named = named,
                    Result = result,
                }));

        // Assert
        Assert.Equal(5, result.Headers.Length);
        Assert.Equal(2, result.CompactMapRoles);
        Assert.All(result.Valid, Assert.True);
        Assert.True(result.Headers[0].Active > 0);

        for (var index = 1; index < result.Headers.Length; index++)
        {
            Assert.True(result.Headers[index].Active > result.Headers[index - 1].Active);
        }

        Assert.All(result.Headers, header => Assert.Null(header.Target));
        Assert.Null(result.Headers[0].OnlineGeneration);
        Assert.Null(result.Headers[0].Revision);
        Assert.All(
            new[] { result.Headers[1], result.Headers[2], result.Headers[4] },
            header =>
            {
                Assert.True(header.HasToken);
                Assert.Equal(header.Active, header.OnlineGeneration);
                Assert.NotNull(header.PreviousGeneration);
                Assert.NotNull(header.Revision);
                Assert.Equal((byte)GraphOnlineRebuildStage.Cleaned, header.Phase);
            });

        var ordinary = result.Headers[3];
        Assert.False(ordinary.HasToken);
        Assert.Null(ordinary.OnlineGeneration);
        Assert.Null(ordinary.PreviousGeneration);
        Assert.Null(ordinary.Revision);
        Assert.Null(ordinary.Phase);
        Assert.Equal(GraphRemoveOutcome.Removed, result.Removed);
        Assert.Equal(2, result.HostSaved);
        Assert.False(result.OldPairReachable);
        Assert.True(result.NewPairReachable);
        Assert.Equal(1, result.NewPathHops);
        Assert.True(result.ReadDuringFinalCapture);
        Assert.Equal("lonely", result.ChangedTarget);
        Assert.True(result.FinalIsolatePresent);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static async Task<LifecycleResult> LifecycleAsync<TEdgeKey>(
        NativeDatabase database,
        Func<NativeContext, long, GraphScope<long, string, TEdgeKey>> scope,
        bool named,
        CancellationToken cancellationToken
    )
        where TEdgeKey : notnull
    {
        await using var caller = database.CreateContext();
        await caller.Database.OpenConnectionAsync(cancellationToken);
        var mapRoles = scope(caller, 7L)
            .Maintenance()
            .Binding
            .Descriptor
            .Adjacency!.Tables
            .Count(table => table.Role is GraphAdjacencyTableRole.CompactNode
                or GraphAdjacencyTableRole.CompactOriginal);

        var headers = new List<OnlineHeader> { await ReadOnlineHeaderAsync(caller, cancellationToken) };
        var valid = new List<bool> { await ValidateLifecycleAsync(database, scope, cancellationToken) };

        await scope(caller, 7L)
            .Maintenance()
            .RebuildOnlineAsync(
                (phase, callbackCancellationToken) => ExecuteAsync(database, scope, phase, callbackCancellationToken),
                cancellationToken);

        headers.Add(await ReadOnlineHeaderAsync(caller, cancellationToken));
        valid.Add(await ValidateLifecycleAsync(database, scope, cancellationToken));
        GraphRemoveOutcome removed;

        await using (var writer = database.CreateContext())
        await using (var transaction = await writer.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken))
        {
            removed = named
                ? (await NamedScope(writer, 7L)
                    .Mutations()
                    .Edge(s_removedOriginal)
                    .RemoveAsync(cancellationToken)).Outcome
                : (await SimpleScope(writer, 7L)
                    .Mutations()
                    .Edge("first", "second", EdgeKind.Directed)
                    .RemoveAsync(cancellationToken)).Outcome;

            await transaction.CommitAsync(cancellationToken);
        }

        await scope(caller, 7L)
            .Maintenance()
            .RebuildOnlineAsync(
                (phase, callbackCancellationToken) => ExecuteAsync(database, scope, phase, callbackCancellationToken),
                cancellationToken);

        headers.Add(await ReadOnlineHeaderAsync(caller, cancellationToken));
        valid.Add(await ValidateLifecycleAsync(database, scope, cancellationToken));
        int saved;

        await using (var writer = database.CreateContext())
        await using (var transaction = await writer.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken))
        {
            var changed = await writer
                .Set<MaintenanceFixture.Original>()
                .SingleAsync(row => row.StorageId == s_changedOriginal, cancellationToken);

            changed.To = "lonely";
            writer.Add(
                new MaintenanceFixture.Original
                {
                    StorageId = s_addedOriginal,
                    GraphId = 7,
                    From = "first",
                    To = "isolate",
                    Kind = "D",
                    Enabled = true,
                });

            saved = await writer.SaveGraphHostChangesAsync(writer.SaveChangesAsync, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        await using (var host = database.CreateContext())
        await using (var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken))
        {
            await scope(host, 7L)
                .Maintenance()
                .RebuildAsync(cancellationToken);

            await transaction.CommitAsync(cancellationToken);
        }

        headers.Add(await ReadOnlineHeaderAsync(caller, cancellationToken));
        valid.Add(await ValidateLifecycleAsync(database, scope, cancellationToken));
        var liveRead = false;
        var finalNode = new Guid("ffffffff-ffff-ffff-ffff-ffffffffffff");
        await scope(caller, 7L)
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, callbackCancellationToken) =>
                {
                    await ExecuteAsync(database, scope, phase, callbackCancellationToken);

                    if (phase.Kind is GraphRebuildPhaseKind.PrepareCapture)
                    {
                        await using var writer = database.CreateContext();
                        await using var transaction = await writer.Database.BeginTransactionAsync(
                            IsolationLevel.RepeatableRead,
                            callbackCancellationToken);

                        writer.Add(
                            new MaintenanceFixture.Node
                            {
                                StorageId = finalNode,
                                GraphId = 7,
                                Id = "after-rebuild",
                                Enabled = true,
                                Payload = "ok",
                            });

                        await writer.SaveGraphHostChangesAsync(writer.SaveChangesAsync, callbackCancellationToken);
                        await transaction.CommitAsync(callbackCancellationToken);
                        liveRead = await ReadPairAsync(database, scope, "first", "isolate", callbackCancellationToken);
                    }
                },
                cancellationToken);

        headers.Add(await ReadOnlineHeaderAsync(caller, cancellationToken));
        valid.Add(await ValidateLifecycleAsync(database, scope, cancellationToken));
        await using var inspection = database.CreateContext();
        await using var read =
            await inspection.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var final = scope(inspection, 7L);
        var oldPair = await final.CanReachAsync("first", "second", cancellationToken);
        var newPair = await final.CanReachAsync("first", "isolate", cancellationToken);
        var path = await final
            .PathsBetween("first", "isolate")
            .ShortestAsync(cancellationToken);

        var finalNodePresent = await final.ContainsNodeAsync("after-rebuild", cancellationToken);
        var changedTarget = await inspection
            .Set<MaintenanceFixture.Original>()
            .AsNoTracking()
            .Where(row => row.StorageId == s_changedOriginal)
            .Select(row => row.To)
            .SingleAsync(cancellationToken);

        return new LifecycleResult(

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            headers.ToArray(),

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            valid.ToArray(),
            removed,
            saved,
            oldPair,
            newPair,
            path.Path?.Count,
            liveRead,
            changedTarget,
            finalNodePresent,
            mapRoles);
    }

    private static async Task<bool> ValidateLifecycleAsync<TEdgeKey>(
        NativeDatabase database,
        Func<NativeContext, long, GraphScope<long, string, TEdgeKey>> scope,
        CancellationToken cancellationToken
    )
        where TEdgeKey : notnull
    {
        await using var host = database.CreateContext();
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var report = await scope(host, 7L)
            .Maintenance()
            .ValidateAsync(cancellationToken);

        return report.IsValid;
    }

    private static async Task<OnlineHeader> ReadOnlineHeaderAsync(
        NativeContext host,
        CancellationToken cancellationToken
    )
    {
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = """
        SELECT
        `ActiveGeneration`,`TargetGeneration`,`OnlineToken`,`OnlineGeneration`,`OnlinePreviousGeneration`,
        `OnlinePhase`,`OnlineRevision`
        FROM `Maint_Scope`
        WHERE `S0` = 7
        """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new InvalidOperationException("The qualified lifecycle scope must retain its current header.");
        }

        return new OnlineHeader(
            Convert.ToUInt64(reader.GetValue(0), CultureInfo.InvariantCulture),
            reader.IsDBNull(1)
                ? null
                : Convert.ToUInt64(reader.GetValue(1), CultureInfo.InvariantCulture),
            !reader.IsDBNull(2),
            reader.IsDBNull(3)
                ? null
                : Convert.ToUInt64(reader.GetValue(3), CultureInfo.InvariantCulture),
            reader.IsDBNull(4)
                ? null
                : Convert.ToUInt64(reader.GetValue(4), CultureInfo.InvariantCulture),
            reader.IsDBNull(5)
                ? null
                : Convert.ToByte(reader.GetValue(5), CultureInfo.InvariantCulture),
            reader.IsDBNull(6)
                ? null
                : Convert.ToUInt64(reader.GetValue(6), CultureInfo.InvariantCulture));
    }

    private sealed record OnlineHeader(
        ulong Active,
        ulong? Target,
        bool HasToken,
        ulong? OnlineGeneration,
        ulong? PreviousGeneration,
        byte? Phase,
        ulong? Revision
    );

    private sealed record LifecycleResult(
        OnlineHeader[] Headers,
        bool[] Valid,
        GraphRemoveOutcome Removed,
        int HostSaved,
        bool OldPairReachable,
        bool NewPairReachable,
        int? NewPathHops,
        bool ReadDuringFinalCapture,
        string ChangedTarget,
        bool FinalIsolatePresent,
        int CompactMapRoles
    );
}
