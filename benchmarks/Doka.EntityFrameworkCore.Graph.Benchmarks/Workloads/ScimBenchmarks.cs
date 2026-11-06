using Doka.Graph.Scim.Consumer;

namespace Doka.EntityFrameworkCore.Graph.Benchmarks;

/// <summary>Measures the published SCIM mapping with its real proofs, compact identities and public Host
/// save.</summary>
[MemoryDiagnoser]

// WHY: The benchmark runner owns invocation lifetime and provides no request cancellation token.
// Public Graph workload calls therefore pass None explicitly.
[BenchmarkCategory("Consumer", "SCIM")]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
public class ScimBenchmarks
{
    private static readonly Guid s_directoryId = Guid.Parse("a194f924-a421-4f27-9f6f-a850d199ffb1");
    private static readonly ScimResourceKey s_subject = new(0, "user:opaque");
    private GraphBenchmarkDatabase? _database;

    /// <summary>Gets or sets an explicitly selected native provider profile.</summary>
    [ParamsSource(nameof(Engines))]
    public string Engine { get; set; } = "mariadb123";

    /// <summary>Gets the requested profiles without starting native resources during discovery.</summary>
    public static IEnumerable<string> Engines => GraphBenchmarkDatabase.Engines;

    /// <summary>Gets or sets unrelated same-instance background membership population.</summary>
    [Params(8, 40)]
    public int BackgroundMemberships { get; set; } = 8;

    /// <summary>Gets or sets local Host-save versus the actual public service's complete net-delta operation.</summary>
    [Params("local-save", "service-delta")]
    public string Operation { get; set; } = "local-save";

    private GraphBenchmarkDatabase Database => _database
        ?? throw new InvalidOperationException("The SCIM benchmark has not initialized its owned database.");

    /// <summary>Installs and initializes the actual sample mapping outside measured invocations.</summary>
    [GlobalSetup]
    public async Task SetupAsync()
    {
        var database = await GraphBenchmarkDatabase.OpenAsync(Engine, static _ => { }, CancellationToken.None);
        _database = database;

        try
        {
            await InitializeAsync(CancellationToken.None);
            var result = await Execute();
            var expected = Operation == "service-delta"
                ? BackgroundMemberships + 3L
                : 1L;

            if (result != expected)
            {
                throw new InvalidOperationException("The SCIM benchmark fixture did not preserve its public result.");
            }
        }
        catch (Exception primary)
        {
            _database = null;

            try
            {
                await database.DisposeAsync();
            }
            catch (Exception cleanup)
            {
                throw new AggregateException("SCIM benchmark setup and cleanup both failed.", primary, cleanup);
            }

            throw;
        }
    }

    private async Task InitializeAsync(
        CancellationToken cancellationToken
    )
    {
        await using var host = Context();
        await host.Database.EnsureCreatedAsync(cancellationToken: cancellationToken);
        var directory = s_directoryId.ToString("D");
        await BenchmarkSeed.InsertAsync(
            host,
            "Directories",
            [("Id", directory), ("Tenant", "tenant"), ("Source", "source"), ("IsActive", true)],
            cancellationToken
        );

        var resources = new[]
        {
            s_subject,
            Group("A"),
            Group("B"),
            Group("C"),
            Group("D"),
        };

        for (var index = 0; index < resources.Length; index++)
        {
            var resource = resources[index];
            await BenchmarkSeed.InsertAsync(
                host,
                "Resources",
                [
                    ("DirectoryId", directory), ("Kind", resource.Kind), ("Id", resource.Id),
                    ("DisplayName", resource.Id), ("Revision", 1L),
                ],
                cancellationToken
            );
        }

        for (var index = 0; index < BackgroundMemberships; index++)
        {
            var id = "background-" + index.ToString(CultureInfo.InvariantCulture);
            await BenchmarkSeed.InsertAsync(
                host,
                "Resources",
                [("DirectoryId", directory), ("Kind", (byte)0), ("Id", id), ("DisplayName", id), ("Revision", 1L)],
                cancellationToken
            );

            await BenchmarkSeed.InsertAsync(
                host,
                "Memberships",
                [("DirectoryId", directory), ("SubjectKind", (byte)0), ("SubjectId", id), ("GroupId", "A")],
                cancellationToken
            );
        }

        foreach (var group in new[] { "A", "B" })
        {
            await BenchmarkSeed.InsertAsync(
                host,
                "Memberships",
                [
                    ("DirectoryId", directory), ("SubjectKind", s_subject.Kind), ("SubjectId", s_subject.Id),
                    ("GroupId", group),
                ],
                cancellationToken
            );
        }

        await using var transaction = await host.Database.BeginTransactionAsync(Database.Isolation, cancellationToken);
        var maintenance = host
            .Graph<ScimMembershipGraph>()
            .InGraph(s_directoryId)
            .Maintenance();

        await maintenance.InitializePrivateProofsAsync(cancellationToken: cancellationToken);
        await maintenance.RebuildAsync(cancellationToken: cancellationToken);
        await transaction.CommitAsync(cancellationToken: cancellationToken);
    }

    /// <summary>Includes application-visible Graph work and rollback without contaminating another
    /// invocation.</summary>
    [Benchmark(Baseline = true)]
    public async Task<long> Execute()
    {
        await using var host = Context();
        await using var transaction =
            await host.Database.BeginTransactionAsync(Database.Isolation, CancellationToken.None);

        long result;

        if (Operation == "service-delta")
        {
            await new ScimMembershipService(host).ChangeAsync(
                s_directoryId,
                s_subject,
                "D",
                true,
                Guid.NewGuid(),
                beforeSave: null,
                cancellationToken: CancellationToken.None);

            result = await host.Memberships.LongCountAsync(CancellationToken.None);
        }
        else
        {
            var original = new ScimMembership
            {
                DirectoryId = s_directoryId,
                SubjectKind = s_subject.Kind,
                SubjectId = s_subject.Id,
                GroupId = "D",
            };

            host.Memberships.Add(original);
            result = await host.SaveGraphHostChangesAsync(
                host.SaveChangesAsync,
                cancellationToken: CancellationToken.None);

            result += await host.SaveGraphHostChangesAsync(
                host.SaveChangesAsync,
                cancellationToken: CancellationToken.None);
        }

        // WHY: The benchmark owns this frame through rollback, including after a failed operation.
        await transaction.RollbackAsync(CancellationToken.None);

        return result;
    }

    /// <summary>Releases only this benchmark's native resources after all contexts have closed.</summary>
    [GlobalCleanup]
    public async Task CleanupAsync()
    {
        if (_database is { } database)
        {
            _database = null;
            await database.DisposeAsync();
        }
    }

    private ScimGraphContext Context() =>
        Database.CreateContext<ScimGraphContext>(static options => new ScimGraphContext(options));

    private static ScimResourceKey Group(
        string id
    ) => new(1, id);
}
