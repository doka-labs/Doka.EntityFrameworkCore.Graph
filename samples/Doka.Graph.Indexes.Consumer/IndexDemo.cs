namespace Doka.Graph.Indexes.Consumer;

/// <summary>Demonstrates optional index activation, captured readers, live maintenance, and Host rollback.</summary>
internal static class IndexDemo
{
    private static readonly double[] s_origin = [0, 0];
    private static readonly double[] s_boxUpper = [1, 1];

    internal static async Task RunAsync(
        SampleDatabase database,
        CancellationToken cancellationToken
    )
    {
        var options = new DbContextOptionsBuilder<IndexCatalogContext>()
            .UseMySql(database.ConnectionString, database.Version, provider => provider.UseGraphs())
            .Options;

        await using var host = new IndexCatalogContext(options);
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await IndexCatalogSeed.AddAsync(host, cancellationToken);
        var graph = host
            .Graph<PointCatalogGraph>()
            .InGraph(7L);

        using var fixedSpatial = await graph
            .KdIndex("nearby-fixed")
            .RefreshAsync(cancellationToken);

        using var liveSpatial = await graph
            .KdIndex("nearby-live")
            .RefreshAsync(cancellationToken);

        using var fixedPriority = await graph
            .OrderedIndex<long?>("priority-fixed")
            .RefreshAsync(cancellationToken);

        using var livePriority = await graph
            .OrderedIndex<long?>("priority-live")
            .RefreshAsync(cancellationToken);

        await PrintAsync("Nearest to origin",
            fixedSpatial.Nearest(s_origin, 1),
            static match => match.Node.Key,
            cancellationToken);

        await PrintAsync("Inclusive box [0,0]..[1,1]",
            liveSpatial.WithinRange(s_origin, s_boxUpper),
            static match => match.Node.Key,
            cancellationToken);

        await PrintAsync("Priority: null first, duplicate priorities retained",
            fixedPriority.Enumerate(false),
            static entry => entry.Reference.Key,
            cancellationToken);

        await transaction.CreateSavepointAsync("before_point_change", cancellationToken);
        var moved = await host.Points.SingleAsync(row => row.CatalogId == 7 && row.Id == 1, cancellationToken);
        moved.X = 9;
        moved.Y = 9;
        moved.Priority = 5;
        var removedFromIndex = await host.Points.SingleAsync(
            row => row.CatalogId == 7 && row.Id == 2,
            cancellationToken);

        removedFromIndex.Active = false;
        await host.SaveChangesAsync(cancellationToken);
        host.ChangeTracker.Clear();

        using (var currentSpatial = await graph
            .KdIndex("nearby-live")
            .OpenAsync(cancellationToken))
        using (var currentPriority = await graph
            .OrderedIndex<long?>("priority-live")
            .OpenAsync(cancellationToken))
        {
            await PrintAsync("Live nearest after moving point 1",
                currentSpatial.Nearest(s_origin, 1),
                static match => match.Node.Key,
                cancellationToken);

            await PrintAsync("Live priority after excluding point 2",
                currentPriority.Enumerate(false),
                static entry => entry.Reference.Key,
                cancellationToken);
        }

        await PrintAsync("Fixed priority still contains the original points",
            fixedPriority.Enumerate(false),
            static entry => entry.Reference.Key,
            cancellationToken);

        await transaction.RollbackToSavepointAsync("before_point_change", cancellationToken);
        host.ChangeTracker.Clear();
        using var restoredSpatial = await graph
            .KdIndex("nearby-live")
            .OpenAsync(cancellationToken);

        using var restoredPriority = await graph
            .OrderedIndex<long?>("priority-live")
            .OpenAsync(cancellationToken);

        await PrintAsync("Live nearest after Host rollback",
            restoredSpatial.Nearest(s_origin, 1),
            static match => match.Node.Key,
            cancellationToken);

        await PrintAsync("Live priority after Host rollback",
            restoredPriority.Enumerate(false),
            static entry => entry.Reference.Key,
            cancellationToken);

        await transaction.CommitAsync(cancellationToken);
    }

    private static async Task PrintAsync<TResult>(
        string label,
        GraphNodeIndexQuery<TResult> query,
        Func<TResult, long> nodeKey,
        CancellationToken cancellationToken
    )
    {
        var keys = new List<long>();

        // WHY: ReadAsync already captures this token; explicit consumer demand deliberately carries the same token.
        // ReSharper disable once RedundantWithCancellation
        await foreach (var item in query
            .ReadAsync(cancellationToken)
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            keys.Add(nodeKey(item));
        }

        Console.WriteLine($"{label}: {string.Join(", ", keys)}");
    }
}
