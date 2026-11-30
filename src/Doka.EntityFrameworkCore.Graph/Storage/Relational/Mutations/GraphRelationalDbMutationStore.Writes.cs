namespace Doka.EntityFrameworkCore.Graph;

// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
internal sealed partial class GraphRelationalDbMutationStore
{
    internal override async ValueTask<bool> MatchAsync(
        GraphRelationalMutationRow row,
        IReadOnlyDictionary<IProperty, object?> claims,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);
        RequireSource(row.Source);
        var table = Table(row.Source);
        var command = Lease.CreateCommand(string.Empty, cancellationToken);
        await using var commandDisposal = command.ConfigureAwait(false);
        var address = table.Match(command, table.AddressValues(row));
        var desired = table.Match(command, claims);
        command.CommandText = $$"""
            SELECT CASE WHEN EXISTS (SELECT 1
            FROM {{table.Address}}
            WHERE ({{address}})
            AND ({{desired}}))
            THEN 1
            ELSE 0 END
            """;

        var result = await command
            .ExecuteScalarAsync(cancellationToken)
            .ConfigureAwait(false);

        Validate(cancellationToken);

        return result is not null and not DBNull && Convert.ToInt64(result, CultureInfo.InvariantCulture) == 1;
    }

    internal override async ValueTask<IReadOnlyDictionary<IProperty, object?>> InsertAsync(
        GraphSourceDescriptor source,
        IReadOnlyDictionary<IProperty, object?> values,
        IReadOnlyList<IProperty> returningProperties,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);
        RequireSource(source);
        RequireProtection();
        if (source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode or GraphSourceKind.Edge
            && Binding.Descriptor.Sources.Any(actual => ReferenceEquals(actual, source))
            && Binding.Descriptor.Adjacency is not null)
        {
            await GraphRelationalAdjacencyState
                .PrepareInsertAsync(this, cancellationToken)
                .ConfigureAwait(false);
        }

        var table = Table(source);
        var returning = table
            .Locator
            .Concat(returningProperties)
            .Distinct()
            .ToArray();

        var command = Lease.CreateCommand(string.Empty, cancellationToken);
        await using var commandDisposal = command.ConfigureAwait(false);
        var columns = new List<string>(values.Count);
        var slots = new List<string>(values.Count);

        foreach (var pair in values)
        {
            columns.Add(table.Column(pair.Key));
            slots.Add(table.Bind(command, pair.Key, pair.Value));
        }

        var outputColumns = new (string Column, string StoreType)[returning.Length];

        for (var index = 0; index < returning.Length; index++)
        {
            var property = returning[index];
            var declaration = property.GetRelationalTypeMapping()
                .StoreType;

            if (_dialect.RequiresPhysicalOutputDomain)
            {
                var facts = await _session
                    .CapturePhysicalCoordinateAsync(
                        Binding.Descriptor,
                        property,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (facts.Value.ProviderClrType == typeof(string)
                    && facts.Value.Collation is null)
                {
                    throw new GraphQueryException(
                        GraphQueryFailureReason.QualificationUndetermined,
                        "Native generated text output requires the actual physical collation and codepage.");
                }

                // WHY: OUTPUT INTO variables otherwise inherit the database default codepage.
                // A qualified physical varchar can contain values that that unrelated default loses.
                declaration = $$"""
                    {{_dialect.ImageColumnType(facts.Value)}}{{
                        ReadPlatform.WorkspaceDialect.CollationSql(
                            facts.Value,
                            Binding.Context.GetService<ISqlGenerationHelper>())
                    }}
                    """;
            }

            outputColumns[index] = (table.Column(property), declaration);
        }

        command.CommandText = _dialect.InsertReturningSql(table.Address, columns, slots, outputColumns);
        await EnsureMarkerAsync(cancellationToken)
            .ConfigureAwait(false);

        _boundary.BeforeEffect();
        UnverifiedDispatch = true;
        var output = new Dictionary<IProperty, object?>(returning.Length);

        var reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        await using (reader.ConfigureAwait(false))
        {
            if (reader.FieldCount != returning.Length
                || !await reader
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false))
            {
                throw Invariant("A native generated insertion omitted its complete requested output.");
            }

            for (var index = 0; index < returning.Length; index++)
            {
                output.Add(returning[index], GraphRelationalMappedReader.ReadValue(reader, index, returning[index]));
            }

            if (await reader
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false)
                || await reader
                    .NextResultAsync(cancellationToken)
                    .ConfigureAwait(false))
            {
                throw Invariant("One native insertion returned multiple or unexpected physical outputs.");
            }
        }

        Validate(cancellationToken);
        var locator = table.Locator.ToDictionary(property => property, property => output[property]);
        await CaptureBeforeAsync(source, locator, null, cancellationToken)
            .ConfigureAwait(false);

        UnverifiedDispatch = false;

        // WHY: RETURNING/OUTPUT can precede an AFTER trigger. Validate the actual stored locator
        // before publishing a reference; a moved or removed identity is not a usable insertion receipt.
        if (!await PhysicalMatchAsync(source, locator, null, false, cancellationToken)
            .ConfigureAwait(false))
        {
            throw Invariant("The inserted native output does not identify its actual stored physical row.");
        }

        return output;
    }

    internal override async ValueTask<int> UpdateAsync(
        GraphRelationalMutationRow row,
        IReadOnlyDictionary<IProperty, object?> values,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);
        RequireSource(row.Source);
        RequireProtection();

        if (values.Count == 0)
        {
            return 0;
        }

        await PrepareBeforeAsync(row, cancellationToken)
            .ConfigureAwait(false);

        var table = Table(row.Source);
        var locator = table.AddressValues(row);
        await CaptureWriteBeforeAsync(row, locator, values.Keys.ToArray(), cancellationToken)
            .ConfigureAwait(false);

        var command = Lease.CreateCommand(string.Empty, cancellationToken);
        await using var commandDisposal = command.ConfigureAwait(false);
        var assignments = new List<string>(values.Count);

        // WHY: Bind dictionary values to native parameters while constructing the corresponding assignment clauses.
        // ReSharper disable once LoopCanBeConvertedToQuery
        foreach (var pair in values)
        {
            assignments.Add(
                $$"""
                {{table.Column(pair.Key)}} = {{table.Bind(command, pair.Key, pair.Value)}}
                """);
        }

        command.CommandText = _dialect.UpdateCountSql(
            table.Address,
            string.Join(", ", assignments),
            table.Match(command, locator));

        return await ExecuteEffectCountAsync(command, cancellationToken)
            .ConfigureAwait(false);
    }

    internal override async ValueTask<int> DeleteAsync(
        GraphRelationalMutationRow row,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);
        RequireSource(row.Source);
        RequireProtection();
        await PrepareBeforeAsync(row, cancellationToken, deleting: true)
            .ConfigureAwait(false);

        await GraphRelationalVersions
            .PrepareDeleteAsync(this, row, cancellationToken)
            .ConfigureAwait(false);

        var table = Table(row.Source);
        var locator = table.AddressValues(row);
        await CaptureBeforeAsync(row.Source, locator, row.Values, cancellationToken)
            .ConfigureAwait(false);

        var command = Lease.CreateCommand(string.Empty, cancellationToken);
        await using var commandDisposal = command.ConfigureAwait(false);
        command.CommandText = _dialect.DeleteCountSql(table.Address, table.Match(command, locator));

        return await ExecuteEffectCountAsync(command, cancellationToken)
            .ConfigureAwait(false);
    }

    private async ValueTask<int> ExecuteEffectCountAsync(
        DbCommand command,
        CancellationToken cancellationToken
    )
    {
        await EnsureMarkerAsync(cancellationToken)
            .ConfigureAwait(false);

        _boundary.BeforeEffect();
        UnverifiedDispatch = true;
        var count = 0;
        var reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        await using (reader.ConfigureAwait(false))
        {
            if (reader.FieldCount != 1)
            {
                throw Invariant("A native mutation changed its qualified affected-row output layout.");
            }

// WHY: The reader is not sequential, so ReadAsync has the row in memory and the synchronous getter does not block; the
// async overload would only add a state machine per cell.
// https://learn.microsoft.com/dotnet/api/system.data.common.dbdatareader.isdbnullasync

            if (_dialect.HasScalarAffectedCount)
            {
                if (!await reader
                        .ReadAsync(cancellationToken)
                        .ConfigureAwait(false)
                    || reader.IsDBNull(0))
                {
                    throw Invariant("A native mutation omitted its actual affected-row count.");
                }

                count = checked((int)Convert.ToInt64(reader.GetValue(0), CultureInfo.InvariantCulture));

                if (count < 0
                    || await reader
                        .ReadAsync(cancellationToken)
                        .ConfigureAwait(false))
                {
                    throw Invariant("A native mutation returned an invalid affected-row count.");
                }
            }
            else
            {
                while (await reader
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false))
                {
                    count = checked(count + 1);
                    Validate(cancellationToken);
                }
            }

            if (await reader
                .NextResultAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw Invariant("A native mutation returned an unexpected result after its affected-row output.");
            }
        }

        Validate(cancellationToken);
        UnverifiedDispatch = false;

        return count;
    }

    private async ValueTask PrepareBeforeAsync(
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

    private async ValueTask CaptureBeforeAsync(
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

    private async ValueTask CaptureWriteBeforeAsync(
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

    private sealed class BeforeImage : IDisposable
    {
        private readonly GraphExecutionScope _execution;
        private readonly Dictionary<IProperty, object?>? _values;
        private bool _disposed;
        private long _reserved;

        // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
        // ADO.NET exchange them as object.
        internal BeforeImage(
            GraphSourceDescriptor source,
            IReadOnlyDictionary<IProperty, object?> locator,
            IReadOnlyDictionary<IProperty, object?>? values,
            GraphExecutionScope execution
        )
        {
            Source = source;
            _execution = execution;
            _reserved = locator.Count + (values?.Count ?? 0) + 1L;
            execution.Retain(_reserved);

            try
            {
                Locator = locator.ToDictionary(
                    pair => pair.Key,
                    pair => GraphRelationalProjection.Snapshot(pair.Key, pair.Value));

                _values = values?.ToDictionary(
                    pair => pair.Key,
                    pair => GraphRelationalProjection.Snapshot(pair.Key, pair.Value));
            }
            catch
            {
                execution.Release(_reserved);

                throw;
            }
        }

        internal GraphSourceDescriptor Source { get; }
        internal Dictionary<IProperty, object?> Locator { get; }
        internal IReadOnlyDictionary<IProperty, object?>? Values => _values;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _execution.Release(_reserved);
        }

        // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
        // ADO.NET exchange them as object.
        internal void IncludeUnchangedFields(
            GraphRelationalMutationTable incoming,
            IReadOnlyDictionary<IProperty, object?>? values
        )
        {
            if (_values is null
                || values is null)
            {
                return;
            }

            var original = StoreObjectIdentifier.Create(Source.Metadata, StoreObjectType.Table)
                ?? throw Invariant("An original before-image lost its physical table.");

            foreach (var pair in values)
            {
                if (_values.ContainsKey(pair.Key))
                {
                    continue;
                }

                var column = pair.Key.GetColumnName(incoming.Store);
                var counterpart = Source
                        .Metadata
                        .GetProperties()
                        .SingleOrDefault(property =>
                            property.GetColumnName(original) == column)
                    ?? throw Invariant("A physical before-image alias lost a selected scalar counterpart.");

                if (_values.ContainsKey(counterpart))
                {
                    continue;
                }

                _execution.Retain(1);

                try
                {
                    var model = pair.Value;

                    if (counterpart.ClrType != pair.Key.ClrType)
                    {
                        var from = pair.Key.GetRelationalTypeMapping();
                        var to = counterpart.GetRelationalTypeMapping();
                        var provider = from.Converter is { } codec
                            ? codec.ConvertToProvider(model)
                            : model;

                        model = to.Converter is { } target
                            ? target.ConvertFromProvider(provider)
                            : provider;
                    }

                    _values.Add(counterpart, GraphRelationalProjection.Snapshot(counterpart, model));
                    _reserved++;
                }
                catch
                {
                    _execution.Release(1);

                    throw;
                }
            }
        }
    }
}
