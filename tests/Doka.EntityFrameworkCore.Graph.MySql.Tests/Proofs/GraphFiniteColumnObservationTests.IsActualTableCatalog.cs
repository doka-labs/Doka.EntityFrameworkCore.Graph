namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphFiniteColumnObservationTests
{
    private static bool IsActualTableCatalog(
        NativeCommandObservation command
    ) => command.Sql.StartsWith(
        "SELECT TABLE_SCHEMA, TABLE_NAME, TABLE_TYPE, ",
        StringComparison.Ordinal);

    private static bool IsFiniteObservation(
        string sql
    ) => sql.StartsWith(
            "BEGIN NOT ATOMIC DECLARE v TYPE OF ",
            StringComparison.Ordinal)
        || sql.StartsWith("SELECT `n`,CAST(`v` ^ 0 AS UNSIGNED),", StringComparison.Ordinal);

    private static async Task ConsumeProtectionAsync(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table,
        CancellationToken cancellationToken
    )
    {
        await using var read = await MySqlGraphNativeProtectionRead.OpenAsync(
            scope,
            table,
            [table.Property(nameof(NativeGraphInstance.Id))],
            new Dictionary<IProperty, object?>(),
            null,
            MySqlGraphWriterLock.Share,
            cancellationToken);

        while (await read.Reader.DbDataReader.ReadAsync(cancellationToken))
        {
            _ = read.Reader.DbDataReader.GetInt64(0);
        }

        // WHY: Release read before the following parent proof/frame finalization (await
        // read.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        await read.DisposeAsync();
        await read.CompleteAsync(cancellationToken);
    }

    private void ObserveNativeMember(
        DbDataReader data
    )
    {
        if (data.FieldCount == 6)
        {
            // WHY: Preserve the real SET64 protocol before the normative consumer rejects a row.
            // The controlled fixture fields contain no Host payload or connection information.
            _output.WriteLine(
                JsonSerializer.Serialize(
                    new
                    {
                        phase = "actual-native-member",
                        ordinal = data.GetValue(0),
                        number = data.GetValue(1),
                        hex = data.GetValue(2),
                        charset = data.GetValue(3),
                        collation = data.GetValue(4),
                        targetHex = data.GetValue(5),
                    }));
        }
    }

    // WHY: Releasing it runs database I/O (dropping the fixture database), which this code performs only through
    // asynchronous APIs; a synchronous Dispose could only block on that I/O.
    private sealed record FiniteFixture(
        NativeDatabase Database,
        NativeContext Context,
        IProperty ValueProperty,
        string[] Labels
    ) : IAsyncDisposable
    {
        /// <inheritdoc />
        public ValueTask DisposeAsync() => Database.DisposeAsync();
    }

    /// <summary>Stores numeric-or-text finite data independently of graph entity materialization.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FiniteValue
    {
        /// <summary>Gets or sets the actual fixture's physical identity.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets its finite native data.</summary>
        public string Value { get; set; } = string.Empty;
    }

    private sealed class MemberFault : DbCommandInterceptor
    {
        private readonly CancellationTokenSource? _cancellation;
        private readonly Exception? _cleanup;
        private readonly Action<DbDataReader>? _observe;
        private readonly Exception? _primary;
        private readonly bool _truncated;

        public MemberFault(
            Exception? primary,
            Exception? cleanup,
            bool truncated,
            Action<DbDataReader>? observe = null,
            CancellationTokenSource? cancellation = null
        )
        {
            _primary = primary;
            _cleanup = cleanup;
            _truncated = truncated;
            _observe = observe;
            _cancellation = cancellation;
        }

        internal bool Armed { get; set; }
        internal MemberFaultReader? Reader { get; private set; }

        /// <inheritdoc />
        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (Armed
                && Reader is null
                && IsFiniteObservation(command.CommandText))
            {
                Reader = new MemberFaultReader(result, _primary, _cleanup, _truncated, _observe);

                // WHY: Cancel the token actually supplied to the native consumer after real
                // execution. A managed wrapper throwing an OCE supplies no cancellation evidence.
                _cancellation?.Cancel();

                return ValueTask.FromResult<DbDataReader>(Reader);
            }

            return ValueTask.FromResult(result);
        }
    }
}
