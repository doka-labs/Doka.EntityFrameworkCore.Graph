namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Qualifies installed private proof metadata under an actual acquired native range.</summary>
internal static class MySqlGraphPrivateProofStorage
{
    /// <summary>Qualifies existing storage and transfers its owned fresh column domains to the caller.</summary>
    /// <remarks>The caller disposes the domains after their last relation use, before releasing the range.</remarks>
    internal static async ValueTask<MySqlGraphNativeColumnFacts.ProtectedColumns> RequireAsync(
        MySqlGraphMutationScope frame,
        GraphBinding definition,
        GraphPrivateProofSchema.Binding expected,
        MySqlGraphPhysicalSource.Range heldRange,
        CancellationToken cancellationToken
    )
    {
        heldRange.RequireCurrent(frame);
        definition.ValidateReferenceAddress();

        if (!ReferenceEquals(frame.Binding, definition))
        {
            frame.RequireHostBinding(definition);
        }

        if (!ReferenceEquals(definition.Context, frame.Lease.Context)
            || !ReferenceEquals(expected.Source.Metadata, heldRange.Table.Metadata)
            || !ReferenceEquals(expected.Source.Metadata.Model, definition.Context.Model))
        {
            throw Unsupported("Private storage qualification requires its actual definition, model and held range.");
        }

        var bound = GraphPrivateProofSchema.Bind(definition.Descriptor, expected.Owner);

        if (!ReferenceEquals(bound.Source.Metadata, expected.Source.Metadata)
            || !bound.Address.SequenceEqual(expected.Address)
            || !bound.Components.SequenceEqual(expected.Components))
        {
            throw Unsupported("The private storage request differs from its actual shared schema address.");
        }

        using var observation = frame.BeginNativeMetadataObservation(
            heldRange,
            expected.Source.Metadata,
            cancellationToken);

        var pass = new Observation(frame, observation, definition, expected, heldRange);
        MySqlGraphNativeColumnFacts.ProtectedColumns? columns = null;
        Exception? failure = null;

        try
        {
            await pass
                .RequireAsync(cancellationToken)
                .ConfigureAwait(false);

            heldRange.RequireCurrent(frame);
            frame.Validate(cancellationToken);
            columns = pass.TakeColumns();
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = pass.Release(failure);

        if (failure is not null)
        {
            var cleanup = GraphReadCleanup.Capture(columns, null);
            GraphReadCleanup.Throw(
                cleanup is null
                    ? failure
                    : MySqlGraphMutationCleanup.Append(frame.Boundary, failure, cleanup));
        }

        return columns
            ?? throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.StateInvariantViolation,
                "The private qualifier did not retain its actual installed native column domains.");
    }

    private static GraphQueryException Unsupported(
        string message
    ) => new(GraphQueryFailureReason.UnsupportedCombination, message);

    private static GraphQueryException Unqualified(
        string message
    ) => new(GraphQueryFailureReason.QualificationUndetermined, message);

    private sealed class Observation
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
            _expectedChecks = definition.Descriptor.StorageChecks.SingleOrDefault(check =>
                        check.EntityName == binding.Source.Metadata.Name)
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

        internal async ValueTask RequireAsync(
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

        private async ValueTask RequireSessionAsync(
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

        private async ValueTask RequireColumnsAsync(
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

        private async ValueTask ReadConstraintInventoryAsync(
            CancellationToken cancellationToken
        )
        {
            var primary = false;

            // WHY: MySQL controls CHECK enforcement per constraint, rather than through MariaDB's session switch.
            var projection = _mariaDb
                ? "CONSTRAINT_NAME,CONSTRAINT_TYPE"
                : "CONSTRAINT_NAME,CONSTRAINT_TYPE,ENFORCED";

            await ReadAsync(
                    $$"""
                    SELECT {{projection}} FROM information_schema.TABLE_CONSTRAINTS WHERE
                     TABLE_SCHEMA=COALESCE(@schema,DATABASE()) AND TABLE_NAME=@table ORDER BY
                     CONSTRAINT_NAME,CONSTRAINT_TYPE
                    """,
                    _mariaDb
                        ? 2
                        : 3,
                    data =>
                    {
                        var name = data.GetString(0);
                        var type = data.GetString(1);

                        switch (type)
                        {
                            case "PRIMARY KEY" when name is "PRIMARY" && !primary:
                                primary = true;
                                break;
                            case "UNIQUE":
                                AddConstraint(_unique, name, _expectedUniqueCount);
                                break;
                            case "FOREIGN KEY":
                                AddConstraint(_foreignKeys, name, _expectedForeignCount);
                                break;
                            case "CHECK":
                                if (!_mariaDb
                                    && (data.IsDBNull(2) || data.GetString(2) is not "YES"))
                                {
                                    throw Unqualified("An installed native private CHECK is not enforced.");
                                }

                                AddConstraint(_checks, name, _expectedChecks.Count);
                                break;
                            default:
                                throw Unsupported(
                                    "The private constraint inventory has an unsupported or duplicate "
                                    + "entry.");
                        }
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            // WHY: MariaDB privilege-filters this inventory. Its required real PRIMARY row
            // witnesses the table-level enumeration; an empty result never proves absence.
            if (!primary)
            {
                throw Unqualified("The complete private constraint inventory is not visible to this operation.");
            }
        }

        private async ValueTask RequireIndexesAsync(
            CancellationToken cancellationToken
        )
        {
            var expected = new Dictionary<string, Index>(StringComparer.Ordinal);

            foreach (var key in _binding.Source.Metadata.GetKeys())
            {
                var name = key.IsPrimaryKey()
                    ? "PRIMARY"
                    : key.GetName(_range.Table.Store)
                    ?? throw Unqualified("A declared private key has no mapped native name.");

                expected.Add(name, new Index(key.Properties, true, null));
            }

            foreach (var index in _binding.Source.Metadata.GetIndexes())
            {
                var name = index.GetDatabaseName(_range.Table.Store)
                    ?? throw Unqualified("A declared private index has no mapped native name.");

                var native = _definition.NativeFacts?.Indexes.SingleOrDefault(fact =>
                        fact.EntityName == _binding.Source.Metadata.Name && fact.Name == name && !fact.IsPrincipalKey)
                    ?? throw Unqualified("A private index has no retained actual native declaration.");

                expected.Add(name, new Index(index.Properties, index.IsUnique, native.Descending));
            }

            var positions = new Dictionary<string, int>(StringComparer.Ordinal);
            await MySqlGraphNativeIndexFacts
                .ReadAsync(
                    _frame,
                    _binding.Source.Metadata,
                    row =>
                    {
                        var name = row.Name;

                        if (!expected.TryGetValue(name, out var index))
                        {
                            throw Unsupported("The installed private table has an undeclared native index.");
                        }

                        var position = positions.GetValueOrDefault(name);

                        if (position >= index.Properties.Count
                            || row.Position != position + 1
                            || row.Column != Column(index.Properties[position])
                            || row.Prefix is not null
                            || row.Unique != index.Unique
                            || !row.Type.Equals("BTREE", StringComparison.OrdinalIgnoreCase)
                            || row.Direction
                            != (index.Descending is { Count: 0 } || index.Descending?[position] is true
                                ? "D"
                                : "A")
                            || row.Ignored is not "NO")
                        {
                            throw Unsupported("An installed private index differs from its complete declared tuple.");
                        }

                        positions[name] = position + 1;
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            // WHY: RequireIndexesAsync checks expected in stored order and stops at the first invalid coordinate.
            // ReSharper disable once ForeachCanBeConvertedToQueryUsingAnotherGetEnumerator
            foreach (var pair in expected)
            {
                if (positions.GetValueOrDefault(pair.Key) != pair.Value.Properties.Count)
                {
                    throw Unqualified("A complete declared private index is missing from the native inventory.");
                }
            }

            if (!_unique.SetEquals(
                expected
                    .Where(pair => pair.Key != "PRIMARY" && pair.Value.Unique)
                    .Select(pair => pair.Key)))
            {
                throw Unsupported("The private unique-constraint inventory differs from its actual mapped keys.");
            }
        }

        private async ValueTask RequireForeignKeysAsync(
            CancellationToken cancellationToken
        )
        {
            if (_expectedForeignCount == 0
                && _foreignKeys.Count == 0)
            {
                Validate(cancellationToken);

                return;
            }

            var runtime = await _frame
                .GetRuntimeFactsAsync(cancellationToken)
                .ConfigureAwait(false);

            var expected = new Dictionary<string, MySqlGraphNativeForeignKeyFacts.Expected>(StringComparer.Ordinal);

            foreach (var foreign in _binding.Source.Metadata.GetForeignKeys())
            {
                var principal = StoreObjectIdentifier.Table(
                    foreign.PrincipalEntityType.GetTableName()
                    ?? throw Unqualified("A private owner relationship has no mapped native principal table."),
                    foreign.PrincipalEntityType.GetSchema());

                var name = foreign.GetConstraintName(_range.Table.Store, principal)
                    ?? throw Unqualified("A private owner relationship has no native constraint name.");

                expected.Add(
                    name,
                    new MySqlGraphNativeForeignKeyFacts.Expected(
                        foreign
                            .Properties
                            .Select(Column)
                            .ToArray(),
                        principal.Schema
                        ?? runtime.Database
                        ?? throw Unqualified("A private owner relationship has no resolved native principal schema."),
                        principal.Name,
                        foreign
                            .PrincipalKey
                            .Properties
                            .Select(property =>
                                property.GetColumnName(principal)
                                ?? throw Unqualified(
                                    "A private owner relationship lost a complete physical principal coordinate."))
                            .ToArray(),
                        MySqlGraphNativeForeignKeyFacts.NativeDeleteRule(foreign.DeleteBehavior)
                        ?? throw Unsupported("The private relationship has no qualified native delete rule.")));
            }

            if (!_foreignKeys.SetEquals(expected.Keys))
            {
                throw Unsupported("The private owner relationships differ from their declared constraint set.");
            }

            var inventory = new MySqlGraphNativeForeignKeyFacts.Inventory(expected);
            await ReadAsync(
                    MySqlGraphNativeForeignKeyFacts.SelectSql,
                    9,
                    data =>
                    {
                        switch (inventory.Observe(MySqlGraphNativeForeignKeyFacts.Decode(data)))
                        {
                            case MySqlGraphNativeForeignKeyFacts.Agreement.Accepted:
                                // WHY: Observe already recorded this relationship; accepted tuples need no second pass.
                                break;
                            case MySqlGraphNativeForeignKeyFacts.Agreement.UnknownConstraint:
                                throw Unsupported("The native private relationship has no corresponding mapped owner.");
                            case MySqlGraphNativeForeignKeyFacts.Agreement.DifferentTuple:
                                throw Unsupported("An installed private relationship differs from its declared tuple.");
                            default:
                                throw new GraphMutationRejectedException(
                                    GraphMutationRejectionReason.StateInvariantViolation,
                                    "The native relationship observation has an unknown agreement.");
                        }
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            if (!inventory.Complete)
            {
                throw Unqualified("A declared private relationship has incomplete visible native metadata.");
            }
        }

        private async ValueTask RequireChecksAsync(
            CancellationToken cancellationToken
        )
        {
            if (_checks.Count != _expectedChecks.Count)
            {
                throw Unsupported("The installed private CHECK set differs from its complete declared inventory.");
            }

            if (_checks.Count == 0)
            {
                Validate(cancellationToken);

                return;
            }

            using var inventory = new MySqlGraphCheckGrammar.Inventory(
                _expectedChecks,
                _noBackslashEscapes,
                _ansiQuotes,
                _columns,
                _frame.Execution,
                cancellationToken);

            var observed = new HashSet<string>(StringComparer.Ordinal);

            // WHY: MySQL's CHECK_CONSTRAINTS has no TABLE_NAME; resolve ownership through its actual table inventory.
            var sql = _mariaDb
                ? """
                SELECT CONSTRAINT_NAME,CHECK_CLAUSE FROM information_schema.CHECK_CONSTRAINTS WHERE
                 CONSTRAINT_SCHEMA=COALESCE(@schema,DATABASE()) AND TABLE_NAME=@table ORDER BY
                 CONSTRAINT_NAME
                """
                : """
                SELECT c.CONSTRAINT_NAME,c.CHECK_CLAUSE FROM information_schema.CHECK_CONSTRAINTS c JOIN
                 information_schema.TABLE_CONSTRAINTS t ON t.CONSTRAINT_SCHEMA=c.CONSTRAINT_SCHEMA AND
                 t.CONSTRAINT_NAME=c.CONSTRAINT_NAME WHERE t.TABLE_SCHEMA=COALESCE(@schema,DATABASE()) AND
                 t.TABLE_NAME=@table AND t.CONSTRAINT_TYPE='CHECK' ORDER BY c.CONSTRAINT_NAME
                """;

            await ReadAsync(
                    sql,
                    2,
                    data =>
                    {
                        var name = data.GetString(0);

                        if (!_checks.Contains(name)
                            || !observed.Add(name))
                        {
                            throw Unsupported(
                                "The native private CHECK inventory has an undeclared or duplicate entry.");
                        }

                        // WHY: ReadAsync invokes this consumer inline and finishes before inventory is disposed.
                        // ReSharper disable once AccessToDisposedClosure
                        if (inventory.Observe(data.GetString(1)))
                        {
                            return;
                        }

                        throw Unqualified(
                            "The installed private CHECK has neither its exact declared token "
                            + "representation nor a qualified generated predicate representation.");
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            if (observed.Count != _checks.Count
                || !inventory.Complete)
            {
                throw Unqualified("The complete declared private CHECK expressions are not visible to this operation.");
            }
        }

        private async ValueTask ReadAsync(
            string sql,
            int fields,
            Action<MySqlDataReader> consume,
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

        private void AddConstraint(
            HashSet<string> inventory,
            string name,

            // WHY: The installed constraint inventory must not exceed its declared count.
            // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
            int expectedCount
        )
        {
            if (inventory.Contains(name))
            {
                throw Unqualified("The actual private constraint inventory is ambiguous.");
            }

            if (inventory.Count == expectedCount)
            {
                throw Unsupported("The installed private table has an undeclared native constraint.");
            }

            _frame.Execution.Retain(1);

            try
            {
                inventory.Add(name);
                _retained++;
            }
            catch
            {
                _frame.Execution.Release(1);

                throw;
            }
        }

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

        private sealed record Index(
            IReadOnlyList<IProperty> Properties,
            bool Unique,
            IReadOnlyList<bool>? Descending
        );
    }
}
