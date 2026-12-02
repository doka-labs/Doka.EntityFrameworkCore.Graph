namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Binds consumed native prefix evidence to its actual table, frame and parameter snapshots.</summary>
internal sealed partial class MySqlGraphNativeProtectionRead
{
    // WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core
    // and ADO.NET accept them only as object.
    /// <summary>Replays exact native prefix operands under their original completed read and frame.</summary>
    internal sealed class Prefix
    {
        private readonly Dictionary<IProperty, object?>? _alternative;
        private readonly MySqlGraphNativeProtectionRead _origin;
        private readonly Dictionary<IProperty, object?> _values;

        private Prefix(
            MySqlGraphNativeProtectionRead origin,
            Dictionary<IProperty, object?> values,
            Dictionary<IProperty, object?>? alternative
        )
        {
            _origin = origin;
            _values = values;
            _alternative = alternative;
        }

        internal static Prefix Capture(
            MySqlGraphNativeProtectionRead origin,
            MySqlGraphCommandExecutionObservation.Producer producer,
            DbCommand command,
            DbDataReader reader
        )
        {
            origin.RequirePendingTable(origin._scope, origin._table);

            if (origin._reader is not { } owner
                || origin._nativeReader is null
                || !ReferenceEquals(owner.DbCommand, command)
                || !ReferenceEquals(owner.DbDataReader, reader)
                || origin._prefixBindings is not { } bindings)
            {
                throw Invariant("The retained native prefix requires its exact actual reader and mapped slots.");
            }

            var values = CaptureBindings(bindings, producer, command, reader);
            var alternative = origin._alternativePrefixBindings is { } alternativeBindings
                ? CaptureBindings(alternativeBindings, producer, command, reader)
                : null;

            origin.RequirePendingTable(origin._scope, origin._table);

            return new Prefix(origin, values, alternative);
        }

        private static Dictionary<IProperty, object?> CaptureBindings(
            Dictionary<IProperty, string?> bindings,
            MySqlGraphCommandExecutionObservation.Producer producer,
            DbCommand command,
            DbDataReader reader
        )
        {
            var values = new Dictionary<IProperty, object?>(bindings.Count);

            foreach (var (property, name) in bindings)
            {
                // WHY: A model-null predicate has no input. A converted native NULL still
                // owns a nonnull replay operand, preserving its original equality predicate.
                values.Add(
                    property,
                    name is null
                        ? null
                        : producer.CaptureProtectionInput(
                            command,
                            reader,
                            $$"""@{{name}}""",
                            property.GetRelationalTypeMapping()));
            }

            return values;
        }

        /// <summary>Requires the original completed read on the same mapped table and native epoch.</summary>
        internal void RequireCurrent(
            MySqlGraphMutationScope scope,
            MySqlGraphMutationTable table
        )
        {
            _origin.RequireCompletedTable(scope, table);

            if (_origin._completion is not CompletionState.LocatorCompleted)
            {
                throw Invariant("The native prefix requires its original successful locator completion.");
            }
        }

        /// <summary>Retains only the original primary branch without changing its native inputs.</summary>
        internal Prefix Primary(
            MySqlGraphMutationScope scope,
            MySqlGraphMutationTable table
        )
        {
            RequireCurrent(scope, table);

            return new Prefix(_origin, Snapshot(_values), null);
        }

        /// <summary>Retains only the actual original alternative branch of an undirected native prefix.</summary>
        internal Prefix Alternative(
            MySqlGraphMutationScope scope,
            MySqlGraphMutationTable table
        )
        {
            RequireCurrent(scope, table);

            return _alternative is { } alternative
                ? new Prefix(_origin, Snapshot(alternative), null)
                : throw Invariant("The acquired native prefix has no original alternative branch.");
        }

        /// <summary>Detaches one genuine branch for conjunction with additional qualified mapped operands.</summary>
        internal IReadOnlyDictionary<IProperty, object?> BindValues(
            MySqlGraphMutationScope scope,
            MySqlGraphMutationTable table
        )
        {
            RequireCurrent(scope, table);

            if (_alternative is not null)
            {
                throw Invariant("Native bound values require one explicit original prefix branch.");
            }

            return new ReadOnlyDictionary<IProperty, object?>(Snapshot(_values));
        }

        /// <summary>Replays one actual completed bound input as a complete point's predicate coordinate.</summary>
        internal MySqlGraphParameter PointParameter(
            MySqlGraphMutationScope scope,
            MySqlGraphMutationTable table,
            IProperty property,
            string name
        )
        {
            RequireCurrent(scope, table);

            if (_alternative is not null
                || !_values.TryGetValue(property, out var value))
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.UnsupportedCombination,
                    "A point prefix input requires one explicit captured branch and its actual mapped property.");
            }

            var mapping = property.GetRelationalTypeMapping();
            var replay = MySqlGraphNativeParameter.PointReplay(value, mapping);

            return new MySqlGraphParameter(name, mapping, replay, property.IsNullable);
        }

        /// <summary>Renders both genuine native prefixes without invoking Host model snapshots or converters.</summary>
        internal string Match(
            MySqlGraphMutationScope scope,
            MySqlGraphMutationTable table,
            List<MySqlGraphParameter> parameters,
            string? alias = null
        )
        {
            RequireCurrent(scope, table);
            var predicate = table.Match(_values, parameters, alias);

            return _alternative is null
                ? predicate
                : $$"""({{predicate}}) OR ({{table.Match(_alternative, parameters, alias)}})""";
        }

        /// <summary>Renders the same native branches as indexed arguments for an ordinary SQL root.</summary>
        internal string MatchSqlRoot(
            MySqlGraphMutationScope scope,
            MySqlGraphMutationTable table,
            List<MySqlGraphParameter> parameters,
            string? alias = null
        )
        {
            RequireCurrent(scope, table);
            var predicate = table.MatchSqlRoot(_values, parameters, alias);

            return _alternative is null
                ? predicate
                : $$"""({{predicate}}) OR ({{table.MatchSqlRoot(_alternative, parameters, alias)}})""";
        }
    }
}
