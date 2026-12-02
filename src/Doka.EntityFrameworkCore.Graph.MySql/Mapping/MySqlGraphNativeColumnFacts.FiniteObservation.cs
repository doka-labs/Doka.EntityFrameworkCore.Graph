namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal static partial class MySqlGraphNativeColumnFacts
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Observes MySQL finite labels by native integer assignment to one inherited column.</summary>
    private static async ValueTask<(string[] Members, NativeFiniteHex? NativeHex)> ReadMySqlFiniteAsync(
        MySqlGraphNativeMetadataReader owner,
        string sourceTable,
        string sourceColumn,
        Column column,
        int count,
        bool set,
        MySqlGraphMutationScope? finiteStorage,
        CancellationToken cancellationToken
    )
    {
        var projection = $$"""
            SELECT CAST(0 AS UNSIGNED) AS `n`, {{sourceColumn}} AS `v` FROM {{sourceTable}} LIMIT 0
            """;

        var context = await owner
            .WorksetContextAsync(projection, cancellationToken)
            .ConfigureAwait(false);

        var workspace = new MySqlGraphTemporaryWorkspace(context);
        var members = new string[count];
        NativeFiniteHex? nativeHex = null;
        Exception? primary = null;

        try
        {
            nativeHex = FiniteStorage(owner, finiteStorage, count);

            // WHY: A native direct-column projection retains ENUM/SET's ordered TYPELIB. Replaying
            // catalog literals would depend on SQL mode and result encoding; no Host rows are copied.
            var copied = await workspace
                .CreateProjectedRoleAsync(
                    "finite",
                    projection,
                    cancellationToken)
                .ConfigureAwait(false);

            await RequireMySqlFiniteCopyAsync(owner, copied.Address, column, count, set, cancellationToken)
                .ConfigureAwait(false);

            // WHY: Bound statement and parameter sizes independently of the declaration's member count.
            // Numeric assignment selects the native ordinal/bit, including unsigned SET bit63.
            for (var offset = 0; offset < count;)
            {
                owner.Validate(cancellationToken);
                var length = Math.Min(128, count - offset);
                var sql = FiniteBatchSql(owner, copied.Address, offset, length, set);

                var inserted = await context
                    .ExecuteAsync(sql, null, null, cancellationToken)
                    .ConfigureAwait(false);

                if (inserted != length)
                {
                    throw Unsupported("The native finite copy did not receive its complete bounded ordinal batch.");
                }

                offset += length;
            }

            await ReadMySqlFiniteRowsAsync(
                    owner,
                    copied.Address,
                    column,
                    members,
                    nativeHex,
                    set,
                    cancellationToken)
                .ConfigureAwait(false);

            RequireOriginalTransaction(
                owner,
                await owner
                    .TransactionStateAsync(cancellationToken)
                    .ConfigureAwait(false));
        }
        catch (Exception failure)
        {
            primary = failure;
        }

        try
        {
            // WHY: A canceled forward token must not prevent dropping genuinely owned
            // scratch; the native command retains the Host timeout without another deadline.
            await workspace
                .CleanupAsync(CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch (Exception cleanup)
        {
            primary = AppendFailure(owner, primary, cleanup);
        }

        primary = ValidateObserved(owner, context, primary, cancellationToken);

        if (primary is not null)
        {
            GraphReadCleanup.Throw(nativeHex?.Release(primary) ?? primary);
        }

        return (members, nativeHex);
    }

    private static NativeFiniteHex? FiniteStorage(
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

    /// <summary>Renders one bounded batch that assigns each member its native ordinal or SET bit.</summary>
    private static string FiniteBatchSql(
        MySqlGraphNativeMetadataReader owner,
        string address,
        int offset,
        int length,
        bool set
    )
    {
        var sql = new StringBuilder("INSERT INTO ")
            .Append(address)
            .Append(" (`n`,`v`) VALUES ");

        for (var index = 0; index < length; index++)
        {
            owner.Execution.AcquireTransition();
            var position = offset + index;

            if (index != 0)
            {
                sql.Append(',');
            }

            sql
                .Append('(')
                .Append((position + 1).ToString(CultureInfo.InvariantCulture))
                .Append(',')
                .Append(
                    (set
                        ? 1UL << position
                        : (ulong)(position + 1)).ToString(CultureInfo.InvariantCulture))
                .Append(')');
        }

        return sql.ToString();
    }

    private static Exception? ValidateObserved(
        MySqlGraphNativeMetadataReader owner,
        MySqlGraphWorksetContext context,
        Exception? primary,
        CancellationToken cancellationToken
    )
    {
        try
        {
            if (primary is null)
            {
                owner.Validate(cancellationToken);
            }
            else
            {
                // WHY: Failure cleanup must still verify the actual rental and native epoch,
                // but repeating the canceled forward checkpoint would manufacture another OCE.
                context.ValidateCleanup();
            }
        }
        catch (Exception failure)
        {
            primary = AppendFailure(owner, primary, failure);
        }

        return primary;
    }

    private static void RequireOriginalTransaction(
        MySqlGraphNativeMetadataReader owner,
        (bool Active, string? Database) state
    )
    {
        if (!state.Active
            || !StringComparer.Ordinal.Equals(state.Database, owner.NativeConnection.Database))
        {
            throw Unsupported("The native finite observation lost its original active transaction.");
        }
    }

    private static Exception AppendFailure(
        MySqlGraphNativeMetadataReader owner,
        Exception? primary,
        Exception failure
    ) => owner.Scope is { } scope
        ? MySqlGraphMutationCleanup.Append(scope.Boundary, primary, failure)
        : GraphReadCleanup.Combine(primary, failure);

    private static async Task RequireMySqlFiniteCopyAsync(
        MySqlGraphNativeMetadataReader owner,
        string table,
        Column original,
        int count,
        bool set,
        CancellationToken cancellationToken
    )
    {
        RelationalDataReader? reader = null;
        Exception? failure = null;

        try
        {
            var result = await owner
                .ReadAsync($$"""SHOW FULL COLUMNS FROM {{table}}""", [], cancellationToken)
                .ConfigureAwait(false);

            reader = result.Reader;
            var native = MySqlGraphNativeMetadataReader.RequireNativeProjection(result.NativeReader);
            RequireHeader(
                native,
                [
                    "Field", "Type", "Collation", "Null", "Key", "Default", "Extra",
                    "Privileges", "Comment",
                ]);

            // WHY: The reader is not sequential, so ReadAsync has the row in memory and the synchronous getter does not
            // block; the async overload would only add a state machine per cell.
            // https://learn.microsoft.com/dotnet/api/system.data.common.dbdatareader.isdbnullasync
            if (!await native
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false)
                || native.GetString(0) != "n"
                || !native
                    .GetString(1)
                    .Equals("bigint unsigned", StringComparison.OrdinalIgnoreCase)
                || !await native
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false)
                || native.GetString(0) != "v"
                || !MySqlGraphFiniteTextFacetReader.TryReadCatalog(
                    native.GetString(1),
                    out var actualSet,
                    out var actualCount)
                || actualSet != set
                || actualCount != count
                || native.IsDBNull(2)
                || !StringComparer.OrdinalIgnoreCase.Equals(native.GetString(2), original.Collation)
                || native.GetString(3) == "YES" != original.Nullable
                || await native
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false)
                || await native
                    .NextResultAsync(cancellationToken)
                    .ConfigureAwait(false))
            {
                throw Unsupported("The native finite copy did not retain the complete source column domain.");
            }

            owner.Validate(cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await owner
            .DisposeAsync(reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);
        owner.Validate(cancellationToken);
    }

    private static async Task ReadMySqlFiniteRowsAsync(
        MySqlGraphNativeMetadataReader owner,
        string table,
        Column column,
        string[] members,
        NativeFiniteHex? nativeHex,
        bool set,
        CancellationToken cancellationToken
    )
    {
        RelationalDataReader? reader = null;
        Exception? failure = null;

        try
        {
            var result = await owner
                .ReadAsync(
                    $$"""
                    SELECT `n`,CAST(`v` ^ 0 AS UNSIGNED),HEX(CONVERT(`v` USING utf8mb4)),CHARSET(`v`),
                    COLLATION(`v`),HEX(`v`) FROM {{table}} ORDER BY `n`
                    """,
                    [],
                    cancellationToken)
                .ConfigureAwait(false);

            reader = result.Reader;
            var native = MySqlGraphNativeMetadataReader.RequireNativeProjection(result.NativeReader);

            for (var index = 0; index < members.Length; index++)
            {
                owner.Validate(cancellationToken);

                if (native.FieldCount != 6
                    || !await native
                        .ReadAsync(cancellationToken)
                        .ConfigureAwait(false)
                    || native.GetUInt64(0) != (ulong)(index + 1)
                    || native.GetUInt64(1)
                    != (set
                        ? 1UL << index
                        : (ulong)(index + 1))
                    || !StringComparer.OrdinalIgnoreCase.Equals(native.GetString(3), column.CharacterSet)
                    || !StringComparer.OrdinalIgnoreCase.Equals(native.GetString(4), column.Collation))
                {
                    throw Unsupported("The native finite copy returned a different complete ordered domain.");
                }

                members[index] = FiniteText.Encoding.GetString(Convert.FromHexString(native.GetString(2)));
                nativeHex?.Set(index, native.GetString(5));
            }

            if (await native
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false)
                || await native
                    .NextResultAsync(cancellationToken)
                    .ConfigureAwait(false))
            {
                throw Unsupported("The native finite copy returned an unexpected additional member or result.");
            }

            owner.Validate(cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await owner
            .DisposeAsync(reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);
        owner.Validate(cancellationToken);
    }
}
