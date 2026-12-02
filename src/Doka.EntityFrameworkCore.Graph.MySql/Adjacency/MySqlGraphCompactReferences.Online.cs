namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal static partial class MySqlGraphCompactReferences
{
    /// <summary>Finds only the obsolete map of an actual captured original without repairing coverage.</summary>
    internal static async ValueTask<ulong?> FindRetiringOriginalAsync(
        MySqlGraphWriteProtection protection,
        ulong generation,
        MySqlGraphWriteProtection.ProtectedRow original,
        CancellationToken cancellationToken
    )
    {
        protection.GenerationState.RequireRetiringOnlineGeneration(generation);

        var captured = false;

        // WHY: Require reference identity with a captured original before withdrawing its obsolete native map.
        // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
        for (var index = 0; index < protection.Originals.Count; index++)
        {
            if (ReferenceEquals(protection.Originals[index], original))
            {
                captured = true;

                break;
            }
        }

        if (!captured)
        {
            throw Invalid("Retired original withdrawal requires the actual protected-before original.");
        }

        original.Root.ValidateOwner(protection.Frame, original.Source, protection.GraphKey, protection);
        var bound = await BindOriginalAsync(
                protection,
                generation,
                original.Source,
                original.Root,
                original.Values,
                cancellationToken)
            .ConfigureAwait(false);

        return await FindAsync(
                protection,
                bound.Table,
                bound.Identity,
                bound.Witness,
                "Original",
                null,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Finds only the obsolete node map using its complete physical before witness.</summary>
    internal static async ValueTask<ulong?> FindRetiringNodeAsync(
        MySqlGraphWriteProtection protection,
        ulong generation,
        MySqlGraphWriteProtection.ProtectedRow node,
        CancellationToken cancellationToken
    )
    {
        protection.GenerationState.RequireRetiringOnlineGeneration(generation);

        var declared = false;
        var sources = protection.Descriptor.Sources;

        // WHY: Require this graph's exact declared source before withdrawing a retiring node map.
        // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
        for (var index = 0; index < sources.Count; index++)
        {
            if (ReferenceEquals(sources[index], node.Source))
            {
                declared = true;

                break;
            }
        }

        if (node.Source.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode)
            || !declared)
        {
            throw Invalid("Retired node withdrawal requires this graph's actual node source.");
        }

        node.Root.ValidateOwner(protection.Frame, node.Source, protection.GraphKey, protection);

        // WHY: A retiring generation grants withdrawal only. Reusing the ordinary binding
        // entry would incorrectly require complete current coverage before deleting old debris.
        var bound = BindNodeAddress(protection, generation, node.Source, node.Root, node.Values);
        await MySqlGraphNativeIndexQualification
            .QualifyIndexAsync(
                protection.Frame,
                bound.Table,
                bound.Qualification,
                cancellationToken)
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
}
