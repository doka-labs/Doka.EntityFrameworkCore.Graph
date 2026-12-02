namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphAdjacencyStore
{
    /// <summary>Stores the actual current original in every retained compatible generation.</summary>
    internal static async Task PutOriginalAsync(
        MySqlGraphWriteProtection protection,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        CancellationToken cancellationToken,
        bool republish = false
    )
    {
        Validate(protection, source, root);

        if (protection.GenerationState.TargetGeneration is { } target
            && !protection.GenerationState.IsPartialOnlineGeneration(target))
        {
            throw Invalid("Local derived maintenance cannot consume a bootstrap target protection.");
        }

        await protection
            .RequireOriginalAddressAsync(source, root, row, cancellationToken)
            .ConfigureAwait(false);

        await StoreAsync(
                protection,
                source,
                root,
                row,
                null,
                cancellationToken,
                republish)
            .ConfigureAwait(false);
    }

    /// <summary>Populates only this protection's actual unvalidated target without granting coverage.</summary>
    internal static Task PutTargetOriginalAsync(
        MySqlGraphWriteProtection protection,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        CancellationToken cancellationToken
    )
    {
        Validate(protection, source, root);
        var target = protection.GenerationState.TargetGeneration
            ?? throw Invalid("Target insertion requires this frame's actual owned bootstrap target.");

        protection.GenerationState.RequireGeneration(target);

        return StoreAsync(protection, source, root, row, target, cancellationToken);
    }

    /// <summary>Releases temporary principal snapshots while retaining the first failure unchanged.</summary>
    private static async Task StoreAsync(
        MySqlGraphWriteProtection protection,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        ulong? target,
        CancellationToken cancellationToken,
        bool republish = false
    )
    {
        var endpoints = await protection
            .ReadOriginalEndpointsAsync(source, root, row, cancellationToken)
            .ConfigureAwait(false);

        Exception? failure = null;

        try
        {
            await PutAsync(
                    protection,
                    source,
                    root,
                    row,
                    endpoints,
                    target,
                    republish,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = endpoints.Release(failure);
        GraphReadCleanup.Throw(failure);
    }

    /// <summary>Writes selected native layouts once for the owned target or for every retained generation.</summary>
    private static async Task PutAsync(
        MySqlGraphWriteProtection protection,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        MySqlGraphWriteProtection.OriginalEndpoints endpoints,
        ulong? target,
        bool republish,
        CancellationToken cancellationToken
    )
    {
        var generationCount = target is null
            ? protection.GenerationState.Generations.Count
            : 1;

        // WHY: Retained native identities are already captured by this protection; indexing
        // avoids copying them or constructing a new iterator for every original.
        for (var index = 0; index < generationCount; index++)
        {
            var generation = target ?? protection.GenerationState.Generations[index];
            protection.GenerationState.RequireGeneration(generation);
            var participation = GraphAdjacencyMaintenance.ClassifyGeneration(
                generation,
                protection.GenerationState.IsPartialOnlineGeneration(generation)
                    ? generation
                    : null,
                null);

            _ = await GraphAdjacencyMaintenance
                .PublishOriginalAsync<NativePublicationRows, int>(
                    new NativePublicationRows(
                        protection,
                        source,
                        root,
                        row,
                        endpoints,
                        generation,
                        target is null,
                        republish),
                    participation,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        protection.Validate();
    }

    /// <summary>Populates one protected current original in the exact rebuilding generation.</summary>
    internal static async Task PutRebuildOriginalAsync(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        ulong generation,
        MySqlGraphWriteProtection.CurrentPage page,
        object?[] row,
        CancellationToken cancellationToken
    )
    {
        scope.RequireRebuildGeneration(generation);
        page.RequireRow(scope, row);
        var protection = scope.Protection;
        Validate(protection, page.Source, page.Root);
        var endpoints = await protection
            .ReadOriginalEndpointsAsync(page, row, cancellationToken)
            .ConfigureAwait(false);

        Exception? failure = null;

        try
        {
            _ = await GraphAdjacencyMaintenance
                .PublishOriginalAsync<NativePublicationRows, int>(
                    new NativePublicationRows(
                        protection,
                        page.Source,
                        page.Root,
                        row,
                        endpoints,
                        generation,
                        false,
                        false,
                        scope,
                        page),
                    GraphAdjacencyGenerationParticipation.Partial,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = endpoints.Release(failure);
        GraphReadCleanup.Throw(failure);
        protection.Validate();
    }

    /// <summary>Shares the exact native orientation row construction with writes and validation.</summary>
    private static Dictionary<IProperty, object?> ArcValues(
        MySqlGraphWriteProtection protection,
        MySqlGraphMutationTable arc,
        ulong generation,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        MySqlGraphWriteProtection.OriginalEndpoints endpoints,
        ulong? original,
        ulong? from,
        ulong? to,
        int orientation,
        MySqlGraphWriteProtection.CurrentPage? page = null
    )
    {
        page?.RequireRow(page.Owner, row);
        var named = protection.Descriptor.IsMultigraph;
        var values = named switch
        {
            true => Scope(protection, arc, generation),
            _ when page is null => OriginalValues(
                protection,
                arc,
                generation,
                source,
                root,
                row,
                original),
            _ => OriginalHeaderValues(
                protection,
                arc,
                generation,
                source,
                root,
                row,
                original),
        };

        if (named)
        {
            Logical(values, arc, source, root, row);
        }

        GraphAdjacencyRowEncoding.AddArc(
            values,
            endpoints.Kind,
            endpoints.Arcs,
            orientation,
            Has(protection.Descriptor.Adjacency!, GraphAdjacencyTableRole.CompactNode),
            from,
            to,
            new NativeRowValues(protection, arc, endpoints.From.Source, endpoints.From.Root, endpoints.From.Values),
            new NativeRowValues(protection, arc, endpoints.To.Source, endpoints.To.Root, endpoints.To.Values));

        return values;
    }

    /// <summary>Removes derived rows before their exact protected original, preserving isolated node maps.</summary>
    internal static async Task RemoveOriginalAsync(
        MySqlGraphWriteProtection protection,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        CancellationToken cancellationToken
    )
    {
        Validate(protection, source, root);

        var captured = protection.Originals.FirstOrDefault(original => ReferenceEquals(original.Source, source)
            && ReferenceEquals(original.Root, root)
            && ReferenceEquals(original.Values, row));

        if (captured is null)
        {
            throw Invalid("Derived removal requires this operation's actual protected-before original.");
        }

        var shape = await protection
            .ReadStoredOriginalArcsAsync(source, root, row, cancellationToken)
            .ConfigureAwait(false);

        // WHY: RemoveOriginalAsync walks protection.GenerationState.Generations in stored order, completing each
        // native operation before advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < protection.GenerationState.Generations.Count; index++)
        {
            var generation = protection.GenerationState.Generations[index];
            protection.GenerationState.RequireGeneration(generation);
            var participation = GraphAdjacencyMaintenance.ClassifyGeneration(
                generation,
                protection.GenerationState.IsPartialOnlineGeneration(generation)
                    ? generation
                    : null,
                null);

            await GraphAdjacencyMaintenance
                .WithdrawOriginalAsync<NativeWithdrawalRows,
                    NativeOriginalAddress>(
                    new NativeWithdrawalRows(protection, generation, captured, shape),
                    participation,
                    GraphAdjacencyWithdrawalIntent.ProtectedBeforeHost,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        await WithdrawRetiringOriginalAsync(protection, captured, cancellationToken)
            .ConfigureAwait(false);

        protection.Validate();
    }
}
