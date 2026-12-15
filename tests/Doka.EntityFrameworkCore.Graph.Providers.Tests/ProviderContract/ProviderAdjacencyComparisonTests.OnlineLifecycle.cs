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

            // WHY: Read the selected target list by index and keep both lifecycle cases adjacent.
            // ReSharper disable once ForCanBeConvertedToForeach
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
    public async Task LifecycleAsync_RepeatedOnlineAndWritePaused_RebuildsRetireOldOwnershipAndPreserveLiveWrites(
        string target,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var setup = LifecycleContext(database, named);
        await setup.Database.EnsureCreatedAsync(cancellationToken);
        await setup.Database.OpenConnectionAsync(cancellationToken);
        await SeedAsync(setup, 16, cancellationToken);

        if (named)
        {
            await InitializeLifecycleAsync(database, NamedLifecycleScope, true, cancellationToken);
        }
        else
        {
            await InitializeLifecycleAsync(database, SimpleLifecycleScope, false, cancellationToken);
        }

        // Act
        var result = named
            ? await LifecycleAsync(database, NamedLifecycleScope, true, cancellationToken)
            : await LifecycleAsync(database, SimpleLifecycleScope, false, cancellationToken);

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
    ) => database.CreateContext<ComparisonContext>(options => new ComparisonContext(
        new DbContextOptionsBuilder<ComparisonContext>(options)
            .ReplaceService<IModelCacheKeyFactory, ComparisonModelKey>()
            .AddInterceptors(ComparisonProbe.Shared)
            .Options,
        named
            ? "online-both"
            : "online-both-simple"));

    private static GraphScope<long, string, string> NamedLifecycleScope(
        ComparisonContext host
    ) => host
        .Graph<ComparisonGraph>()
        .InGraph(1L);

    private static GraphScope<long, string, SimpleEdgeKey<string>> SimpleLifecycleScope(
        ComparisonContext host
    ) => host
        .Graph<ComparisonSimpleGraph>()
        .InGraph(1L);

    private static async Task InitializeLifecycleAsync<TEdgeKey>(
        ProviderDatabase database,
        Func<ComparisonContext, GraphScope<long, string, TEdgeKey>> scope,
        bool named,
        CancellationToken cancellationToken
    )
        where TEdgeKey : notnull
    {
        await using var host = LifecycleContext(database, named);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        await scope(host)
            .Maintenance()
            .RebuildAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    private static async Task<LifecycleResult> LifecycleAsync<TEdgeKey>(
        ProviderDatabase database,
        Func<ComparisonContext, GraphScope<long, string, TEdgeKey>> scope,
        bool named,
        CancellationToken cancellationToken
    )
        where TEdgeKey : notnull
    {
        await using var caller = LifecycleContext(database, named);
        await caller.Database.OpenConnectionAsync(cancellationToken);
        var maps = CountCompactMapRoles(caller);

        List<LifecycleHeader> headers = [await ReadLifecycleHeaderAsync(caller, cancellationToken)];
        List<bool> valid = [await ValidateLifecycleAsync(database, scope, named, cancellationToken)];
        await scope(caller)
            .Maintenance()
            .RebuildOnlineAsync(
                (phase, callbackCancellationToken) => ExecuteLifecyclePhaseAsync(
                    database,
                    scope,
                    phase,
                    named,
                    callbackCancellationToken),
                cancellationToken);

        headers.Add(await ReadLifecycleHeaderAsync(caller, cancellationToken));
        valid.Add(await ValidateLifecycleAsync(database, scope, named, cancellationToken));
        GraphRemoveOutcome removed;

        await using (var writer = LifecycleContext(database, named))
        await using (var transaction = await writer.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken))
        {
            removed = named
                ? (await NamedLifecycleScope(writer)
                    .Mutations()
                    .Edge(OriginalKey(1))
                    .RemoveAsync(cancellationToken)).Outcome
                : (await SimpleLifecycleScope(writer)
                    .Mutations()
                    .Edge(NodeKey(1), NodeKey(2))
                    .RemoveAsync(cancellationToken)).Outcome;

            await transaction.CommitAsync(cancellationToken);
        }

        await scope(caller)
            .Maintenance()
            .RebuildOnlineAsync(
                (phase, callbackCancellationToken) => ExecuteLifecyclePhaseAsync(
                    database,
                    scope,
                    phase,
                    named,
                    callbackCancellationToken),
                cancellationToken);

        headers.Add(await ReadLifecycleHeaderAsync(caller, cancellationToken));
        valid.Add(await ValidateLifecycleAsync(database, scope, named, cancellationToken));
        int saved;
        var hostKey = OriginalKey(100);

        await using (var writer = LifecycleContext(database, named))
        await using (var transaction = await writer.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken))
        {
            var changed = await writer
                .Set<ComparisonOriginal>()
                .SingleAsync(row => row.Id == OriginalKey(2), cancellationToken);

            RetargetAndAddHostOriginal(writer, changed, hostKey);
            saved = await writer.SaveGraphHostChangesAsync(writer.SaveChangesAsync, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        await InitializeLifecycleAsync(database, scope, named, cancellationToken);
        headers.Add(await ReadLifecycleHeaderAsync(caller, cancellationToken));
        valid.Add(await ValidateLifecycleAsync(database, scope, named, cancellationToken));
        var nodeAdded = GraphAddOutcome.AlreadyPresent;
        var liveRead = false;
        await scope(caller)
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, callbackCancellationToken) =>
                {
                    await ExecuteLifecyclePhaseAsync(database, scope, phase, named, callbackCancellationToken);

                    if (phase.Kind is GraphRebuildPhaseKind.PrepareCapture)
                    {
                        await using var writer = LifecycleContext(database, named);
                        await using var transaction = await writer.Database.BeginTransactionAsync(
                            ProviderTarget.MutationIsolation,
                            callbackCancellationToken);

                        nodeAdded = (await scope(writer)
                            .Mutations()
                            .AddNodeAsync(NodeKey(17), callbackCancellationToken)).Outcome;

                        liveRead = await scope(writer)
                            .CanReachAsync(NodeKey(1), NodeKey(16), callbackCancellationToken);

                        await transaction.CommitAsync(callbackCancellationToken);
                    }
                },
                cancellationToken);

        headers.Add(await ReadLifecycleHeaderAsync(caller, cancellationToken));
        valid.Add(await ValidateLifecycleAsync(database, scope, named, cancellationToken));
        await using var finalHost = LifecycleContext(database, named);
        await using var inspection = await finalHost.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var final = scope(finalHost);
        var oldPair = await final.CanReachAsync(NodeKey(1), NodeKey(2), cancellationToken);
        var newPair = await final.CanReachAsync(NodeKey(1), NodeKey(16), cancellationToken);
        var path = await final
            .PathsBetween(NodeKey(1), NodeKey(16))
            .ShortestAsync(cancellationToken);

        var nodePresent = await final.ContainsNodeAsync(NodeKey(17), cancellationToken);
        var originalKey = OriginalKey(1);
        var changedKey = OriginalKey(2);
        var originalPresent = await finalHost
            .Set<ComparisonOriginal>()
            .AsNoTracking()
            .AnyAsync(row => row.Id == originalKey, cancellationToken);

        var hostPresent = await finalHost
            .Set<ComparisonOriginal>()
            .AsNoTracking()
            .AnyAsync(row => row.Id == hostKey, cancellationToken);

        var changedTarget = await finalHost
            .Set<ComparisonOriginal>()
            .AsNoTracking()
            .Where(row => row.Id == changedKey)
            .Select(row => row.Target)
            .SingleAsync(cancellationToken);

        return new LifecycleResult(

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            headers.ToArray(),

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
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

    private static int CountCompactMapRoles(
        ComparisonContext host
    ) => host
        .Model
        .GetEntityTypes()
        .Count(entity => entity.GetTableName() is "CompareAdjCompactNode" or "CompareAdjCompactOriginal");

    private static void RetargetAndAddHostOriginal(
        ComparisonContext writer,
        ComparisonOriginal changed,
        string hostKey
    )
    {
        changed.Target = NodeKey(16);
        writer.Add(
            new ComparisonOriginal
            {
                Id = hostKey,
                Source = NodeKey(1),
                Target = NodeKey(16),
            });
    }

    private static async Task ExecuteLifecyclePhaseAsync<TEdgeKey>(
        ProviderDatabase database,
        Func<ComparisonContext, GraphScope<long, string, TEdgeKey>> scope,
        GraphRebuildPhase<long, string, TEdgeKey> phase,
        bool named,
        CancellationToken cancellationToken
    )
        where TEdgeKey : notnull
    {
        await using var host = LifecycleContext(database, named);
        await using var transaction =
            await host.Database.BeginTransactionAsync(phase.RequiredIsolation, cancellationToken);

        await phase.ExecuteAsync(scope(host), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private static async Task<bool> ValidateLifecycleAsync<TEdgeKey>(
        ProviderDatabase database,
        Func<ComparisonContext, GraphScope<long, string, TEdgeKey>> scope,
        bool named,
        CancellationToken cancellationToken
    )
        where TEdgeKey : notnull
    {
        await using var host = LifecycleContext(database, named);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        return (await scope(host)
            .Maintenance()
            .ValidateAsync(cancellationToken)).IsValid;
    }

    private static async Task<LifecycleHeader> ReadLifecycleHeaderAsync(
        ComparisonContext host,
        CancellationToken cancellationToken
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

        command.CommandText = $$"""
            SELECT {{string.Join(",", columns.Select(sql.DelimitIdentifier))}}
            FROM {{sql.DelimitIdentifier("CompareAdjScope")}}
            """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        if (!await reader.ReadAsync(cancellationToken))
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
