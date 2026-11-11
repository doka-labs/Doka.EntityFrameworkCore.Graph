namespace Doka.Graph.Indexes.Consumer;

/// <summary>Creates independent Host data; index activation remains an explicit later operation.</summary>
public static class IndexCatalogSeed
{
    /// <summary>Seeds one catalog inside the caller's transaction after schema initialization.</summary>
    /// <param name="host">The initialized Host with a compatible transaction.</param>
    /// <param name="cancellationToken">Cancels the coordinated Host save.</param>
    /// <returns>The seed operation, without committing the caller's transaction.</returns>
    public static async Task AddAsync(
        IndexCatalogContext host,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(host);
        host.Catalogs.Add(new PointCatalog { Id = 7 });
        host.Points.AddRange(
            new CatalogPoint
            {
                CatalogId = 7,
                Id = 1,
                Name = "Origin",
                X = 0,
                Y = 0,
                Priority = 20,
                Active = true,
            },
            new CatalogPoint
            {
                CatalogId = 7,
                Id = 2,
                Name = "Depot",
                X = 2,
                Y = 2,
                Priority = 20,
                Active = true,
            },
            new CatalogPoint
            {
                CatalogId = 7,
                Id = 3,
                Name = "Unscheduled",
                X = 1,
                Y = 1,
                Active = true,
            });

        await host.SaveChangesAsync(cancellationToken);
        host.ChangeTracker.Clear();
    }
}
