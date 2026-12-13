namespace Doka.EntityFrameworkCore.Graph;

// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
internal sealed partial class GraphRelationalDbMutationStore
{
    // WHY: Leave one spare slot in ReadRootAsync to prove exhaustion without an empty seek query. The widest
    // supported composite key still stays well below the SQL Server limit of 2,100 parameters per command.
    // https://learn.microsoft.com/sql/sql-server/maximum-capacity-specifications-for-sql-server
    private const int LocatorChunk = 127;

    internal override async ValueTask<GraphRelationalMutationRow?[]> ReadPhysicalRowsAsync(
        IEntityType metadata,
        IReadOnlyList<IReadOnlyDictionary<IProperty, object?>> locators,
        CancellationToken cancellationToken,
        IReadOnlyList<IProperty>? additionalProperties = null
    )
    {
        Validate(cancellationToken);
        var source = GraphRelationalMutationPhysicalSources.Get(Binding.Descriptor, metadata);
        var properties = metadata.FindPrimaryKey()
                ?.Properties
            ?? throw Invariant("A physical Host image requires its complete mapped primary key.");

        // WHY: Keep ordered index access to validate every locator before the first native read.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < locators.Count; index++)
        {
            var locator = locators[index];

            if (locator.Count != properties.Count
                || properties.Any(property => !locator.ContainsKey(property)))
            {
                throw Invariant("A physical Host image omitted or changed its complete primary locator.");
            }
        }

        var results = new GraphRelationalMutationRow?[locators.Count];

        try
        {
            for (var start = 0; start < locators.Count; start += LocatorChunk)
            {
                var count = Math.Min(LocatorChunk, locators.Count - start);

                // WHY: Graph/source/global Host filters determine participation separately. A physical
                // before-image must still observe a row that this Host save withdraws from participation.
                var root = GraphRelationalSourceQuery.Root(Binding.Context, metadata);
                root = root.Provider.CreateQuery(
                    Expression.Call(
                        typeof(EntityFrameworkQueryableExtensions),
                        nameof(EntityFrameworkQueryableExtensions.IgnoreQueryFilters),
                        [metadata.ClrType],
                        root.Expression));

                var exact = await ReadChunkAsync(
                        source,
                        WhereAny(root, locators, start, count),
                        properties,
                        locators,
                        start,
                        count,
                        results,
                        additionalProperties,
                        "A physical Host locator identified multiple stored rows.",
                        cancellationToken)
                    .ConfigureAwait(false);

                for (var index = start; index < start + count; index++)
                {
                    if (!exact
                        && results[index] is null)
                    {
                        // WHY: The native equality of a returned row differs from the exact key comparison, as
                        // under a case-insensitive collation. Only the single read decides such a locator; it
                        // records its own before-image.
                        results[index] = await ReadPhysicalRowAsync(
                                metadata,
                                locators[index],
                                cancellationToken,
                                additionalProperties)
                            .ConfigureAwait(false);

                        continue;
                    }

                    await CapturePhysicalAsync(source, locators[index], results[index], cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            return results;
        }
        catch
        {
            DisposeAll(results);

            throw;
        }
    }

    internal override async ValueTask<GraphRelationalMutationRow?[]?> ReadLogicalRowsAsync(
        GraphSourceDescriptor source,
        IReadOnlyList<IReadOnlyDictionary<IProperty, object?>> locators,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);
        RequireSource(source);
        await EnsureNativeDomainsAsync(source, cancellationToken)
            .ConfigureAwait(false);

        if (Binding.Descriptor.Sources.Any(actual => ReferenceEquals(actual, source))
            && GraphSourceScope.RequiresOwnerImage(Binding.Descriptor, source))
        {
            return null;
        }

        var properties = GraphRelationalSourceQuery.Locator(source);
        var results = new GraphRelationalMutationRow?[locators.Count];

        try
        {
            for (var start = 0; start < locators.Count; start += LocatorChunk)
            {
                var count = Math.Min(LocatorChunk, locators.Count - start);
                var exact = await ReadChunkAsync(
                        source,
                        WhereAny(Root(source), locators, start, count),
                        properties,
                        locators,
                        start,
                        count,
                        results,
                        null,
                        "A captured Host physical point has ambiguous logical source participation.",
                        cancellationToken)
                    .ConfigureAwait(false);

                if (exact)
                {
                    continue;
                }

                for (var index = start; index < start + count; index++)
                {
                    // WHY: As for physical owners, a native match without an exact key match leaves the
                    // locator to the single read, which also rejects an ambiguous participation.
                    results[index] ??= await ReadSingleLogicalAsync(source, locators[index], cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            return results;
        }
        catch
        {
            DisposeAll(results);

            throw;
        }
    }

    /// <summary>Applies the before-image rule of one physical read to its actual result.</summary>
    private async Task CapturePhysicalAsync(
        GraphSourceDescriptor source,
        IReadOnlyDictionary<IProperty, object?> locator,
        GraphRelationalMutationRow? found,
        CancellationToken cancellationToken
    )
    {
        if (!_owner._hostEffectsStarted)
        {
            await CaptureBeforeAsync(source, locator, found?.Values, cancellationToken)
                .ConfigureAwait(false);
        }
        else if (_owner._hostEffectsConfirmed
            && found is not null)
        {
            await CaptureBeforeAsync(source, locator, null, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Reads one chunk and assigns each returned row to the locator it equals exactly; returns false when a returned
    /// row equals no locator exactly.
    /// </summary>
    private async ValueTask<bool> ReadChunkAsync(
        GraphSourceDescriptor source,
        IQueryable root,
        IReadOnlyList<IProperty> properties,
        IReadOnlyList<IReadOnlyDictionary<IProperty, object?>> locators,
        int start,
        int count,
        GraphRelationalMutationRow?[] results,
        IReadOnlyList<IProperty>? additionalProperties,
        string ambiguous,
        CancellationToken cancellationToken
    )
    {
        var exact = true;
        Dictionary<IReadOnlyDictionary<IProperty, object?>, int>? positions = null;

        if (count > 1)
        {
            // WHY: Reuse the retained dictionaries as keys. Keep the first coordinate for duplicate locators,
            // just like the ordered search, and let the existing ambiguity check reject a second result.
            positions = new Dictionary<IReadOnlyDictionary<IProperty, object?>, int>(
                count,
                new LocatorComparer(properties));

            for (var index = start; index < start + count; index++)
            {
                positions.TryAdd(locators[index], index);
            }
        }

        await foreach (var candidate in ReadRootAsync(
                source,
                root,
                cancellationToken,
                additionalProperties)

            // WHY: ReadRootAsync already receives the same token;
            // keep the enumeration cancellation contract explicit.
            // ReSharper disable once RedundantWithCancellation
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            var target = start;

            // WHY: Keep the single-locator comparison and the keyed lookup as explicit alternatives;
            // a null-conditional out call would hide which strategy assigns the target.
            // ReSharper disable once MergeConditionalExpression
            var matched = positions is null
                ? Same(properties, candidate.Values, locators[start])
                : positions.TryGetValue(candidate.Values, out target);

            if (!matched)
            {
                candidate.Dispose();
                exact = false;

                continue;
            }

            if (results[target] is not null)
            {
                candidate.Dispose();

                throw Invariant(ambiguous);
            }

            results[target] = candidate;
        }

        return exact;
    }

    private async ValueTask<GraphRelationalMutationRow?> ReadSingleLogicalAsync(
        GraphSourceDescriptor source,
        IReadOnlyDictionary<IProperty, object?> locator,
        CancellationToken cancellationToken
    )
    {
        GraphRelationalMutationRow? result = null;

        try
        {
            await foreach (var row in ReadRowsAsync(
                    source,
                    null,
                    null,
                    locator,
                    cancellationToken,
                    maximumRows: 2)

                // WHY: ReadRowsAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                if (result is not null)
                {
                    row.Dispose();

                    throw Invariant("A captured Host physical point has ambiguous logical source participation.");
                }

                result = row;
            }

            return result;
        }
        catch
        {
            result?.Dispose();

            throw;
        }
    }

    private static bool Same(
        IReadOnlyList<IProperty> properties,
        IReadOnlyDictionary<IProperty, object?> row,
        IReadOnlyDictionary<IProperty, object?> locator
    )
    {
        // WHY: Keep ordered index access to compare the locator coordinates in their key order.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < properties.Count; index++)
        {
            var property = properties[index];

            if (!property
                .GetKeyValueComparer()
                .Equals(row[property], locator[property]))
            {
                return false;
            }
        }

        return true;
    }

    private static IQueryable WhereAny(
        IQueryable root,
        IReadOnlyList<IReadOnlyDictionary<IProperty, object?>> locators,
        int start,
        int count
    )
    {
        var row = Expression.Parameter(root.ElementType, "nativeGraphLocators");
        if (LocatorSet(row, locators, start, count) is { } membership)
        {
            return GraphRelationalSourceQuery.Where(root, Expression.Lambda(membership, row));
        }

        Expression? predicate = null;

        for (var index = start; index < start + count; index++)
        {
            var claims = Claims(row, locators[index]);
            predicate = predicate is null
                ? claims
                : Expression.OrElse(predicate, claims);
        }

        return GraphRelationalSourceQuery.Where(
            root,
            Expression.Lambda(predicate ?? Expression.Constant(false), row));
    }

    private static void DisposeAll(
        GraphRelationalMutationRow?[] rows
    )
    {
        for (var index = 0; index < rows.Length; index++)
        {
            rows[index]
                ?.Dispose();

            rows[index] = null;
        }
    }
}
