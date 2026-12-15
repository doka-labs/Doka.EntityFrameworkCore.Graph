namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphPrivateProofStorage
{
    private sealed partial class Observation
    {
        private readonly GraphPrivateProofSchema.Binding _binding;
        private readonly HashSet<string> _checks = new(StringComparer.Ordinal);
        private readonly Dictionary<string, IProperty> _columns;
        private readonly GraphModelDescriptor _definition;
        private readonly IReadOnlyList<string> _expectedChecks;
        private readonly int _expectedForeignCount;
        private readonly int _expectedUniqueCount;
        private readonly HashSet<string> _foreignKeys = new(StringComparer.Ordinal);
        private readonly MySqlGraphMutationScope _frame;
        private readonly GraphBinding _nativeDefinition;
        private readonly MySqlGraphMutationScope.NativeObservation _observation;
        private readonly IProperty[] _properties;
        private readonly MySqlGraphPhysicalSource.Range _range;
        private readonly MySqlGraphNativeMetadataReader _reader;
        private readonly HashSet<string> _unique = new(StringComparer.Ordinal);
        private bool _ansiQuotes;
        private MySqlGraphNativeColumnFacts.ProtectedColumns? _installedColumns;
        private bool _mariaDb;
        private bool _noBackslashEscapes;
        private long _retained;

        internal Observation(
            MySqlGraphMutationScope frame,
            MySqlGraphMutationScope.NativeObservation observation,
            GraphBinding definition,
            GraphPrivateProofSchema.Binding binding,
            MySqlGraphPhysicalSource.Range range
        )
        {
            _frame = frame;
            _observation = observation;
            _nativeDefinition = definition;
            _definition = definition.Descriptor;
            _binding = binding;
            _range = range;
            _reader = new MySqlGraphNativeMetadataReader(frame);
            _properties = range.Table.Properties;
            _columns = new Dictionary<string, IProperty>(StringComparer.Ordinal);
            _expectedChecks = definition.Descriptor.StorageChecks
                    .SingleOrDefault(check => check.EntityName == binding.Source.Metadata.Name)
                    ?.Sql
                ?? throw Unqualified("The private table has no retained authoritative expected CHECK inventory.");

            _expectedForeignCount = binding
                .Source
                .Metadata
                .GetForeignKeys()
                .Count();

            _expectedUniqueCount = binding
                    .Source
                    .Metadata
                    .GetKeys()
                    .Count(key => !key.IsPrimaryKey())
                + binding
                    .Source
                    .Metadata
                    .GetIndexes()
                    .Count(index => index.IsUnique);

            _retained = checked(8L
                + 4L * _properties.Length
                + 3L * _expectedChecks.Count
                + 6L * _expectedForeignCount
                + 3L
                * (1
                    + _expectedUniqueCount
                    + binding
                        .Source
                        .Metadata
                        .GetIndexes()
                        .Count(index => !index.IsUnique)));

            frame.Execution.Retain(_retained);

            try
            {
                foreach (var property in _properties)
                {
                    _columns.Add(Column(property), property);
                }
            }
            catch
            {
                frame.Execution.Release(_retained);
                _retained = 0;

                throw;
            }
        }

        internal async Task RequireAsync(
            CancellationToken cancellationToken
        )
        {
            await RequireSessionAsync(cancellationToken)
                .ConfigureAwait(false);

            await RequireColumnsAsync(cancellationToken)
                .ConfigureAwait(false);

            await ReadConstraintInventoryAsync(cancellationToken)
                .ConfigureAwait(false);

            await RequireIndexesAsync(cancellationToken)
                .ConfigureAwait(false);

            await RequireForeignKeysAsync(cancellationToken)
                .ConfigureAwait(false);

            await RequireChecksAsync(cancellationToken)
                .ConfigureAwait(false);

            Validate(cancellationToken);
        }

        private async Task RequireSessionAsync(
            CancellationToken cancellationToken
        )
        {
            _mariaDb = (await _frame
                .GetRuntimeFactsAsync(cancellationToken)
                .ConfigureAwait(false)).IsMariaDb;

            var count = 0;
            var sql = _mariaDb
                ? "SELECT @@foreign_key_checks,@@check_constraint_checks,@@sql_mode"
                : "SELECT @@foreign_key_checks,@@sql_mode";

            await ReadAsync(
                    sql,
                    _mariaDb
                        ? 3
                        : 2,
                    data =>
                    {
                        if (++count != 1
                            || !data.GetBoolean(0)
                            || (_mariaDb && !data.GetBoolean(1)))
                        {
                            throw Unqualified(
                                "The native session does not currently enforce its declared constraints.");
                        }

                        var modes = data
                            .GetString(
                                _mariaDb
                                    ? 2
                                    : 1)
                            .Split(',');

                        _ansiQuotes = modes.Contains("ANSI_QUOTES", StringComparer.OrdinalIgnoreCase);
                        _noBackslashEscapes = modes.Contains("NO_BACKSLASH_ESCAPES", StringComparer.OrdinalIgnoreCase);
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            if (count != 1)
            {
                throw Unqualified("The actual native constraint-enforcement settings are unavailable.");
            }
        }

        private async Task RequireColumnsAsync(
            CancellationToken cancellationToken
        )
        {
            _installedColumns = await MySqlGraphNativeColumnFacts
                .ReadProtectedAsync(
                    _frame,
                    _observation,
                    _nativeDefinition,
                    _binding,
                    _range,
                    _properties,
                    cancellationToken)
                .ConfigureAwait(false);

            Validate(cancellationToken);
        }

        private async Task ReadAsync(
            string sql,
            int fields,
            [InstantHandle(RequireAwait = true)] Action<MySqlDataReader> consume,
            CancellationToken cancellationToken
        )
        {
            Validate(cancellationToken);
            var mapping = _reader
                    .Context
                    .GetService<IRelationalTypeMappingSource>()
                    .FindMapping(typeof(string))
                ?? throw Unqualified("Private storage metadata requires the actual native text parameter mapping.");

            var parameters = new[]
            {
                new MySqlGraphParameter("schema", mapping, _range.Table.Store.Schema, true),
                new MySqlGraphParameter("table", mapping, _range.Table.Store.Name, false),
            };

            RelationalDataReader? owner = null;
            Exception? failure = null;

            try
            {
                var dispatched = await _reader
                    .ReadAsync(sql, parameters, cancellationToken)
                    .ConfigureAwait(false);

                owner = dispatched.Reader;
                var native = MySqlGraphNativeMetadataReader.RequireNativeProjection(dispatched.NativeReader);

                if (native.FieldCount != fields)
                {
                    throw Unqualified("Private metadata returned an unexpected genuine native projection shape.");
                }

                while (await native
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false))
                {
                    Validate(cancellationToken);
                    _frame.Execution.AcquireTransition();
                    consume(native);
                }

                if (await native
                    .NextResultAsync(cancellationToken)
                    .ConfigureAwait(false))
                {
                    throw Unqualified("Private metadata returned an unexpected additional native result.");
                }

                Validate(cancellationToken);
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            failure = await _reader
                .DisposeAsync(owner, failure)
                .ConfigureAwait(false);

            GraphReadCleanup.Throw(failure);
            Validate(cancellationToken);
        }

        private string Column(
            IProperty property
        ) => property.GetColumnName(_range.Table.Store)
            ?? throw Unqualified("A private storage component has no actual mapped physical column.");

        private void Validate(
            CancellationToken cancellationToken
        )
        {
            _range.RequireCurrent(_frame);
            _reader.Validate(cancellationToken);
        }

        internal Exception? Release(
            Exception? primary
        )
        {
            var cleanup = GraphReadCleanup.Capture(_installedColumns, null);
            _installedColumns = null;

            if (cleanup is not null)
            {
                primary = MySqlGraphMutationCleanup.Append(_frame.Boundary, primary, cleanup);
            }

            _columns.Clear();
            _checks.Clear();
            _foreignKeys.Clear();
            _unique.Clear();
            var retained = _retained;
            _retained = 0;

            return MySqlGraphMutationCleanup.Release(_frame.Boundary, _frame.Execution, retained, primary);
        }

        internal MySqlGraphNativeColumnFacts.ProtectedColumns TakeColumns()
        {
            var columns = _installedColumns
                ?? throw new GraphMutationRejectedException(
                    GraphMutationRejectionReason.StateInvariantViolation,
                    "The private qualifier has no completed fresh native column observation.");

            columns.RequireCurrent(_frame);
            _installedColumns = null;

            return columns;
        }
    }
}
