namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class GraphRelationalDbMutationStore
{
    private async Task PrepareBeforeAsync(
        GraphRelationalMutationRow row,
        CancellationToken cancellationToken,
        bool deleting = false
    )
    {
        await _dialect
            .ProtectRowAsync(Lease, row, deleting, cancellationToken)
            .ConfigureAwait(false);

        if (row.Source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode or GraphSourceKind.Edge
            && Binding.Descriptor.Sources.Any(source => ReferenceEquals(source, row.Source)))
        {
            await GraphRelationalMutationRows
                .CaptureKeysAsync(this, row, cancellationToken)
                .ConfigureAwait(false);

            if (Binding.Descriptor.Adjacency is not null)
            {
                if (deleting)
                {
                    await GraphRelationalAdjacencyState
                        .PrepareDeleteAsync(this, row, cancellationToken)
                        .ConfigureAwait(false);
                }
                else
                {
                    await GraphRelationalAdjacencyState
                        .PrepareAsync(this, row, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }
    }

    private void RequireProtection()
    {
        if (!_protected)
        {
            throw Invariant("Native effects require this original frame's protection and rollback marker.");
        }
    }

    private async Task CaptureBeforeAsync(
        GraphSourceDescriptor source,
        IReadOnlyDictionary<IProperty, object?> locator,
        IReadOnlyDictionary<IProperty, object?>? values,
        CancellationToken cancellationToken
    )
    {
        if (_owner._databaseImageMode)
        {
            RequireImageColumns(source.Metadata, values?.Keys);

            return;
        }

        var existing = await FindBeforeAsync(source, locator, cancellationToken)
            .ConfigureAwait(false);

        if (existing is not null)
        {
            existing.IncludeUnchangedFields(Table(source), values);

            return;
        }

        RecordBefore(new BeforeImage(source, locator, values, Execution));
    }

    private async Task CaptureWriteBeforeAsync(
        GraphRelationalMutationRow row,
        IReadOnlyDictionary<IProperty, object?> locator,
        IReadOnlyList<IProperty> writes,
        CancellationToken cancellationToken
    )
    {
        if (_owner._databaseImageMode)
        {
            RequireImageColumns(row.Source.Metadata, writes);

            return;
        }

        if (writes.All(property => row.Values.ContainsKey(property)))
        {
            await CaptureBeforeAsync(row.Source, locator, row.Values, cancellationToken)
                .ConfigureAwait(false);

            return;
        }

        using var expanded = await ReadPhysicalRowAsync(row.Source.Metadata, locator, cancellationToken, writes)
                .ConfigureAwait(false)
            ?? throw Invariant("A protected write lost its actual original row before snapshot enrichment.");

        await CaptureBeforeAsync(row.Source, locator, expanded.Values, cancellationToken)
            .ConfigureAwait(false);
    }

    private async ValueTask<BeforeImage?> FindBeforeAsync(
        GraphSourceDescriptor source,
        IReadOnlyDictionary<IProperty, object?> locator,
        CancellationToken cancellationToken
    )
    {
        var table = Table(source);
        var sql = Binding.Context.GetService<ISqlGenerationHelper>();

        var hash = PhysicalHash(table, locator);

        if (!_beforeBuckets.TryGetValue((table.Store, hash), out var bucket))
        {
            return null;
        }

        // WHY: Compare indexed before-images using their physical stores and complete native locator domains.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < bucket.Count; index++)
        {
            var previous = bucket[index];
            var previousTable = Table(previous.Source);

            if (previousTable.Store != table.Store
                || previous.Locator.Count != locator.Count)
            {
                continue;
            }

            var command = Lease.CreateCommand(string.Empty, cancellationToken);
            await using var commandDisposal = command.ConfigureAwait(false);
            var current = table.Match(command, locator);
            var parts = new List<string>(previous.Locator.Count);

            foreach (var pair in previous.Locator)
            {
                var columnName = pair.Key.GetColumnName(previousTable.Store);
                var counterpart = table.Locator.SingleOrDefault(property => property.GetColumnName(table.Store)
                        == columnName)
                    ?? throw Invariant("Physical aliases disagree on their complete primary locator.");

                var name = "before" + command.Parameters.Count.ToString(CultureInfo.InvariantCulture);
                command.Parameters.Add(
                    pair
                        .Key
                        .GetRelationalTypeMapping()
                        .CreateParameter(
                            command,
                            name,
                            pair.Value,
                            false));

                parts.Add($$"""{{table.Column(counterpart)}} = {{sql.GenerateParameterName(name)}}""");
            }

            command.CommandText = $$"""
                SELECT CASE WHEN EXISTS (SELECT 1
                FROM {{table.Address}}
                WHERE ({{current}})
                AND ({{string.Join(" AND ", parts)}}))
                THEN 1
                ELSE 0 END
                """;

            var result = await command
                .ExecuteScalarAsync(cancellationToken)
                .ConfigureAwait(false);

            Validate(cancellationToken);

            if (result is not null and not DBNull
                && Convert.ToInt64(result, CultureInfo.InvariantCulture) == 1)
            {
                return previous;
            }
        }

        return null;
    }

    private static int PhysicalHash(
        GraphRelationalMutationTable table,
        IReadOnlyDictionary<IProperty, object?> locator
    )
    {
        var hash = new HashCode();

        // WHY: Bind each indexed locator property through its native mapping before constructing the identity hash.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < table.Locator.Count; index++)
        {
            var property = table.Locator[index];
            var model = locator[property];
            var mapping = property.GetRelationalTypeMapping();
            var provider = mapping.Converter is { } converter
                ? converter.ConvertToProvider(model)
                : model;

            hash.Add(property.GetColumnName(table.Store), StringComparer.Ordinal);
            hash.Add(
                provider is null
                    ? 0
                    : property
                        .GetProviderValueComparer()
                        .GetHashCode(provider));
        }

        // WHY: This indexes detached stored coordinate witnesses, not caller aliases. A matching
        // bucket still requires native physical equality; hashes never grant row identity.
        return hash.ToHashCode();
    }

    private void RecordBefore(
        BeforeImage image
    )
    {
        (StoreObjectIdentifier Store, int Hash) key = default;
        var createdBucket = false;
        var bucketAdded = false;
        var listAdded = false;
        List<BeforeImage>? bucket = null;

        try
        {
            var table = Table(image.Source);
            key = (table.Store, PhysicalHash(table, image.Locator));

            if (!_beforeBuckets.TryGetValue(key, out bucket))
            {
                Execution.Retain(2);

                try
                {
                    bucket = [];
                    _beforeBuckets.Add(key, bucket);
                    _owner._beforeBucketReservations += 2;
                    createdBucket = true;
                }
                catch
                {
                    Execution.Release(2);

                    throw;
                }
            }

            Execution.Retain(1);

            try
            {
                (bucket ?? throw Invariant("A history index lost its owned bucket.")).Add(image);
                _owner._beforeBucketReservations++;
                bucketAdded = true;
            }
            catch
            {
                Execution.Release(1);

                throw;
            }

            Execution.Retain(1);

            try
            {
                _before.Add(image);
                listAdded = true;
            }
            catch
            {
                Execution.Release(1);

                throw;
            }
        }
        catch
        {
            if (listAdded)
            {
                _before.RemoveAt(_before.Count - 1);
                Execution.Release(1);
            }

            if (bucketAdded)
            {
                var ownedBucket = bucket ?? throw Invariant("A recorded history bucket lost its actual owner.");
                ownedBucket.RemoveAt(ownedBucket.Count - 1);
                _owner._beforeBucketReservations--;
                Execution.Release(1);
            }

            if (createdBucket)
            {
                _beforeBuckets.Remove(key);
                _owner._beforeBucketReservations -= 2;
                Execution.Release(2);
            }

            image.Dispose();

            throw;
        }
    }

    private ValueTask<bool> VerifyBeforeAsync(
        BeforeImage image,
        CancellationToken cleanupCancellationToken
    ) => PhysicalMatchAsync(image.Source, image.Locator, image.Values, true, cleanupCancellationToken);

    private async ValueTask<bool> PhysicalMatchAsync(
        GraphSourceDescriptor source,
        IReadOnlyDictionary<IProperty, object?> locator,
        IReadOnlyDictionary<IProperty, object?>? values,
        bool cleanup,
        CancellationToken cancellationToken
    )
    {
        var table = Table(source);
        var command = cleanup
            ? Lease.CreateCleanupCommand(string.Empty, cancellationToken)
            : Lease.CreateCommand(string.Empty, cancellationToken);

        await using var commandDisposal = command.ConfigureAwait(false);

        var address = table.Match(command, locator);
        var predicate = values is null
            ? address
            : $$"""({{address}}) AND ({{table.Match(command, values)}})""";

        command.CommandText = $$"""
            SELECT CASE WHEN EXISTS (SELECT 1
            FROM {{table.Address}}
            WHERE {{predicate}})
            THEN 1
            ELSE 0 END
            """;

        var value = await command
            .ExecuteScalarAsync(cancellationToken)
            .ConfigureAwait(false);

        Lease.ValidateWitness(cancellationToken);
        var present = value is not null and not DBNull && Convert.ToInt64(value, CultureInfo.InvariantCulture) == 1;

        return values is null && cleanup
            ? !present
            : present;
    }
}
