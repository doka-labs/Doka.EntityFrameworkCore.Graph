namespace Doka.Graph.FamilyTree.Consumer;

/// <summary>Runs the shared-child family example through the public service and Host transaction boundary.</summary>
public static class FamilyTreeDemo
{
    internal static Task RunAsync(
        SampleDatabase database,
        TextWriter output,
        CancellationToken cancellationToken
    ) => RunAsync(database.ConnectionString, database.Version, output, cancellationToken);

    /// <summary>
    /// Runs the console demonstration over a caller-owned empty schema and reports its actual results.
    /// </summary>
    /// <param name="connectionString">The connection to an empty schema owned by the caller.</param>
    /// <param name="version">The qualified native server version.</param>
    /// <param name="output">The borrowed destination for ancestry, distinctness, and rollback results.</param>
    /// <param name="cancellationToken">The signal for ordinary demonstration work.</param>
    /// <returns>Completion after the fresh-context rollback verification.</returns>

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    public static async Task RunAsync(
        string connectionString,
        MySqlServerVersion version,
        TextWriter output,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(output);
        cancellationToken.ThrowIfCancellationRequested();
        var options = new DbContextOptionsBuilder<FamilyTreeContext>().UseMySql(
                connectionString,
                version,
                provider => provider.UseGraphs())
            .Options;

        var family = Guid.NewGuid();
        var grandparent = Guid.NewGuid();
        var firstParent = Guid.NewGuid();
        var secondParent = Guid.NewGuid();
        var child = Guid.NewGuid();
        var isolated = Guid.NewGuid();

        // WHY: Keep both Host transactions and the fresh rollback observation contiguous in this teaching scenario;
        // no context or scenario state escapes into helper-owned objects merely to shorten the demonstration.
        await using (var host = new FamilyTreeContext(options))
        {
            await host.Database.EnsureCreatedAsync(cancellationToken);
            await using var transaction = await host.Database.BeginTransactionAsync(
                IsolationLevel.RepeatableRead,
                cancellationToken);

            host.Families.Add(
                new Family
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

            await output.WriteLineAsync(
                ("Shared child's ancestors: " + string.Join(", ", ancestors.Select(person => person.DisplayName)))
                .AsMemory(),
                cancellationToken);

            var descendants = await service
                .DescendantsOf(family, grandparent)
                .ToListAsync(cancellationToken);

            await output.WriteLineAsync(
                $"Grandparent's distinct descendants: {descendants.Count} (shared child counted once).".AsMemory(),
                cancellationToken);

            var isolatedAncestors = await service
                .AncestorsOf(family, isolated)
                .ToListAsync(cancellationToken);

            await output.WriteLineAsync(
                $"Isolated person's ancestors: {isolatedAncestors.Count}.".AsMemory(),
                cancellationToken);

            await service.RemoveParentageAsync(family, firstParent, child, cancellationToken);
            var remaining = await service
                .ParentsOf(family, child)
                .ToListAsync(cancellationToken);

            await output.WriteLineAsync(
                $"Parents after removing one relation: {remaining.Count}.".AsMemory(),
                cancellationToken);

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

        await output.WriteLineAsync($"Parents after Host rollback: {restored.Count}.".AsMemory(), cancellationToken);
        await read.CommitAsync(cancellationToken);
    }

    private static Person PersonRow(
        Guid family,
        Guid id,
        string name
    ) => new()
    {
        FamilyId = family,
        Id = id,
        DisplayName = name,
    };
}
