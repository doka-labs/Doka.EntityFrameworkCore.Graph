namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class GraphRelationalDbMutationInputStage
{
    private bool _projectionCreated;
    private bool _projectionCreatedInsideMarker;
    private string? _projectionTable;

    private async ValueTask<string> ProjectionCopySqlAsync(
        GraphRelationalInputProjectionLayout layout,
        string nativeSelect,
        CancellationToken cancellationToken
    )
    {
        if (layout.IsIdentity)
        {
            return $$"""INSERT INTO {{_table}} ({{_names}}) {{nativeSelect}}""";
        }

        _projectionTable = _sql.DelimitIdentifier(
            _workspace.TemporaryName(
                "dg_input_native_"
                + Guid
                    .NewGuid()
                    .ToString("N")));

        var fields = new string[layout.StoreTypes.Length + 1];
        fields[0] = _workspace.InputOrdinalSql(_ordinal, _integer.StoreType);
        var names = new string[layout.StoreTypes.Length];

        for (var physical = 0; physical < names.Length; physical++)
        {
            names[physical] = ProjectionColumn(physical);
            var representative = Array.IndexOf(layout.Ordinals, physical);
            var type = representative >= 0 && _columns[representative].NativeFacts is { } native
                ? $$"""
                {{_mutations.ImageColumnType(native.Value)}}{{_workspace.CollationSql(native.Value, _sql)}}
                """
                : layout.StoreTypes[physical];

            fields[physical + 1] = $$"""{{names[physical]}} {{type}} NULL""";
        }

        _projectionCreatedInsideMarker = _boundary is { HasQualifiedRollbackMarker: true, MarkerReleased: false };
        await CreateOwnedTableAsync(
                _workspace.CreateTemporaryTableSql(
                    _projectionTable,
                    string.Join(", ", fields)),
                () => _projectionCreated = true,
                cancellationToken)
            .ConfigureAwait(false);

        // WHY: Store each original native projection once before repeating any logical cell.
        // An outer SELECT alone can be flattened by an optimizer and reevaluate a volatile function.
        return $$"""INSERT INTO {{_projectionTable}} ({{string.Join(", ", names)}}) {{nativeSelect}}""";
    }

    private async Task CompleteProjectionCopyAsync(
        GraphRelationalInputProjectionLayout layout,
        CancellationToken cancellationToken
    )
    {
        if (layout.IsIdentity)
        {
            return;
        }

        var cells = new string[layout.Ordinals.Length];

        for (var index = 0; index < cells.Length; index++)
        {
            cells[index] = ProjectionColumn(layout.Ordinals[index]);
        }

        DbCommand? command = null;
        DbDataReader? reader = null;
        Exception? failure = null;

        try
        {
            command = _lease.CreateCommand(
                $$"""
                INSERT INTO {{_table}} ({{_names}}) SELECT {{string.Join(", ", cells)}}
                FROM {{_projectionTable}}
                ORDER BY {{_ordinal}}
                """,
                cancellationToken);

            // WHY: The native copy can exceed Int32 affected counts. Its completed relation,
            // not an ADO.NET RecordsAffected narrowing, supplies the subsequent exact Int64 count.
            reader = await command
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);

            if (await reader
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw Invalid("A native logical input copy unexpectedly returned a result row.");
            }

            Validate(cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await GraphReadCleanup
            .CaptureAsync(reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(
            await GraphReadCleanup
                .CaptureAsync(command, failure)
                .ConfigureAwait(false));

        GraphReadCleanup.Throw(
            await DisposeProjectionCopyAsync()
                .ConfigureAwait(false));
    }

    private string ProjectionColumn(
        int ordinal
    ) => _sql.DelimitIdentifier(
        "p"
        + ordinal.ToString(CultureInfo.InvariantCulture));

    private async ValueTask<Exception?> DisposeProjectionCopyAsync()
    {
        if (!_projectionCreated)
        {
            return null;
        }

        if (_projectionCreatedInsideMarker
            && _boundary.MarkerRolledBack
            && _workspace.CreationRollsBackWithSavepoint)
        {
            _projectionCreated = false;

            return null;
        }

        DbCommand? command = null;
        Exception? failure = null;

        try
        {
            command = _lease.CreateCleanupCommand(
                _workspace.DropTemporaryTableSql(
                    _projectionTable
                    ?? throw Invalid("A native projection capture lost its owned table address.")),
                CancellationToken.None);

            _ = await command
                .ExecuteNonQueryAsync(CancellationToken.None)
                .ConfigureAwait(false);

            _projectionCreated = false;
        }
        catch (Exception cleanup)
        {
            failure = cleanup;
        }

        return await GraphReadCleanup
            .CaptureAsync(command, failure)
            .ConfigureAwait(false);
    }
}
