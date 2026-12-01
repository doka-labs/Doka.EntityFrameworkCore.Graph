namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal static partial class MySqlGraphNativeColumnFacts
{
    private static async ValueTask<(string[] Members, NativeFiniteHex? NativeHex)> ReadFiniteAsync(
        MySqlGraphNativeMetadataReader owner,
        Address address,
        Column column,
        MySqlGraphMutationScope? finiteStorage,
        CancellationToken cancellationToken
    )
    {
        if (!MySqlGraphFiniteTextFacetReader.TryReadCatalog(column.ColumnType, out var set, out var count)
            || set != StringComparer.OrdinalIgnoreCase.Equals(column.DataType, "set"))
        {
            throw Unsupported("The actual finite column has no complete bounded declaration count.");
        }

        var helper = owner.Context.GetService<ISqlGenerationHelper>();
        var facts = await owner
            .RuntimeFactsAsync(cancellationToken)
            .ConfigureAwait(false);

        if (!facts.IsMariaDb)
        {
            var table = helper.DelimitIdentifier(address.Table, address.Schema);
            var columnName = helper.DelimitIdentifier(address.ColumnName);

            return await ReadMySqlFiniteAsync(
                    owner,
                    table,
                    columnName,
                    column,
                    count,
                    set,
                    finiteStorage,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        var anchor = $$"""
            {{
                helper.DelimitIdentifier(address.Table, address.Schema)
            }}.{{helper.DelimitIdentifier(address.ColumnName)}}
            """;

        var assignment = set
            ? "CAST(1 AS UNSIGNED) << (n - 1)"
            : "n";

        var countText = count.ToString(CultureInfo.InvariantCulture);

        // WHY: One anchored declaration copies the real native TYPELIB once. Incremental result
        // consumption avoids one round trip or another TYPELIB copy per member, including SET bit63.
        // XOR with zero selects exact native bit conversion for TYPE OF variables. Arithmetic
        // addition would expose signed SET bit63 through floating conversion and unsigned clamping.
        var sql = $$"""
            BEGIN NOT ATOMIC DECLARE v TYPE OF {{anchor}}; DECLARE n INT UNSIGNED DEFAULT 1; WHILE n <=
             {{countText}} DO SET v = {{assignment}}; SELECT n, CAST(v ^ 0 AS UNSIGNED), HEX(CONVERT(v USING
             utf8mb4)), CHARSET(v), COLLATION(v), HEX(v); SET n = n + 1; END WHILE; SELECT {{countText}},
             @@in_transaction, DATABASE(), CONNECTION_ID(); END
            """;

        return await ReadFiniteCoreAsync(
                owner,
                column,
                count,
                set,
                sql,
                finiteStorage,
                cancellationToken)
            .ConfigureAwait(false);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    private static async ValueTask<(string[] Members, NativeFiniteHex? NativeHex)> ReadFiniteCoreAsync(
        MySqlGraphNativeMetadataReader owner,
        Column column,
        int count,
        bool set,
        string sql,
        MySqlGraphMutationScope? finiteStorage,
        CancellationToken cancellationToken
    )
    {
        var members = new string[count];
        NativeFiniteHex? nativeHex = null;
        RelationalDataReader? reader = null;
        Exception? primary = null;

        try
        {
            nativeHex = CreateNativeHex(owner, finiteStorage, count);

            var dispatched = await owner
                .ReadAsync(sql, [], cancellationToken)
                .ConfigureAwait(false);

            reader = dispatched.Reader;
            var data = MySqlGraphNativeMetadataReader.RequireNativeProjection(dispatched.NativeReader);

            for (var index = 0; index < count; index++)
            {
                owner.Validate(cancellationToken);
                var ordinal = index + 1;
                var number = set
                    ? 1UL << index
                    : (ulong)ordinal;

                if (data.FieldCount != 6
                    || !await data
                        .ReadAsync(cancellationToken)
                        .ConfigureAwait(false)
                    || Convert.ToInt32(data.GetValue(0), CultureInfo.InvariantCulture) != ordinal
                    || Convert.ToUInt64(data.GetValue(1), CultureInfo.InvariantCulture) != number
                    || !StringComparer.OrdinalIgnoreCase.Equals(data.GetString(3), column.CharacterSet)
                    || !StringComparer.OrdinalIgnoreCase.Equals(data.GetString(4), column.Collation))
                {
                    throw Unsupported("The native finite observation differs from its complete ordered domain.");
                }

                // WHY: ASCII HEX transports UTF8 bytes even when Host character_set_results differs.
                // Strict UTF8 decoding rejects truncation rather than introducing replacement characters.
                members[index] = FiniteText.Encoding.GetString(Convert.FromHexString(data.GetString(2)));
                nativeHex?.Set(index, data.GetString(5));

                if (await data
                        .ReadAsync(cancellationToken)
                        .ConfigureAwait(false)
                    || !await data
                        .NextResultAsync(cancellationToken)
                        .ConfigureAwait(false))
                {
                    throw Unsupported("The native finite observation returned an incomplete member sequence.");
                }
            }

            if (data.FieldCount != 4
                || !await data
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false)
                || Convert.ToInt32(data.GetValue(0), CultureInfo.InvariantCulture) != count
                || !data.GetBoolean(1)
                || !StringComparer.Ordinal.Equals(data.GetString(2), owner.NativeConnection.Database)
                || Convert.ToInt64(data.GetValue(3), CultureInfo.InvariantCulture)
                != owner.NativeConnection.ServerThread
                || await data
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false))
            {
                throw Unsupported("The native finite observation lost its original active transaction or count.");
            }

            while (await data
                .NextResultAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                if (data.FieldCount != 0
                    || await data
                        .ReadAsync(cancellationToken)
                        .ConfigureAwait(false))
                {
                    throw Unsupported("The native finite observation returned an unexpected trailing result.");
                }
            }

            owner.Validate(cancellationToken);
        }
        catch (Exception failure)
        {
            primary = failure;
        }

        primary = await owner
            .DisposeAsync(reader, primary)
            .ConfigureAwait(false);

        if (primary is null)
        {
            try
            {
                owner.Validate(cancellationToken);
            }
            catch (Exception failure)
            {
                primary = failure;
            }
        }

        if (primary is not null)
        {
            GraphReadCleanup.Throw(nativeHex?.Release(primary) ?? primary);
        }

        return (members, nativeHex);
    }

    private static NativeFiniteHex? CreateNativeHex(
        MySqlGraphNativeMetadataReader owner,
        MySqlGraphMutationScope? finiteStorage,
        int count
    )
    {
        if (finiteStorage is null)
        {
            return null;
        }

        if (!ReferenceEquals(owner.Scope, finiteStorage))
        {
            throw Unsupported("Finite native storage belongs to another actual metadata reader.");
        }

        return NativeFiniteHex.Create(finiteStorage, count);
    }

    private static Exception? ReleaseFiniteStorage(
        IEnumerable<Column?>? columns,
        Exception? primary
    )
    {
        if (columns is null)
        {
            return primary;
        }

        foreach (var column in columns)
        {
            // WHY: Installed preparation releases and clears its shared array before this cleanup visits it.
            if (column?.NativeFiniteMemberHex is NativeFiniteHex native)
            {
                primary = native.Release(primary);
            }
        }

        return primary;
    }

    private static class FiniteText
    {
        // WHY: Ordinary nonfinite qualification must not initialize a finite-only decoder.
        internal static readonly UTF8Encoding Encoding = new(false, true);
    }

    private sealed class NativeFiniteHex : IReadOnlyList<string>
    {
        private readonly MySqlGraphMutationScope _frame;
        private readonly string[] _values;
        private bool _released;

        private NativeFiniteHex(
            MySqlGraphMutationScope frame,
            int count
        )
        {
            _frame = frame;
            _values = new string[count];
        }

        public int Count => _values.Length;

        public string this[
            int index
        ]
        {
            get
            {
                ObjectDisposedException.ThrowIf(_released, this);

                return _values[index];
            }
        }

        public IEnumerator<string> GetEnumerator()
        {
            for (var index = 0; index < Count; index++)
            {
                yield return this[index];
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        internal static NativeFiniteHex Create(
            MySqlGraphMutationScope frame,
            int count
        )
        {
            var retained = checked(1L + count);
            frame.Execution.Retain(retained);

            try
            {
                return new NativeFiniteHex(frame, count);
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(
                    MySqlGraphMutationCleanup.Release(
                        frame.Boundary,
                        frame.Execution,
                        retained,
                        primary));

                throw;
            }
        }

        internal void Set(
            int index,
            string value
        )
        {
            if (value.Length % 2 != 0
                || value.Any(character => !char.IsAsciiHexDigit(character)))
            {
                throw Unsupported("The original finite target bytes have no complete native HEX representation.");
            }

            _values[index] = value;
        }

        internal Exception? Release(
            Exception? primary
        )
        {
            if (_released)
            {
                return primary;
            }

            _released = true;
            Array.Clear(_values);

            return MySqlGraphMutationCleanup.Release(
                _frame.Boundary,
                _frame.Execution,
                checked(1L + _values.Length),
                primary);
        }
    }
}
