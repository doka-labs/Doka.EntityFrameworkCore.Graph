using Address = Doka.EntityFrameworkCore.Graph.MySql.MySqlGraphNativeColumnFacts.Address;
using Column = Doka.EntityFrameworkCore.Graph.MySql.MySqlGraphNativeColumnFacts.Column;
using IndexFact = Doka.EntityFrameworkCore.Graph.MySql.MySqlGraphNativeIndexFacts.Row;

namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphNativeTableFacts
{
    internal sealed partial class Cache
    {
        private Dictionary<Address, Coordinate>? _sourceColumns;

        /// <summary>Reuses the width only for a matching physical address under this group's locks.</summary>
        internal int SourceWidth(
            Address address,
            CancellationToken cancellationToken
        )
        {
            _scope.Validate(cancellationToken);

            return !_invalidated && _sourceColumns?.TryGetValue(address, out var coordinate) is true
                ? coordinate.Width
                : 0;
        }

        /// <summary>Returns the complete ordered coordinate projection, or requests a fresh ordinary read.</summary>
        internal Column[]? SourceColumns(
            IReadOnlyList<Address> addresses,
            CancellationToken cancellationToken
        )
        {
            _scope.Validate(cancellationToken);
            if (_invalidated || _sourceColumns is null)
            {
                return null;
            }

            var result = new Column[addresses.Count];
            for (var index = 0; index < result.Length; index++)
            {
                if (!_sourceColumns.TryGetValue(addresses[index], out var column))
                {
                    return null;
                }

                result[index] = column.Facts;
            }

            return result;
        }

        // WHY: Keep dispatch, native observation ownership and exception-safe disposal in one
        // state machine. Only the result decoder needs to know the shape of the activity prefix.
        /// <summary>Shares the three source inventories only under this transaction's metadata locks.</summary>
        /// <returns>True only when this command also proved fresh range activity.</returns>
        internal async Task<bool> ObserveSourcesAsync(
            MySqlGraphJournalLease? journal,
            CancellationToken cancellationToken,
            GraphBinding? rangeBinding = null
        )
        {
            journal?.Validate(_scope);
            if (_tables is not null)
            {
                // WHY: A previously observed source retains its actual receipt. Ordinary per-table
                // qualification will fill any missing entries without replacing earlier evidence.
                return false;
            }

            var owner = new MySqlGraphNativeMetadataReader(_scope);
            owner.RequireTransaction();
            var facts = await _scope
                .GetRuntimeFactsAsync(cancellationToken)
                .ConfigureAwait(false);

            if (journal is null
                && !facts.IsMariaDb)
            {
                return false;
            }

            if (SourceLayout.Resolve(_scope.Binding.Descriptor, journal) is not { } mapping)
            {
                return false;
            }

            RequireCatalogProfile(facts);

            // WHY: Reentrant EF interceptors must not start another observation while either
            // the native reader or its wrapping EF reader is still owned by this scope.
            using var observation = _scope.BeginNativeScalarObservation(cancellationToken);
            var text = InventoryTextMapping(owner);
            var sql = InventorySql(mapping, owner, facts, journal is not null, rangeBinding is not null);
            RelationalDataReader? reader = null;
            Exception? failure = null;
            Dictionary<StoreObjectIdentifier, Observation> observed = new(3);

            Dictionary<StoreObjectIdentifier, List<IndexFact>> indexes = new(3);
            Dictionary<Address, Coordinate> columns = new(6);

            try
            {
                var result = await owner
                    .ReadAsync(sql, mapping.Parameters(text), cancellationToken)
                    .ConfigureAwait(false);

                reader = result.Reader;
                var data = MySqlGraphNativeMetadataReader.RequireNativeProjection(result.NativeReader);

                await ReadInventoryAsync(
                        data,
                        owner,
                        facts,
                        mapping,
                        observed,
                        indexes,
                        columns,
                        journal is null,
                        rangeBinding,
                        cancellationToken)
                    .ConfigureAwait(false);

                observation.RequireScalarCurrent(_scope, cancellationToken);
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            GraphReadCleanup.Throw(
                await owner
                    .DisposeAsync(reader, failure)
                    .ConfigureAwait(false));

            observation.RequireScalarCurrent(_scope, cancellationToken);
            journal?.Validate(_scope);

            if (observed.Count == 0)
            {
                return false;
            }

            PublishInventory(facts, observed, indexes, columns);

            return rangeBinding is not null;
        }

        private static RelationalTypeMapping InventoryTextMapping(
            MySqlGraphNativeMetadataReader owner
        ) => owner
                .Context
                .GetService<IRelationalTypeMappingSource>()
                .FindMapping(typeof(string))
            ?? throw Unqualified("Group qualification requires the existing text mapping.");

        private static string InventorySql(
            SourceLayout mapping,
            MySqlGraphNativeMetadataReader owner,
            MySqlGraphRuntimeFacts facts,
            bool protectedSources,
            bool rangeActivity
        )
        {
            var sql = mapping.Inventory(facts, protectedSources, owner.Context.GetService<ISqlGenerationHelper>());
            if (!rangeActivity)
            {
                return sql;
            }

            // WHY: Inspect the original transaction before the catalog result sets. A cached
            // inventory must never be treated as evidence of current session activity.
            return $"""
                {MySqlGraphRuntimeFacts.MariaDbTransactionStateSql};
                {sql}
                """;
        }

        /// <summary>Publishes the observed tables, indexes and source columns as this group's proofs.</summary>
        private void PublishInventory(
            MySqlGraphRuntimeFacts facts,
            Dictionary<StoreObjectIdentifier, Observation> observed,
            Dictionary<StoreObjectIdentifier, List<IndexFact>> indexes,
            Dictionary<Address, Coordinate> columns
        )
        {
            if (_invalidated || _tables is not null)
            {
                throw Unqualified("A group inventory requires a fresh forward metadata owner.");
            }

            // WHY: Publish all proofs only after the native reader and its EF owner completed.
            _indexes = indexes.ToDictionary(static pair => pair.Key, static pair => pair.Value.ToArray());
            _sourceColumns = columns;
            _tables = observed;
            _nativeCatalogQualified = true;
            facts.RetainProtectedEngines(observed.Keys);
        }

        private async Task ReadInventoryAsync(
            MySqlDataReader data,
            MySqlGraphNativeMetadataReader owner,
            MySqlGraphRuntimeFacts facts,
            SourceLayout mapping,
            Dictionary<StoreObjectIdentifier, Observation> observed,
            Dictionary<StoreObjectIdentifier, List<IndexFact>> indexes,
            Dictionary<Address, Coordinate> columns,
            bool allowFallback,
            GraphBinding? rangeBinding,
            CancellationToken cancellationToken
        )
        {
            if (rangeBinding is not null)
            {
                if (data.FieldCount != 2)
                {
                    throw Unqualified("The native transaction activity projection is incomplete.");
                }

                var state = await MySqlGraphRuntimeFacts
                    .ReadTransactionStateRowAsync(data, cancellationToken)
                    .ConfigureAwait(false);

                MySqlGraphWriteProtection.ValidateRangeState(_scope, rangeBinding, state, cancellationToken);
                if (!await data
                    .NextResultAsync(cancellationToken)
                    .ConfigureAwait(false))
                {
                    throw Unqualified("The protected source inventory is missing after the activity probe.");
                }
            }

            if (allowFallback && data.FieldCount == 1)
            {
                // WHY: A noncanonical or absent installation uses ordinary per-table diagnostics.
                // Do not publish any fact or bypass any physical read on this branch.
                if (!await data
                        .ReadAsync(cancellationToken)
                        .ConfigureAwait(false)
                    || data.GetInt32(0) != 0
                    || await data
                        .ReadAsync(cancellationToken)
                        .ConfigureAwait(false)
                    || await data
                        .NextResultAsync(cancellationToken)
                        .ConfigureAwait(false))
                {
                    throw Unqualified("The source preflight returned an unexpected result.");
                }

                return;
            }

            while (await data
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                owner.Validate(cancellationToken);

                if (data.FieldCount != 5
                    || observed.Count == 3
                    || CatalogRow(data, facts, true, out _) is not { } row
                    || !observed.TryAdd(row.Address, row))
                {
                    throw Unqualified("The protected group source inventory is ambiguous.");
                }

                RequirePermanent(row);

                if (!StringComparer.OrdinalIgnoreCase.Equals(row.Engine, "InnoDB"))
                {
                    throw Unqualified("The group source is not transactional InnoDB.");
                }
            }

            if (observed.Count != 3
                || !observed.ContainsKey(StoreObjectIdentifier.Table(mapping.InstanceTable, facts.Database))
                || !observed.ContainsKey(StoreObjectIdentifier.Table(mapping.NodeTable, facts.Database))
                || !observed.ContainsKey(StoreObjectIdentifier.Table(mapping.EdgeTable, facts.Database)))
            {
                throw Unqualified("The group source inventory does not match the protected mapping.");
            }

            await ReadSourceFactsAsync(data, facts, observed, indexes, columns, cancellationToken)
                .ConfigureAwait(false);
        }

        private async Task ReadSourceFactsAsync(
            MySqlDataReader data,
            MySqlGraphRuntimeFacts facts,
            Dictionary<StoreObjectIdentifier, Observation> tables,
            Dictionary<StoreObjectIdentifier, List<IndexFact>> indexes,
            Dictionary<Address, Coordinate> columns,
            CancellationToken cancellationToken
        )
        {
            if (!await data
                    .NextResultAsync(cancellationToken)
                    .ConfigureAwait(false)
                || data.FieldCount != 9)
            {
                throw Unqualified("The protected group index inventory is missing.");
            }

            // WHY: Only buffer facts here. The ordinary consumers charge each row when they qualify
            // the actual access path, including subsequent replays under this same metadata owner.
            while (await data
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                _scope.Validate(cancellationToken);
                var table = StoreObjectIdentifier.Table(data.GetString(8), facts.Database);
                if (!tables.ContainsKey(table))
                {
                    throw Unqualified("A group index belongs to an unexpected source.");
                }

                if (!indexes.TryGetValue(table, out var rows))
                {
                    rows = [];
                    indexes.Add(table, rows);
                }

                rows.Add(MySqlGraphNativeIndexFacts.IndexRow(data, facts.IsMariaDb));
            }

            if (indexes.Count != 3
                || !await data
                    .NextResultAsync(cancellationToken)
                    .ConfigureAwait(false)
                || data.FieldCount != 12)
            {
                throw Unqualified("The protected group source facts are incomplete.");
            }

            while (await data
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                _scope.Validate(cancellationToken);
                var address = new Address(null, data.GetString(0), data.GetString(10));

                // WHY: Only positive widths from the exact physical column can replace a separate
                // character-set lookup. A numeric key has no character set.
                var width = data.IsDBNull(11)
                    ? 0
                    : data.GetInt32(11);

                var coordinate = new Coordinate(MySqlGraphNativeColumnFacts.ReadColumn(data), width);
                if (!tables.ContainsKey(StoreObjectIdentifier.Table(address.Table, facts.Database))
                    || !columns.TryAdd(address, coordinate))
                {
                    throw Unqualified("The group coordinate inventory is ambiguous.");
                }
            }

            if (columns.Count != 6
                || await data
                    .NextResultAsync(cancellationToken)
                    .ConfigureAwait(false))
            {
                throw Unqualified("The protected group coordinate inventory is not exact.");
            }
        }

        private readonly record struct Coordinate(
            Column Facts,
            int Width
        );
    }
}
