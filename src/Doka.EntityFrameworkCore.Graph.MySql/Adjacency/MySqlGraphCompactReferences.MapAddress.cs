namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphCompactReferences
{
    /// <summary>Retains one qualified map address; it conveys neither map existence nor write permission.</summary>
    internal sealed class MapAddress
    {
        // WHY: The field keyword would drop readonly; a get-only class property gets a mutable backing field.
        // ReSharper disable once ReplaceWithFieldKeyword
        private readonly Dictionary<IProperty, object?> _witness;

        private CurrentOriginalWitness? _current;

        // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
        // ADO.NET exchange them as object.
        public MapAddress(
            MySqlGraphMutationTable table,
            Dictionary<IProperty, object?> identity,
            Dictionary<IProperty, object?> witness,
            IProperty[] qualification,
            string generated
        )
        {
            _witness = witness;
            Table = table;
            Identity = identity;
            Qualification = qualification;
            Generated = generated;
        }

        internal MySqlGraphMutationTable Table { get; }
        internal Dictionary<IProperty, object?> Identity { get; }

        internal Dictionary<IProperty, object?> Witness => _current is null
            ? _witness
            : throw Invariant("A current native address does not expose decoded physical witness values.");

        internal IProperty[] Qualification { get; }
        private string Generated { get; }

        internal MySqlGraphNativeReadDependency.RowInputs CurrentInputs => (_current
            ?? throw Invariant("The map address has no genuine current source inputs.")).Inputs;

        // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
        // ADO.NET exchange them as object.
        internal static MapAddress FromCurrentOriginal(
            MySqlGraphMutationTable table,
            Dictionary<IProperty, object?> identity,
            IProperty[] qualification,
            MySqlGraphWriteProtection.MaintenanceScope scope,
            ulong generation,
            MySqlGraphWriteProtection.CurrentPage page,
            object?[] row,
            GraphAdjacencyOriginalDescriptor decoder
        ) => new(table, identity, [], qualification, "Original")
        {
            _current = new CurrentOriginalWitness(scope, generation, page, row, decoder),
        };

        internal void RequireCurrent() => _current?.RequireCurrent();

        internal string Match(
            List<MySqlGraphParameter> parameters,
            string? alias = null
        ) => _current is { } current
            ? current.Match(
                Table,
                Identity,
                parameters,
                alias
                ?? throw Invariant("A native map correlation requires its actual table alias."),
                indexed: false)
            : $$"""
            {{Table.Match(Identity, parameters, alias)}} AND {{Table.Match(Witness, parameters, alias)}}
            """;

        internal IQueryable<ulong> CurrentQuery()
        {
            var current = _current ?? throw Invariant("A model map address has no native current query.");
            current.RequireCurrent();
            var protection = current.Protection;
            List<MySqlGraphParameter> parameters = [];
            var predicate = current.Match(Table, Identity, parameters, "p", indexed: true);

            var sqlRootLiteralSql = MySqlGraphSourceQuery.SqlRootLiteral(
                MySqlGraphWriterSourceQuery
                    .SelectSql(Table, Table.Properties)
                    .ToString());

            var predicateSql = predicate;
            var sql = $$"""
                {{sqlRootLiteralSql}} WHERE {{predicateSql}} LOCK IN SHARE MODE
                """;

            var root = MySqlGraphSourceQuery.SqlRoot(
                protection.Binding.Context,
                Table.Metadata,
                sql,
                MySqlGraphSourceQuery.NativeParameters(protection.Frame.Lease, parameters));

            var row = Expression.Parameter(root.ElementType, "currentOriginalMap");

            return MySqlGraphSourceQuery.Select<ulong>(
                root,
                Expression.Lambda(MySqlGraphProjection.Property(row, Table.Property(Generated)), row));
        }

        private sealed class CurrentOriginalWitness
        {
            private readonly GraphAdjacencyOriginalDescriptor _decoder;
            private readonly ulong _generation;
            private readonly MySqlGraphWriteProtection.CurrentPage _page;
            private readonly object?[] _row;
            private readonly MySqlGraphWriteProtection.MaintenanceScope _scope;

            // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange
            // them as object.
            public CurrentOriginalWitness(
                MySqlGraphWriteProtection.MaintenanceScope scope,
                ulong generation,
                MySqlGraphWriteProtection.CurrentPage page,
                object?[] row,
                GraphAdjacencyOriginalDescriptor decoder
            )
            {
                _scope = scope;
                _generation = generation;
                _page = page;
                _row = row;
                _decoder = decoder;
                Inputs = page.NativeInputs(row);
            }

            internal MySqlGraphWriteProtection Protection => _scope.Protection;
            internal MySqlGraphNativeReadDependency.RowInputs Inputs { get; }

            internal void RequireCurrent()
            {
                _page.RequireRow(_scope, _row);
                Protection.GenerationState.RequireGeneration(_generation);
                Inputs.RequireCurrent(Protection.Frame, Protection.Descriptor);
            }

            // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core
            // and ADO.NET exchange them as object.
            internal string Match(
                MySqlGraphMutationTable target,
                Dictionary<IProperty, object?> identity,
                List<MySqlGraphParameter> parameters,
                string alias,
                bool indexed
            )
            {
                RequireCurrent();
                var source = new MySqlGraphMutationTable(
                    _page.Source.Metadata,
                    Protection.Binding.Context.GetService<ISqlGenerationHelper>());

                var primary = _page.Source.Metadata.FindPrimaryKey()
                        ?.Properties
                    ?? throw Invariant("A current original map lost its complete source primary key.");

                var uses = primary
                    .Select((property, index) => (index, property))
                    .ToArray();

                var sourceAlias = StringComparer.OrdinalIgnoreCase.Equals(alias, "currentOriginal")
                    ? "currentOriginalSource"
                    : "currentOriginal";

                var mapped = indexed
                    ? target.MatchSqlRoot(identity, parameters, alias)
                    : target.Match(identity, parameters, alias);

                var point = indexed
                    ? MySqlGraphSourceQuery.NativeInputSqlRootPredicate(source, sourceAlias, Inputs, uses, parameters)
                    : MySqlGraphSourceQuery.NativeInputPredicate(source, sourceAlias, Inputs, uses, parameters);

                var equality = new string[_decoder.WitnessTuple.Count];

                for (var index = 0; index < equality.Length; index++)
                {
                    var pair = $$"""
                        ({{
                            target.Column(_decoder.WitnessTuple[index].Metadata, alias)
                        }} <=> {{
                            source.Column(_decoder.ScopedPrincipalTuple[index].Metadata, sourceAlias)
                        }})
                        """;

                    equality[index] = indexed
                        ? MySqlGraphSourceQuery.SqlRootLiteral(pair)
                        : pair;
                }

                var from = $$"""{{source.Address}} AS `{{sourceAlias}}`""";

                return $$"""
                    {{mapped}} AND EXISTS (SELECT 1 FROM {{
                        (indexed
                            ? MySqlGraphSourceQuery.SqlRootLiteral(from)
                            : from)
                    }} WHERE {{point}} AND
                     {{string.Join(" AND ", equality)}} LOCK IN SHARE MODE)
                    """;
            }
        }
    }
}
