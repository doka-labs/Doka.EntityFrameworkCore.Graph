namespace Doka.Graph.Providers.Tests;

/// <summary>Exercises committed online phases and recovery through the public consumer surface.</summary>
public sealed partial class ProviderOnlineRebuildTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderOnlineRebuildTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    private async Task<ProviderDatabase> CreateAsync(
        string target,
        CancellationToken cancellationToken,
        bool compact = false
    )
    {
        var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = CleanupContext(database, compact);
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        await Scope(host)
            .Maintenance()
            .RebuildAsync(cancellationToken);

        for (var index = 1; index <= 80; index++)
        {
            host.Nodes.Add(new OnlineNode { Id = index });

            if (index < 80)
            {
                host.Edges.Add(
                    new OnlineEdge
                    {
                        Id = index,
                        Source = index,
                        Target = index + 1,
                    });
            }
        }

        await ProviderExplicitKeys.SaveAsync<OnlineEdge>(
            host,
            () => host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken),
            cancellationToken);

        await transaction.CommitAsync(cancellationToken);

        return database;
    }

    private static OnlineContext Context(
        ProviderDatabase database
    ) => database.CreateContext<OnlineContext>(options => new OnlineContext(options));

    private static OnlineContext CleanupContext(
        ProviderDatabase database,
        bool compact
    ) => compact
        ? database.CreateContext<CompactOnlineContext>(options => new CompactOnlineContext(options))
        : Context(database);

    private static GraphScope<long, long, long> Scope(
        OnlineContext host
    ) => host
        .Graph<OnlineGraph>()
        .InGraph(1L);

    private static async Task ExecuteAsync(
        ProviderDatabase database,
        GraphRebuildPhase<long, long, long> phase,
        CancellationToken cancellationToken
    )
    {
        await using var host = Context(database);
        await using var transaction =
            await host.Database.BeginTransactionAsync(phase.RequiredIsolation, cancellationToken);

        await phase.ExecuteAsync(Scope(host), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private sealed class CompactOnlineContext : OnlineContext
    {
        public CompactOnlineContext(
            DbContextOptions<CompactOnlineContext> options
        )
            : base(options) { }

        protected override bool CompactReferences => true;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class OnlineGraph : GraphAccess<long, long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class OtherOnlineGraph : GraphAccess<long, long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class OnlineNode
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class OnlineEdge
    {
        public long Id { get; set; }
        public long Source { get; set; }
        public long Target { get; set; }
    }
}
