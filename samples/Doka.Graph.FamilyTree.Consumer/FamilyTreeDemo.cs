namespace Doka.Graph.FamilyTree.Consumer;

/// <summary>Runs the shared-child family example through the public service and Host transaction boundary.</summary>
internal static class FamilyTreeDemo
{
    internal static async Task RunAsync(
        SampleDatabase database,
        CancellationToken cancellationToken
    )
    {
        var options = new DbContextOptionsBuilder<FamilyTreeContext>()
            .UseMySql(database.ConnectionString, database.Version, provider => provider.UseGraphs())
            .Options;

        var family = Guid.NewGuid();
        var grandparent = Guid.NewGuid();
        var firstParent = Guid.NewGuid();
        var secondParent = Guid.NewGuid();
        var child = Guid.NewGuid();
        var isolated = Guid.NewGuid();

        await using (var host = new FamilyTreeContext(options))
        {
            await host.Database.EnsureCreatedAsync(cancellationToken);
            await using var transaction = await host.Database.BeginTransactionAsync(
                IsolationLevel.RepeatableRead,
                cancellationToken);

            host.Families.Add(new Family
            {
                Id = family,
                Name = "Example family",
            });

            host.People.AddRange(
                PersonRow(family, grandparent, "Grandparent"),
                PersonRow(family, firstParent, "First parent"),
                PersonRow(family, secondParent, "Second parent"),
                PersonRow(family, child, "Shared child"),
                PersonRow(family, isolated, "Isolated person"));

            await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
            var service = new FamilyTreeService(host);
            await service.AddParentageAsync(family, grandparent, firstParent, cancellationToken);
            await service.AddParentageAsync(family, grandparent, secondParent, cancellationToken);
            await service.AddParentageAsync(family, firstParent, child, cancellationToken);
            await service.AddParentageAsync(family, secondParent, child, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        await using (var host = new FamilyTreeContext(options))
        {
            await using var transaction = await host.Database.BeginTransactionAsync(
                IsolationLevel.RepeatableRead,
                cancellationToken);

            var service = new FamilyTreeService(host);
            var ancestors = await service
                .AncestorPeople(family, child)
                .OrderBy(person => person.DisplayName)
                .ToListAsync(cancellationToken);

            Console.WriteLine("Shared child's ancestors: "
                + string.Join(", ", ancestors.Select(person => person.DisplayName)));

            var descendants = await service
                .DescendantsOf(family, grandparent)
                .ToListAsync(cancellationToken);

            Console.WriteLine($"Grandparent's distinct descendants: {descendants.Count} (shared child counted once).");
            var isolatedAncestors = await service
                .AncestorsOf(family, isolated)
                .ToListAsync(cancellationToken);

            Console.WriteLine($"Isolated person's ancestors: {isolatedAncestors.Count}.");

            await service.RemoveParentageAsync(family, firstParent, child, cancellationToken);
            var remaining = await service
                .ParentsOf(family, child)
                .ToListAsync(cancellationToken);

            Console.WriteLine($"Parents after removing one relation: {remaining.Count}.");

            // WHY: Rollback belongs to the Host; a fresh context below observes the restored relation.
            await transaction.RollbackAsync(CancellationToken.None);
        }

        await using var fresh = new FamilyTreeContext(options);
        await using var read = await fresh.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var restored = await new FamilyTreeService(fresh)
            .ParentsOf(family, child)
            .ToListAsync(cancellationToken);

        Console.WriteLine($"Parents after Host rollback: {restored.Count}.");
        await read.CommitAsync(cancellationToken);
    }

    private static Person PersonRow(
        Guid family,
        Guid id,
        string name
    ) =>
        new()
        {
            FamilyId = family,
            Id = id,
            DisplayName = name,
        };
}
