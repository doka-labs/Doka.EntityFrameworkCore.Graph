namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphNativeTableFacts
{
    internal sealed partial class Cache
    {
        /// <summary>Observes the three source objects under the journal's existing metadata locks.</summary>
        internal async Task ObserveJournalSourcesAsync(
            MySqlGraphJournalLease journal,
            CancellationToken cancellationToken
        )
        {
            journal.Validate(_scope);
            if (_tables is not null)
            {
                // WHY: A previously observed source retains its actual receipt. Ordinary per-table
                // qualification will fill any missing entries without replacing earlier evidence.
                return;
            }

            var owner = new MySqlGraphNativeMetadataReader(_scope);
            owner.RequireTransaction();
            var facts = await _scope
                .GetRuntimeFactsAsync(cancellationToken)
                .ConfigureAwait(false);

            RequireCatalogProfile(facts);

            // WHY: Reentrant EF interceptors must not start another observation while either
            // the native reader or its wrapping EF reader is still owned by this scope.
            using var observation = _scope.BeginNativeScalarObservation(cancellationToken);
            var mapping = journal.Definition;
            var text = owner
                    .Context
                    .GetService<IRelationalTypeMappingSource>()
                    .FindMapping(typeof(string))
                ?? throw Unqualified("Journal qualification requires the existing text mapping.");

            var temporary = facts.Capabilities.HasTemporaryStatusColumn
                ? "TEMPORARY"
                : "NULL AS TEMPORARY";

            // WHY: Admission holds all three metadata locks before this read. Observe every matching
            // object, including shadows. Filtering by engine or kind could hide an ambiguous address.
            var sql = $$"""
                SELECT TABLE_SCHEMA, TABLE_NAME, TABLE_TYPE, {{temporary}}, ENGINE
                FROM information_schema.TABLES
                WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME IN (@instanceTable, @nodeTable, @edgeTable)
                """;

            RelationalDataReader? reader = null;
            Exception? failure = null;
            Dictionary<StoreObjectIdentifier, Observation> observed = new(3);

            try
            {
                var result = await owner
                    .ReadAsync(
                        sql,
                        [
                            new MySqlGraphParameter("instanceTable", text, mapping.InstanceTable, false),
                            new MySqlGraphParameter("nodeTable", text, mapping.NodeTable, false),
                            new MySqlGraphParameter("edgeTable", text, mapping.EdgeTable, false),
                        ],
                        cancellationToken)
                    .ConfigureAwait(false);

                reader = result.Reader;
                var data = MySqlGraphNativeMetadataReader.RequireNativeProjection(result.NativeReader);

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
                        throw Unqualified("The protected journal source inventory is ambiguous.");
                    }

                    RequirePermanent(row);

                    if (!StringComparer.OrdinalIgnoreCase.Equals(row.Engine, "InnoDB"))
                    {
                        throw Unqualified("The journal source is not transactional InnoDB.");
                    }
                }

                if (observed.Count != 3
                    || await data
                        .NextResultAsync(cancellationToken)
                        .ConfigureAwait(false)
                    || !observed.ContainsKey(StoreObjectIdentifier.Table(mapping.InstanceTable, facts.Database))
                    || !observed.ContainsKey(StoreObjectIdentifier.Table(mapping.NodeTable, facts.Database))
                    || !observed.ContainsKey(StoreObjectIdentifier.Table(mapping.EdgeTable, facts.Database)))
                {
                    throw Unqualified("The journal source inventory does not match the protected mapping.");
                }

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
            journal.Validate(_scope);

            if (_invalidated || _tables is not null)
            {
                throw Unqualified("A journal inventory requires a fresh forward metadata owner.");
            }

            // WHY: Publish both proofs only after the native reader and its EF owner completed.
            _tables = observed;
            _nativeCatalogQualified = true;
            facts.RetainJournalEngines(journal, _scope);
        }
    }
}
