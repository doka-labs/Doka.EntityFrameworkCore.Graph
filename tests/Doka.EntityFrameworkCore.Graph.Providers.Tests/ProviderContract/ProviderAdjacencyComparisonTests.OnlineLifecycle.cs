using System.Text.Json;

namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderAdjacencyComparisonTests
{
    /// <summary>Repeats the actual compact-map publication lifecycle for simple and named originals.</summary>
    public static TheoryData<string, bool> OnlineLifecycleCases
    {
        get
        {
            var cases = new TheoryData<string, bool>();
            var targets = ProviderTarget.Selected();

            for (var index = 0; index < targets.Count; index++)
            {
                cases.Add(targets[index].Alias, false);
                cases.Add(targets[index].Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Checks native CHECK-compatible retirement before repeated online and ordinary allocation.</summary>
    [Theory]
    [MemberData(nameof(OnlineLifecycleCases))]
    public async Task RepeatedOnlineAndWritePausedRebuildsRetireOldOwnershipAndPreserveLiveWrites(
        string target,
        bool named
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token, initializeSchema: false);
        await using var setup = LifecycleContext(database, named);
        await setup.Database.EnsureCreatedAsync(token);
        await setup.Database.OpenConnectionAsync(token);
        await SeedAsync(setup, 16, token);

        if (named)
        {
            await InitializeLifecycleAsync(database, NamedLifecycleScope, true, token);
        }
        else
        {
            await InitializeLifecycleAsync(database, SimpleLifecycleScope, false, token);
        }

        // Act
        var result = named
            ? await LifecycleAsync(database, NamedLifecycleScope, true, token)
            : await LifecycleAsync(database, SimpleLifecycleScope, false, token);

        _output.WriteLine(
            "PROVIDER_ONLINE_REBUILD_LIFECYCLE "
            + JsonSerializer.Serialize(
                new
                {
                    Target = target,
                    Named = named,
                    Result = result,
                }));

        // Assert
        Assert.Equal(5, result.Headers.Length);
        Assert.Equal(2, result.CompactMapRoles);
        Assert.All(result.Valid, valid => Assert.True(valid));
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

                // WHY: Phase 4 is the installed terminal-cleanup tuple whose reuse caused the native CHECK failure.
                Assert.Equal((byte)4, header.Phase);
            });

        var ordinary = result.Headers[3];
        Assert.False(ordinary.HasToken);
        Assert.Null(ordinary.OnlineGeneration);
        Assert.Null(ordinary.PreviousGeneration);
        Assert.Null(ordinary.Revision);
        Assert.Null(ordinary.Phase);
        Assert.Equal(GraphRemoveOutcome.Removed, result.Removal);
        Assert.Equal(2, result.HostSaved);
        Assert.False(result.OldPairReachable);
        Assert.True(result.NewPairReachable);
        Assert.Equal(1, result.NewPathHops);
        Assert.Equal(GraphAddOutcome.Added, result.LiveNodeAdded);
        Assert.True(result.ReadDuringCapture);
        Assert.True(result.FinalNodePresent);
        Assert.Equal(NodeKey(16), result.ChangedTarget);
        Assert.False(result.RemovedOriginalPresent);
        Assert.True(result.HostOriginalPresent);
    }

    private static ComparisonContext LifecycleContext(
        ProviderDatabase database,
        bool named
    ) =>
        database.CreateContext<ComparisonContext>(options => new ComparisonContext(
            new DbContextOptionsBuilder<ComparisonContext>(options)
                .ReplaceService<IModelCacheKeyFactory, ComparisonModelKey>()
                .AddInterceptors(ComparisonProbe.Shared)
                .Options,
            named
                ? "online-both"
                : "online-both-simple"));

    private static GraphScope<long, string, string> NamedLifecycleScope(
        ComparisonContext host
    ) =>
        host
            .Graph<ComparisonGraph>()
            .InGraph(1L);

    private static GraphScope<long, string, SimpleEdgeKey<string>> SimpleLifecycleScope(
        ComparisonContext host
    ) =>
        host
            .Graph<ComparisonSimpleGraph>()
            .InGraph(1L);

    private static async Task InitializeLifecycleAsync<TEdgeKey>(
        ProviderDatabase database,
        Func<ComparisonContext, GraphScope<long, string, TEdgeKey>> scope,
        bool named,
        CancellationToken token
    )
        where TEdgeKey : notnull
    {
        await using var host = LifecycleContext(database, named);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            token);

        await scope(host)
            .Maintenance()
            .RebuildAsync(token);

        await transaction.CommitAsync(token);
    }

    private static async Task<LifecycleResult> LifecycleAsync<TEdgeKey>(
        ProviderDatabase database,
        Func<ComparisonContext, GraphScope<long, string, TEdgeKey>> scope,
        bool named,
        CancellationToken token
    )
        where TEdgeKey : notnull
    {
        await using var caller = LifecycleContext(database, named);
        await caller.Database.OpenConnectionAsync(token);
        var maps = caller
            .Model
            .GetEntityTypes()
            .Count(entity => entity.GetTableName()
                is "CompareAdjCompactNode" or "CompareAdjCompactOriginal");

        var headers = new List<LifecycleHeader> { await ReadLifecycleHeaderAsync(caller, token) };
        var valid = new List<bool> { await ValidateLifecycleAsync(database, scope, named, token) };
        await scope(caller)
            .Maintenance()
            .RebuildOnlineAsync(
                (phase, cancellation) => ExecuteLifecyclePhaseAsync(database, scope, phase, named, cancellation),
                token);

        headers.Add(await ReadLifecycleHeaderAsync(caller, token));
        valid.Add(await ValidateLifecycleAsync(database, scope, named, token));
        GraphRemoveOutcome removed;

        await using (var writer = LifecycleContext(database, named))
        await using (var transaction = await writer.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            token))
        {
            removed = named
                ? (await NamedLifecycleScope(writer)
                    .Mutations()
                    .Edge(OriginalKey(1))
                    .RemoveAsync(token)).Outcome
                : (await SimpleLifecycleScope(writer)
                    .Mutations()
                    .Edge(NodeKey(1), NodeKey(2))
                    .RemoveAsync(token)).Outcome;

            await transaction.CommitAsync(token);
        }

        await scope(caller)
            .Maintenance()
            .RebuildOnlineAsync(
                (phase, cancellation) => ExecuteLifecyclePhaseAsync(database, scope, phase, named, cancellation),
                token);

        headers.Add(await ReadLifecycleHeaderAsync(caller, token));
        valid.Add(await ValidateLifecycleAsync(database, scope, named, token));
        int saved;
        var hostKey = OriginalKey(100);

        await using (var writer = LifecycleContext(database, named))
        await using (var transaction = await writer.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            token))
        {
            var changed = await writer
                .Set<ComparisonOriginal>()
                .SingleAsync(row => row.Id == OriginalKey(2), token);

            changed.Target = NodeKey(16);
            writer.Add(
                new ComparisonOriginal
                {
                    Id = hostKey,
                    Source = NodeKey(1),
                    Target = NodeKey(16),
                });

            saved = await writer.SaveGraphHostChangesAsync(writer.SaveChangesAsync, token);
            await transaction.CommitAsync(token);
        }

        await InitializeLifecycleAsync(database, scope, named, token);
        headers.Add(await ReadLifecycleHeaderAsync(caller, token));
        valid.Add(await ValidateLifecycleAsync(database, scope, named, token));
        var nodeAdded = GraphAddOutcome.AlreadyPresent;
        var liveRead = false;
        await scope(caller)
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, cancellation) =>
                {
                    await ExecuteLifecyclePhaseAsync(database, scope, phase, named, cancellation);

                    if (phase.Kind is GraphRebuildPhaseKind.PrepareCapture)
                    {
                        await using var writer = LifecycleContext(database, named);
                        await using var transaction = await writer.Database.BeginTransactionAsync(
                            ProviderTarget.MutationIsolation,
                            cancellation);

                        nodeAdded = (await scope(writer)
                            .Mutations()
                            .AddNodeAsync(NodeKey(17), cancellation)).Outcome;

                        liveRead = await scope(writer)
                            .CanReachAsync(NodeKey(1), NodeKey(16), cancellation);

                        await transaction.CommitAsync(cancellation);
                    }
                },
                token);

        headers.Add(await ReadLifecycleHeaderAsync(caller, token));
        valid.Add(await ValidateLifecycleAsync(database, scope, named, token));
        await using var finalHost = LifecycleContext(database, named);
        await using var inspection = await finalHost.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            token);

        var final = scope(finalHost);
        var oldPair = await final.CanReachAsync(NodeKey(1), NodeKey(2), token);
        var newPair = await final.CanReachAsync(NodeKey(1), NodeKey(16), token);
        var path = await final
            .PathsBetween(NodeKey(1), NodeKey(16))
            .ShortestAsync(token);

        var nodePresent = await final.ContainsNodeAsync(NodeKey(17), token);
        var originalKey = OriginalKey(1);
        var changedKey = OriginalKey(2);
        var originalPresent = await finalHost
            .Set<ComparisonOriginal>()
            .AsNoTracking()
            .AnyAsync(row => row.Id == originalKey, token);

        var hostPresent = await finalHost
            .Set<ComparisonOriginal>()
            .AsNoTracking()
            .AnyAsync(row => row.Id == hostKey, token);

        var changedTarget = await finalHost
            .Set<ComparisonOriginal>()
            .AsNoTracking()
            .Where(row => row.Id == changedKey)
            .Select(row => row.Target)
            .SingleAsync(token);

        return new LifecycleResult(
            headers.ToArray(),
            valid.ToArray(),
            maps,
            removed,
            saved,
            oldPair,
            newPair,
            path.Path?.Count,
            nodeAdded,
            liveRead,
            nodePresent,
            changedTarget,
            originalPresent,
            hostPresent);
    }

    private static async Task ExecuteLifecyclePhaseAsync<TEdgeKey>(
        ProviderDatabase database,
        Func<ComparisonContext, GraphScope<long, string, TEdgeKey>> scope,
        GraphRebuildPhase<long, string, TEdgeKey> phase,
        bool named,
        CancellationToken token
    )
        where TEdgeKey : notnull
    {
        await using var host = LifecycleContext(database, named);
        await using var transaction = await host.Database.BeginTransactionAsync(phase.RequiredIsolation, token);
        await phase.ExecuteAsync(scope(host), token);
        await transaction.CommitAsync(token);
    }

    private static async Task<bool> ValidateLifecycleAsync<TEdgeKey>(
        ProviderDatabase database,
        Func<ComparisonContext, GraphScope<long, string, TEdgeKey>> scope,
        bool named,
        CancellationToken token
    )
        where TEdgeKey : notnull
    {
        await using var host = LifecycleContext(database, named);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            token);

        return (await scope(host)
            .Maintenance()
            .ValidateAsync(token)).IsValid;
    }

    private static async Task<LifecycleHeader> ReadLifecycleHeaderAsync(
        ComparisonContext host,
        CancellationToken token
    )
    {
        var sql = host.GetService<ISqlGenerationHelper>();
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        string[] columns =
        [
            "ActiveGeneration", "TargetGeneration", "OnlineToken", "OnlineGeneration",
            "OnlinePreviousGeneration", "OnlinePhase", "OnlineRevision",
        ];

        command.CommandText = "SELECT "
            + string.Join(",", columns.Select(sql.DelimitIdentifier))
            + " FROM "
            + sql.DelimitIdentifier("CompareAdjScope");

        await using var reader = await command.ExecuteReaderAsync(token);

        if (!await reader.ReadAsync(token))
        {
            throw new InvalidOperationException("The qualified lifecycle owner must retain its installed header.");
        }

        return new LifecycleHeader(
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

    private sealed record LifecycleHeader(
        ulong Active,
        ulong? Target,
        bool HasToken,
        ulong? OnlineGeneration,
        ulong? PreviousGeneration,
        byte? Phase,
        ulong? Revision
    );

    private sealed record LifecycleResult(
        LifecycleHeader[] Headers,
        bool[] Valid,
        int CompactMapRoles,
        GraphRemoveOutcome Removal,
        int HostSaved,
        bool OldPairReachable,
        bool NewPairReachable,
        int? NewPathHops,
        GraphAddOutcome LiveNodeAdded,
        bool ReadDuringCapture,
        bool FinalNodePresent,
        string ChangedTarget,
        bool RemovedOriginalPresent,
        bool HostOriginalPresent
    );
}
