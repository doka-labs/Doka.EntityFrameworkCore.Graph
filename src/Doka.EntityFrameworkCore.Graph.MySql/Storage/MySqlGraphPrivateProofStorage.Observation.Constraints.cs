namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphPrivateProofStorage
{
    private sealed partial class Observation
    {
        private async Task ReadConstraintInventoryAsync(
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

        private async Task RequireIndexesAsync(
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

        private async Task RequireForeignKeysAsync(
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

        private async Task RequireChecksAsync(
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

        private sealed record Index(
            IReadOnlyList<IProperty> Properties,
            bool Unique,
            IReadOnlyList<bool>? Descending
        );
    }
}
