namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphJournalTests
{
    // WHY: MariaDB accepts no smaller value. MySQL accepts 4, but the same value keeps the cases comparable.
    private const int ShortestSortLength = 64;

    // WHY: The collation weights of this prefix alone exceed the short sort length, so a truncated sort cannot tell
    // the members apart.
    private static readonly string s_sharedPrefix = new('N', 60);

    /// <summary>Pairs each server with the journal and the full comparison, under a short and the default length.</summary>
    public static TheoryData<string, bool, int> SortLengthTargets
    {
        get
        {
            var targets = new TheoryData<string, bool, int>();
            foreach (var target in MariaDbTarget.Selected())
            {
                targets.Add(target.Alias, true, ShortestSortLength);
                targets.Add(target.Alias, true, 1024);
                targets.Add(target.Alias, false, ShortestSortLength);
                targets.Add(target.Alias, false, 1024);
            }

            return targets;
        }
    }

    [Theory]
    [MemberData(nameof(SortLengthTargets))]
    public async Task ExecuteAsync_KeysSharingTheSortedPrefix_ReportsExactChanges(
        string target,
        bool journaled,
        int sortLength
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await (journaled
            ? CreateAsync(target, cancellationToken)
            : CreateUnmappedAsync(target, cancellationToken));

        await using var host = database.CreateContext();
        await PrepareSharedPrefixAsync(host, journaled, cancellationToken);
        await SetSortLengthAsync(host, sortLength, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var result = new Result();

        // Act
        await Capture(host)
            .ExecuteAsync(
                (_, writeCancellationToken) => RewriteLinksAsync(host, writeCancellationToken),
                result.ReadAsync,
                cancellationToken);

        // Assert
        Assert.Equal([(Shared(4), Shared(6)), (Shared(5), Shared(6))], result.Added);
        Assert.Empty(result.Removed);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_ShortSortLength_KeepsTheSettingOfTheHostSession(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await PrepareSharedPrefixAsync(host, journaled: true, cancellationToken);
        await SetSortLengthAsync(host, ShortestSortLength, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        await Capture(host)
            .ExecuteAsync(
                (_, writeCancellationToken) => RewriteLinksAsync(host, writeCancellationToken),
                new Result().ReadAsync,
                cancellationToken);

        // Act
        var observed = await host
            .Database
            .SqlQueryRaw<long>("SELECT CAST(@@SESSION.max_sort_length AS SIGNED) AS Value")
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(ShortestSortLength, observed);
    }

    [Theory]
    [MemberData(nameof(SortLengthTargets))]
    public async Task ToListAsync_KeysSharingTheSortedPrefix_ReturnsEveryNodeOnce(
        string target,
        bool reachable,
        int sortLength
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateUnmappedAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await PrepareSharedPrefixAsync(host, journaled: false, cancellationToken);

        // WHY: More rows than one native page, inserted against their key order.
        await host.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO `Member` (`Inventory`, `Id`)
            WITH RECURSIVE ordinals (n) AS (SELECT 999 UNION ALL SELECT n - 1 FROM ordinals WHERE n > 100)
            SELECT 'graph', CONCAT({s_sharedPrefix}, n) FROM ordinals
            """,
            cancellationToken);

        await host.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO `Link` (`Inventory`, `Source`, `Target`)
            WITH RECURSIVE ordinals (n) AS (SELECT 999 UNION ALL SELECT n - 1 FROM ordinals WHERE n > 100)
            SELECT 'graph', {Shared(6)}, CONCAT({s_sharedPrefix}, n) FROM ordinals
            """,
            cancellationToken);

        await SetSortLengthAsync(host, sortLength, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = host
            .Graph<Membership>()
            .InGraph("graph")
            .Structural();

        // Act
        var nodes = reachable
            ? await graph
                .ReachableFrom(Shared(6))
                .ToListAsync(cancellationToken)
            : await graph
                .OutgoingNeighborsOf(Shared(6))
                .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(
            Enumerable
                .Range(100, 900)
                .Select(Shared),
            nodes
                .Select(node => node.Key)
                .Order(StringComparer.Ordinal));
    }

    private static string Shared(
        int ordinal
    ) => s_sharedPrefix + ordinal.ToString(CultureInfo.InvariantCulture);

    private static async Task SetSortLengthAsync(
        NativeContext host,
        int length,
        CancellationToken cancellationToken
    )
    {
        // WHY: The context keeps an explicitly opened connection, so the setting holds for every later command.
        await host.Database.OpenConnectionAsync(cancellationToken);
        await host.Database.ExecuteSqlAsync($"SET SESSION max_sort_length = {length}", cancellationToken);
    }

    /// <summary>Adds six members with one long common prefix and the paths 1 -> 2 -> 3 and 4 -> 5.</summary>
    private static async Task PrepareSharedPrefixAsync(
        NativeContext host,
        bool journaled,
        CancellationToken cancellationToken
    )
    {
        if (journaled)
        {
            await InstallAsync(host, cancellationToken);
        }
        else
        {
            await SeedAsync(host, cancellationToken);
        }

        for (var ordinal = 1; ordinal <= 6; ordinal++)
        {
            await host.Database.ExecuteSqlAsync(
                $"INSERT INTO `Member` (`Inventory`, `Id`) VALUES ('graph', {Shared(ordinal)})",
                cancellationToken);
        }

        await LinkSharedAsync(host, 1, 2, cancellationToken);
        await LinkSharedAsync(host, 2, 3, cancellationToken);
        await LinkSharedAsync(host, 4, 5, cancellationToken);
    }

    private static Task<int> LinkSharedAsync(
        NativeContext host,
        int source,
        int target,
        CancellationToken cancellationToken
    ) => host.Database.ExecuteSqlAsync(
        $"INSERT INTO `Link` (`Inventory`, `Source`, `Target`) VALUES ('graph', {Shared(source)}, {Shared(target)})",
        cancellationToken);

    /// <summary>
    /// Restores every shared-prefix link in another order, adds 5 -> 6 and leaves no trace of a transient 3 -> 4.
    /// </summary>
    private static async Task RewriteLinksAsync(
        NativeContext host,
        CancellationToken cancellationToken
    )
    {
        // WHY: Each touched pair has two events, and only the first one tells whether the pair existed before. A
        // ranking that mixes pairs with an equal sorted prefix takes the removal of 3 -> 4 for its first event and
        // reports paths as removed that never existed.
        await LinkSharedAsync(host, 3, 4, cancellationToken);
        await host
            .Set<Link>()
            .Where(link => link.Source.StartsWith(s_sharedPrefix))
            .ExecuteDeleteAsync(cancellationToken);

        await LinkSharedAsync(host, 4, 5, cancellationToken);
        await LinkSharedAsync(host, 1, 2, cancellationToken);
        await LinkSharedAsync(host, 5, 6, cancellationToken);
        await LinkSharedAsync(host, 2, 3, cancellationToken);
    }
}
