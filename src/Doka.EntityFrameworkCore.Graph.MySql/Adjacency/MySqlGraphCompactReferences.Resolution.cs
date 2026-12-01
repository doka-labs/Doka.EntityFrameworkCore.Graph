namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal static partial class MySqlGraphCompactReferences
{
    /// <summary>Reads a covered node map without allocating or silently repairing missing coverage.</summary>
    internal static ValueTask<ulong> GetNodeAsync(
        MySqlGraphWriteProtection protection,
        ulong generation,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        CancellationToken cancellationToken
    ) => NodeAsync(
        protection,
        generation,
        source,
        root,
        row,
        requireExisting: true,
        cancellationToken);

    /// <summary>Observes an uncopied online node without allocating or relaxing a complete generation.</summary>
    internal static async ValueTask<ulong?> FindBeforeNodeAsync(
        MySqlGraphWriteProtection protection,
        ulong generation,
        MySqlGraphWriteProtection.ProtectedRow node,
        CancellationToken cancellationToken
    )
    {
        Validate(protection, generation, node.Source, node.Root);
        var bound = await BindNodeAsync(protection, generation, node.Source, node.Root, node.Values, cancellationToken)
            .ConfigureAwait(false);

        return await FindAsync(
                protection,
                bound.Table,
                bound.Identity,
                bound.Witness,
                "Node",
                null,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Resolves a node map; only this protection's actual unvalidated target permits initial allocation.
    /// </summary>
    internal static ValueTask<ulong> ResolveNodeAsync(
        MySqlGraphWriteProtection protection,
        ulong generation,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        CancellationToken cancellationToken
    ) => NodeAsync(
        protection,
        generation,
        source,
        root,
        row,
        requireExisting: generation != protection.GenerationState.TargetGeneration,
        cancellationToken);

    /// <summary>Resolves a complete original map after actual protected original readback.</summary>
    internal static async ValueTask<ulong> ResolveOriginalAsync(
        MySqlGraphWriteProtection protection,
        ulong generation,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        CancellationToken cancellationToken,
        bool republish = false
    )
    {
        Validate(protection, generation, source, root);

        if (source.Kind is not GraphSourceKind.Edge)
        {
            throw Invalid("A compact original requires an actual declared edge source.");
        }

        if (generation != protection.GenerationState.TargetGeneration)
        {
            await protection
                .RequireOriginalAddressAsync(source, root, row, cancellationToken)
                .ConfigureAwait(false);
        }

        var bound = await BindOriginalAsync(protection, generation, source, root, row, cancellationToken)
            .ConfigureAwait(false);

        // WHY: A verified before-withdrawal removes the obsolete compact map. Actual current
        // readback must then republish it, including a mixed Host save with both old and new rows.
        // Ordinary existing-original lookup still cannot repair missing complete coverage.
        var requireExisting = !republish
            && generation != protection.GenerationState.TargetGeneration
            && protection.Originals.Count != 0;

        return await ResolveAsync(
                protection,
                bound.Table,
                bound.Identity,
                bound.Witness,
                "Original",
                requireExisting,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Populates a node only through the genuine rebuilding acquisition and actual current row.</summary>
    internal static ValueTask<ulong> ResolveRebuildNodeAsync(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        ulong generation,
        MySqlGraphWriteProtection.CurrentPage page,
        object?[] row,
        CancellationToken cancellationToken
    )
    {
        scope.RequireRebuildGeneration(generation);
        page.RequireRow(scope, row);

        return NodeAsync(
            scope.Protection,
            generation,
            page.Source,
            page.Root,
            row,
            requireExisting: false,
            cancellationToken);
    }

    /// <summary>Populates an original map under the same rebuilding barrier without relaxing local lookup.</summary>
    internal static async ValueTask<ulong> ResolveRebuildOriginalAsync(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        ulong generation,
        MySqlGraphWriteProtection.CurrentPage page,
        object?[] row,
        CancellationToken cancellationToken
    )
    {
        scope.RequireRebuildGeneration(generation);
        var bound = BindCurrentOriginalAddress(scope, generation, page, row);
        var protection = scope.Protection;
        await MySqlGraphNativeIndexQualification
            .QualifyIndexAsync(
                protection.Frame,
                bound.Table,
                bound.Qualification,
                cancellationToken)
            .ConfigureAwait(false);

        return await GraphAdjacencyMaintenance
            .ResolveCompactAsync(
                new CurrentCompactRows(scope, generation, page, row, bound),
                true,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Observes before ownership without repairing an original not yet copied to an online target.</summary>
    internal static async ValueTask<ulong?> FindBeforeOriginalAsync(
        MySqlGraphWriteProtection protection,
        ulong generation,
        MySqlGraphWriteProtection.ProtectedRow original,
        CancellationToken cancellationToken
    )
    {
        if (protection.Originals.All(candidate => !ReferenceEquals(candidate, original)))
        {
            throw Invalid("A strict original map read requires this operation's protected-before witness.");
        }

        Validate(protection, generation, original.Source, original.Root);
        var bound = await BindOriginalAsync(
                protection,
                generation,
                original.Source,
                original.Root,
                original.Values,
                cancellationToken)
            .ConfigureAwait(false);

        // WHY: A Host transition can already have changed the current endpoint or kind payload.
        // The retained old map is identified by the actual protected BEFORE witness, not by a new
        // post-DML creation correlation. This route never allocates or repairs missing coverage.
        var found = await FindAsync(
                protection,
                bound.Table,
                bound.Identity,
                bound.Witness,
                "Original",
                null,
                cancellationToken)
            .ConfigureAwait(false);

        return found;
    }
}
