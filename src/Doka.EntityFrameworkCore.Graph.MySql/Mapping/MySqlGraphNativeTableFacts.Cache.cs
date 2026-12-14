namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphNativeTableFacts
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
    /// <summary>Retains mapped table facts while the real forward scope owns their metadata locks.</summary>
    internal sealed partial class Cache
    {
        private readonly MySqlGraphMutationScope _scope;
        private Dictionary<string, string>? _characterSets;

        private Dictionary<MySqlGraphNativeKeyComparison, int>? _comparisons;
        private Dictionary<StoreObjectIdentifier, MySqlGraphNativeIndexFacts.Row[]>? _indexes;
        private bool _invalidated;
        private bool _nativeCatalogQualified;
        private Dictionary<StoreObjectIdentifier, Observation>? _tables;

        public Cache(
            MySqlGraphMutationScope scope
        )
        {
            _scope = scope;
        }

        /// <summary>Revokes every retained fact when the actual scope compensates, ends or loses its epoch.</summary>
        internal void Invalidate()
        {
            _invalidated = true;
            _tables?.Clear();
            _tables = null;
            _characterSets?.Clear();
            _characterSets = null;
            _indexes?.Clear();
            _indexes = null;
            _sourceColumns = null;
            _comparisons?.Clear();
            _comparisons = null;
        }

        /// <summary>Gets a native ordering of two exact key tuples that this forward scope already observed.</summary>
        internal bool TryGetComparison(
            MySqlGraphNativeKeyComparison comparison,
            CancellationToken cancellationToken,
            out int result
        )
        {
            _scope.Validate(cancellationToken);
            result = 0;

            return !_invalidated
                && _comparisons is not null
                && _comparisons.TryGetValue(comparison, out result);
        }

        /// <summary>Retains a completed native ordering of two exact key tuples.</summary>
        /// <remarks>
        /// The server orders the same parameters under the same declared collations the same way within one session.
        /// </remarks>
        internal void StoreComparison(
            MySqlGraphNativeKeyComparison comparison,
            int result
        )
        {
            if (!_invalidated)
            {
                (_comparisons ??= [])[comparison] = result;
            }
        }

        /// <summary>Allows index reuse only after a protected physical table observation in this frame.</summary>
        internal bool CanRetainIndexes(
            MySqlGraphNativeMetadataReader owner,
            StoreObjectIdentifier table
        ) => !_invalidated
            && ReferenceEquals(owner.Scope, _scope)
            && _tables?.ContainsKey(IndexKey(owner, table)) is true;

        /// <summary>Gets the complete index rows of a table that this forward scope already observed.</summary>
        internal bool TryGetIndexes(
            MySqlGraphNativeMetadataReader owner,
            StoreObjectIdentifier table,
            CancellationToken cancellationToken,
            out MySqlGraphNativeIndexFacts.Row[] rows
        )
        {
            // WHY: As for table facts, a retained catalog result is valid only while the real forward owner keeps
            // its metadata locks; validate the owner before every hit.
            _scope.Validate(cancellationToken);
            rows = [];

            if (_invalidated
                || !ReferenceEquals(owner.Scope, _scope)
                || _indexes is null
                || !_indexes.TryGetValue(IndexKey(owner, table), out var cached))
            {
                return false;
            }

            rows = cached;

            return true;
        }

        /// <summary>Retains the complete index rows of a table after a fully qualified catalog read.</summary>
        internal void StoreIndexes(
            MySqlGraphNativeMetadataReader owner,
            StoreObjectIdentifier table,
            MySqlGraphNativeIndexFacts.Row[] rows,
            CancellationToken cancellationToken
        )
        {
            _scope.Validate(cancellationToken);

            if (!CanRetainIndexes(owner, table))
            {
                return;
            }

            (_indexes ??= [])[IndexKey(owner, table)] = rows;
        }

        private static StoreObjectIdentifier IndexKey(
            MySqlGraphNativeMetadataReader owner,
            StoreObjectIdentifier table
        ) => StoreObjectIdentifier.Table(table.Name, table.Schema ?? owner.NativeConnection.Database);

        private RelationalTypeMapping TextMapping() => _scope
                .Lease
                .Context
                .GetService<IRelationalTypeMappingSource>()
                .FindMapping(typeof(string))
            ?? throw Unqualified("A native collation observation requires the actual text mapping.");

        private static bool IsCollationShape(
            MySqlDataReader native
        ) => native.FieldCount == 2
            && native.GetName(0) == "COLLATION_NAME"
            && native.GetName(1) == "CHARACTER_SET_NAME"
            && native.GetFieldType(0) == typeof(string)
            && native.GetFieldType(1) == typeof(string);

        private static bool IsCharacterSetName(
            string characterSet
        ) => characterSet.Length is >= 1 and <= 64
            && characterSet.All(character => character is >= 'a' and <= 'z'
                or >= 'A' and <= 'Z'
                or >= '0' and <= '9'
                or '_');

        /// <summary>Resolves the actual collation domain once within this live native operation.</summary>
        internal async ValueTask<string> GetCharacterSetAsync(
            string collation,
            CancellationToken cancellationToken
        )
        {
            _scope.Validate(cancellationToken);
            if (_invalidated)
            {
                throw Unqualified("The native collation observation no longer belongs to a forward scope.");
            }

            if (_characterSets is not null
                && _characterSets.TryGetValue(collation, out var cached))
            {
                return cached;
            }

            if (!_nativeCatalogQualified)
            {
                RequireCatalogProfile(
                    await _scope
                        .GetRuntimeFactsAsync(cancellationToken)
                        .ConfigureAwait(false));

                _nativeCatalogQualified = true;
            }

            using var observation = _scope.BeginNativeScalarObservation(cancellationToken);
            var mapping = TextMapping();

            RelationalDataReader? reader = null;
            string? characterSet = null;
            Exception? failure = null;
            try
            {
                var result = await MySqlGraphCommand
                    .ReadProtectionAsync(
                        _scope.Lease,
                        _scope.Execution,
                        """
                        SELECT COLLATION_NAME, CHARACTER_SET_NAME FROM information_schema.COLLATIONS WHERE
                         COLLATION_NAME = @collation
                        """,
                        [
                            new MySqlGraphParameter(
                                "collation",
                                mapping,
                                collation,
                                false),
                        ],
                        cancellationToken)
                    .ConfigureAwait(false);

                reader = result.Reader;
                var native = MySqlGraphNativeMetadataReader.RequireNativeProjection(result.NativeReader);
                if (!IsCollationShape(native)
                    || !await native
                        .ReadAsync(cancellationToken)
                        .ConfigureAwait(false))
                {
                    throw Unqualified("The native collation catalog did not supply its exact scalar domain.");
                }

                _scope.Execution.AcquireTransition();
                var actual = native.GetString(0);
                characterSet = native.GetString(1);
                if (!StringComparer.OrdinalIgnoreCase.Equals(actual, collation)
                    || !IsCharacterSetName(characterSet)
                    || await native
                        .ReadAsync(cancellationToken)
                        .ConfigureAwait(false))
                {
                    throw Unqualified("The actual collation has no unique qualified character-set identifier.");
                }

                observation.RequireScalarCurrent(_scope, cancellationToken);
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            failure = await MySqlGraphMutationCleanup
                .DisposeAsync(_scope.Boundary, reader, failure)
                .ConfigureAwait(false);

            GraphReadCleanup.Throw(failure);
            observation.RequireScalarCurrent(_scope, cancellationToken);
            var completed = characterSet
                ?? throw Unqualified("The native collation observation did not complete.");

            (_characterSets ??= new Dictionary<string, string>(StringComparer.Ordinal)).Add(collation, completed);

            return completed;
        }

        internal string RequireCharacterSet(
            string collation
        )
        {
            _scope.Validate(CancellationToken.None);

            return !_invalidated && _characterSets is not null && _characterSets.TryGetValue(collation, out var value)
                ? value
                : throw Unqualified("Observe the actual collation domain before native comparison.");
        }

        internal async Task RequireInnoDbAsync(
            MySqlGraphMutationTable table,
            CancellationToken cancellationToken
        )
        {
            var actual = await GetAsync(
                    new MySqlGraphNativeMetadataReader(_scope),
                    table.Store,
                    cancellationToken)
                .ConfigureAwait(false);

            RequirePermanent(actual);

            if (!StringComparer.OrdinalIgnoreCase.Equals(actual.Engine, "InnoDB"))
            {
                throw Unqualified("The actual protected permanent table is not transactional InnoDB.");
            }
        }

        internal async Task RequirePermanentAsync(
            MySqlGraphNativeMetadataReader owner,
            StoreObjectIdentifier table,
            CancellationToken cancellationToken
        )
        {
            if (!ReferenceEquals(owner.Scope, _scope))
            {
                throw Unqualified("The native table observation belongs to another actual scope.");
            }

            RequirePermanent(
                await GetAsync(owner, table, cancellationToken)
                    .ConfigureAwait(false));
        }

        private async ValueTask<Observation> GetAsync(
            MySqlGraphNativeMetadataReader owner,
            StoreObjectIdentifier table,
            CancellationToken cancellationToken
        )
        {
            // WHY: A cached schema result does not preserve the metadata lock after compensation.
            // Validate the real forward owner before every hit, independently of its table spelling.
            _scope.Validate(cancellationToken);

            if (_invalidated)
            {
                throw Unqualified("The original scope no longer owns its native table metadata qualification.");
            }

            var key = StoreObjectIdentifier.Table(table.Name, table.Schema ?? owner.NativeConnection.Database);

            if (_tables is not null
                && _tables.TryGetValue(key, out var cached))
            {
                return cached;
            }

            var facts = await owner
                .RuntimeFactsAsync(cancellationToken)
                .ConfigureAwait(false);

            if (!_nativeCatalogQualified)
            {
                // WHY: The native runtime facts are immutable for this scope. Parse their
                // profile once while retaining table observations only after complete qualification.
                RequireCatalogProfile(facts);
                _nativeCatalogQualified = true;
            }

            var actual = await ReadCatalogAsync(owner, key, facts, cancellationToken)
                .ConfigureAwait(false);

            RequirePermanent(actual);
            _scope.Validate(cancellationToken);
            (_tables ??= []).Add(key, actual);

            // WHY: The server's resolved spelling is an observed alias, unlike a CLR case-fold.
            // Retain it alongside this exact mapped request without inventing identifier equality.
            _tables.TryAdd(actual.Address, actual);

            return actual;
        }
    }
}
