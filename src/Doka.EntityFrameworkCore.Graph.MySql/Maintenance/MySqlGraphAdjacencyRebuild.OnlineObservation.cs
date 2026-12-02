namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphAdjacencyRebuild
{
    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>
    /// Reads committed ownership without creating a target, taking write locks or opening a transaction.
    /// </summary>
    internal static async Task<GraphOnlineRebuildObservation> ObserveOnlineAsync<TGraphKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphOnlineRebuildOperation? operation,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
    {
        binding.Validate();

        if (binding.Context.Database.CurrentTransaction is not null)
        {
            throw new InvalidOperationException("Observe committed online state outside the Host phase transaction.");
        }

        var execution = new GraphExecutionScope(binding.Options, cancellationToken);
        MySqlGraphSession? session = null;
        RelationalDataReader? reader = null;
        Exception? failure = null;
        var result = operation is null
            ? new GraphOnlineRebuildObservation(true, 0, 0, GraphOnlineRebuildStage.Cleaned, null, null)
            : default;

        try
        {
            session = await MySqlGraphSession
                .OpenAsync(binding.HostBinding, execution, false, cancellationToken)
                .ConfigureAwait(false);

            List<MySqlGraphParameter> parameters = [];
            var (table, sql) = OnlineScopeQuery(binding, parameters);
            reader = await MySqlGraphCommand
                .ReadAsync(session.ReadScope.Lease, execution, sql, parameters, cancellationToken)
                .ConfigureAwait(false);

            if (await reader
                .DbDataReader
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                result = GraphAdjacencyOnlineState.TryObserve(
                    new ObservedOnlineValues(OnlineRow(reader.DbDataReader, table)),
                    operation,
                    out var observed)
                    ? observed
                    : default;

                if (await reader
                    .DbDataReader
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false))
                {
                    throw Invalid("One complete graph scope returned ambiguous online ownership.");
                }
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await GraphReadCleanup
            .CaptureAsync(reader, failure)
            .ConfigureAwait(false);

        failure = await GraphReadCleanup
            .CaptureAsync(session, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);

        return result;
    }

    /// <summary>Selects every online coordinate of the complete graph scope header.</summary>
    private static (MySqlGraphMutationTable Table, string Sql) OnlineScopeQuery<TGraphKey>(
        GraphMutationBinding<TGraphKey> binding,
        List<MySqlGraphParameter> parameters
    )
        where TGraphKey : notnull
    {
        var descriptor = binding.Descriptor.Adjacency?.Tables.Single(table =>
                table.Role is GraphAdjacencyTableRole.Scope)
            ?? throw Invalid("Online observation requires its explicitly installed adjacency scope.");

        var metadata = binding.Context.Model.FindEntityType(descriptor.EntityName)
            ?? throw Invalid("The online scope has no actual model binding.");

        var table = new MySqlGraphMutationTable(metadata, binding.Context.GetService<ISqlGenerationHelper>());
        var values = OnlineScopeValues(binding, table);
        var names = new string[GraphAdjacencyOnlineState.ColumnCount];

        for (var index = 0; index < names.Length; index++)
        {
            var coordinate = (GraphAdjacencyOnlineCoordinate)index;
            names[index] = table.Column(table.Property(GraphAdjacencyOnlineState.ColumnName(coordinate)));
        }

        var columns = string.Join(", ", names);
        var sql = $$"""
            SELECT {{columns}} FROM {{table.Address}} WHERE {{table.Match(values, parameters)}}
            """;

        return (table, sql);
    }

    // WHY: Online coordinates carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them as
    // object.
    private static object?[] OnlineRow(
        DbDataReader reader,
        MySqlGraphMutationTable table
    )
    {
        var row = new object?[GraphAdjacencyOnlineState.ColumnCount];

        for (var index = 0; index < row.Length; index++)
        {
            row[index] = MySqlGraphValueReader.ReadValue(
                reader,
                index,
                table
                    .Property(GraphAdjacencyOnlineState.ColumnName((GraphAdjacencyOnlineCoordinate)index))
                    .GetRelationalTypeMapping());
        }

        return row;
    }

    // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
    // ADO.NET exchange them as object.
    private static Dictionary<IProperty, object?> OnlineScopeValues<TGraphKey>(
        GraphMutationBinding<TGraphKey> binding,
        MySqlGraphMutationTable table
    )
        where TGraphKey : notnull
    {
        var key = binding
            .Descriptor
            .Sources
            .Select(source => source.GraphKey)
            .FirstOrDefault(value => value is not null);

        var values = key is null
            ? [(byte)1]
            : MySqlGraphProjection.Split(key, binding.Graph.Key);

        var properties = table.Metadata.FindPrimaryKey()!.Properties;

        if (properties.Count != values.Length)
        {
            throw Invalid("The actual online scope differs from the complete graph key.");
        }

        var result = new Dictionary<IProperty, object?>(properties.Count);

        for (var index = 0; index < values.Length; index++)
        {
            result.Add(properties[index], values[index]);
        }

        return result;
    }

    /// <summary>Preserves native scalar materialization while sharing complete tuple interpretation.</summary>
    private readonly struct ObservedOnlineValues : IGraphAdjacencyOnlineValues
    {
        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private readonly object?[] _row;

        // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them
        // as object.
        public ObservedOnlineValues(
            object?[] row
        )
        {
            _row = row;
        }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        /// <inheritdoc />
        public object? Read(
            GraphAdjacencyOnlineCoordinate coordinate
        ) => _row[(int)coordinate];
    }
}
