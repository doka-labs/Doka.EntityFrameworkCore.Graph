namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Observes actual native index rows without asserting an access path or uniqueness policy.</summary>
internal static class MySqlGraphNativeIndexFacts
{
    /// <summary>Consumes genuine catalog rows on the caller's existing frame and metadata lifetime.</summary>
    internal static Task ReadAsync(
        MySqlGraphMutationScope frame,
        IEntityType metadata,
        Action<Row> consume,
        CancellationToken cancellationToken
    ) => ReadCoreAsync(new MySqlGraphNativeMetadataReader(frame), metadata, consume, null, cancellationToken);

    /// <summary>Applies a complete-inventory policy before the original EF reader owner is released.</summary>
    internal static Task ReadAsync(
        MySqlGraphMutationScope frame,
        IEntityType metadata,
        Action<Row> consume,
        Action complete,
        CancellationToken cancellationToken
    ) => ReadCoreAsync(new MySqlGraphNativeMetadataReader(frame), metadata, consume, complete, cancellationToken);

    /// <summary>Uses the same genuine inventory under an existing read-session metadata owner.</summary>
    internal static Task ReadAsync(
        MySqlGraphSession session,
        IEntityType metadata,
        Action<Row> consume,
        Action complete,
        CancellationToken cancellationToken
    ) => ReadCoreAsync(new MySqlGraphNativeMetadataReader(session), metadata, consume, complete, cancellationToken);

    private static async Task ReadCoreAsync(
        MySqlGraphNativeMetadataReader owner,
        IEntityType metadata,
        Action<Row> consume,
        Action? complete,
        CancellationToken cancellationToken
    )
    {
        owner.Validate(cancellationToken);

        var table = RequireIndexTable(owner, metadata);

        // WHY: Initial access path selection precedes the real table read. A concurrent schema
        // change can still alter uniqueness until that read holds the table metadata lock.
        var facts = owner.Scope?.GetNativeTableFactsCache();
        var cache = facts?.CanRetainIndexes(owner, table) is true
            ? facts
            : null;

        if (TryReplayIndexes(owner, table, cache, consume, complete, cancellationToken))
        {
            return;
        }

        var observed = cache is null
            ? null
            : new List<Row>();

        var runtime = await owner
            .RuntimeFactsAsync(cancellationToken)
            .ConfigureAwait(false);

        var parameters = IndexInventoryParameters(owner, table);
        RelationalDataReader? reader = null;
        Exception? failure = null;

        try
        {
            var dispatched = await owner
                .ReadAsync(IndexInventorySql(runtime.IsMariaDb), parameters, cancellationToken)
                .ConfigureAwait(false);

            reader = dispatched.Reader;
            var data = MySqlGraphNativeMetadataReader.RequireNativeProjection(dispatched.NativeReader);

            if (data.FieldCount != 8)
            {
                throw Unqualified("The genuine native index inventory returned an unexpected projection.");
            }

            while (await data
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                owner.Validate(cancellationToken);

                if (owner.Scope is { } frame)
                {
                    // WHY: Retain mutation inventory accounting; read qualification examines no graph transition.
                    frame.Execution.AcquireTransition();
                }

                var row = IndexRow(data, runtime.IsMariaDb);
                observed?.Add(row);
                consume(row);
            }

            if (await data
                .NextResultAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw Unqualified("The native index inventory returned an unexpected additional result.");
            }

            owner.Validate(cancellationToken);
            complete?.Invoke();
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

        if (observed is not null)
        {
            cache!.StoreIndexes(owner, table, observed.ToArray(), cancellationToken);
        }
    }

    private static StoreObjectIdentifier RequireIndexTable(
        MySqlGraphNativeMetadataReader owner,
        IEntityType metadata
    )
    {
        if (!ReferenceEquals(metadata.Model, owner.Context.Model))
        {
            throw Unqualified("The native index inventory belongs to another actual mapped model.");
        }

        var table = StoreObjectIdentifier.Create(metadata, StoreObjectType.Table)
            ?? throw Unqualified("A native index inventory requires its actual physical table.");

        owner.RequireTransaction();

        return table;
    }

    /// <summary>Replays the index rows a forward scope already observed for the table.</summary>
    /// <returns><see langword="false" /> when the rows must be read from the catalog.</returns>
    private static bool TryReplayIndexes(
        MySqlGraphNativeMetadataReader owner,
        StoreObjectIdentifier table,
        MySqlGraphNativeTableFacts.Cache? cache,
        Action<Row> consume,
        Action? complete,
        CancellationToken cancellationToken
    )
    {
        // WHY: Within one forward scope the held metadata locks keep the index inventory of a consumed table fixed,
        // so a repeated qualification replays the observed rows instead of one catalog read per Host row.
        if (cache is null
            || !cache.TryGetIndexes(owner, table, cancellationToken, out var cached))
        {
            return false;
        }

        // WHY: Keep ordered index access to replay the catalog rows in their observed order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < cached.Length; index++)
        {
            owner.Validate(cancellationToken);

            // WHY: Retain mutation inventory accounting; read qualification examines no graph transition.
            owner.Scope!.Execution.AcquireTransition();
            consume(cached[index]);
        }

        complete?.Invoke();
        owner.Validate(cancellationToken);

        return true;
    }

    private static string IndexInventorySql(
        bool isMariaDb
    )
    {
        var visibility = isMariaDb
            ? "IGNORED"
            : "IS_VISIBLE";

        return $$"""
            SELECT INDEX_NAME,SEQ_IN_INDEX,COLUMN_NAME,SUB_PART,NON_UNIQUE,INDEX_TYPE,COLLATION,
            {{visibility}} FROM information_schema.STATISTICS WHERE TABLE_SCHEMA=COALESCE(@schema,
            DATABASE()) AND TABLE_NAME=@table ORDER BY INDEX_NAME,SEQ_IN_INDEX
            """;
    }

    private static MySqlGraphParameter[] IndexInventoryParameters(
        MySqlGraphNativeMetadataReader owner,
        StoreObjectIdentifier table
    )
    {
        var mapping = owner
                .Context
                .GetService<IRelationalTypeMappingSource>()
                .FindMapping(typeof(string))
            ?? throw Unqualified("Native index metadata requires the actual native text parameter mapping.");

        return
        [
            new MySqlGraphParameter("schema", mapping, table.Schema, true),
            new MySqlGraphParameter("table", mapping, table.Name, false),
        ];
    }

    internal static Row IndexRow(
        MySqlDataReader data,
        bool isMariaDb
    )
    {
        // WHY: The reader is not sequential, so ReadAsync has the row in memory and the synchronous getter does
        // not block; the async overload would only add a state machine per cell.
        // https://learn.microsoft.com/dotnet/api/system.data.common.dbdatareader.isdbnullasync
        var visible = data.IsDBNull(7)
            ? null
            : data.GetString(7);

        var ignored = (isMariaDb, visible) switch
        {
            (true, "NO") or (false, "YES") => "NO",
            (true, "YES") or (false, "NO") => "YES",
            _ => throw Unqualified("The actual native index visibility is not qualified."),
        };

        return new Row(
            data.GetString(0),
            data.GetInt32(1),
            data.IsDBNull(2)
                ? null
                : data.GetString(2),
            data.IsDBNull(3)
                ? null
                : data.GetInt64(3),
            data.GetInt32(4) == 0,
            data.GetString(5),
            data.IsDBNull(6)
                ? null
                : data.GetString(6),
            ignored);
    }

    private static GraphQueryException Unqualified(
        string message
    ) => new(GraphQueryFailureReason.QualificationUndetermined, message);

    /// <summary>Retains only observed index facets; an empty stream proves no expected index.</summary>
    internal readonly record struct Row(
        string Name,
        int Position,
        string? Column,
        long? Prefix,
        bool Unique,
        string Type,
        string? Direction,
        string Ignored
    );
}
