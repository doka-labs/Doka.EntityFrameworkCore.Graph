namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphCompactReferenceTests
{
    private static Dictionary<string, object> ScopeValues(
        GraphModelDescriptor descriptor
    )
    {
        var values = new Dictionary<string, object>(StringComparer.Ordinal);
        var key = descriptor.Sources.First(source => source.GraphKey is not null)
            .GraphKey!;

        var indexedComponents = key.Components;

        // WHY: Populate native scope columns in the declared component order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var componentIndex = 0; componentIndex < indexedComponents.Count; componentIndex++)
        {
            var component = indexedComponents[componentIndex];
            values.Add(
                "S" + component.Index.ToString(CultureInfo.InvariantCulture),
                component.Path[^1] switch
                {
                    nameof(ScopeKey.Domain) => (object)(byte)2,
                    nameof(ScopeKey.Tenant) => 11L,
                    nameof(ScopeKey.Graph) => 7L,
                    _ => throw new InvalidOperationException("The fixture omitted a complete actual scope coordinate."),
                });
        }

        return values;
    }

    /// <summary>Executes independent native setup using actual mappings and delimited identifiers.</summary>
    private static async Task<int> ExecuteAsync(
        NativeContext host,
        string sql,
        List<MySqlGraphParameter> parameters,
        CancellationToken cancellationToken
    )
    {
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = sql;

        // WHY: Bind native setup parameters in the supplied list order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < parameters.Count; index++)
        {
            var value = parameters[index];
            command.Parameters.Add(value.Mapping.CreateParameter(command, value.Name, value.Value, value.IsNullable));
        }

        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static Task<int> PutOriginalAsync(
        NativeContext host,
        string name,
        CancellationToken cancellationToken,
        string? target = null
    )
    {
        var entity = host.Model.FindEntityType(typeof(OriginalB))!;
        var guid = entity.FindProperty(nameof(OriginalB.Physical))!.GetRelationalTypeMapping();
        var text = entity.FindProperty(nameof(OriginalB.Name))!.GetRelationalTypeMapping();

        return ExecuteAsync(
            host,
            """
            INSERT INTO `MapOriginalB` (`Graph`,`Tenant`,`Physical`,`Name`,`From`,`To`,`Enabled`)
            VALUES (7,11,@physical,@name,@from,@to,1)
            """,
            [
                new MySqlGraphParameter("physical", guid, s_original, false),
                new MySqlGraphParameter("name", text, name, false),
                new MySqlGraphParameter("from", text, FirstName, false),
                new MySqlGraphParameter("to", text, target ?? FirstName, false),
            ],
            cancellationToken);
    }

    private static ValueTask<ulong> ResolveAsync(
        MySqlGraphWriteProtection protection,
        ulong generation,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        CancellationToken cancellationToken
    ) => source.Kind is GraphSourceKind.Edge
        ? MySqlGraphCompactReferences.ResolveOriginalAsync(protection, generation, source, root, row, cancellationToken)
        : MySqlGraphCompactReferences.ResolveNodeAsync(protection, generation, source, root, row, cancellationToken);

    private static GraphSourceDescriptor Source(
        GraphModelDescriptor descriptor,
        bool original
    ) => descriptor.Sources.Single(source => original
        ? source.Metadata.ClrType == typeof(OriginalB)
        : source.Kind is GraphSourceKind.HostNode);

    private static GraphAdjacencyTableRole Role(
        bool original
    ) => original
        ? GraphAdjacencyTableRole.CompactOriginal
        : GraphAdjacencyTableRole.CompactNode;

    private static string IncludeNoAutoValueOnZero(
        string mode
    )
    {
        if (mode
            .Split(',')
            .Contains("NO_AUTO_VALUE_ON_ZERO", StringComparer.Ordinal))
        {
            return mode;
        }

        return mode.Length is 0
            ? "NO_AUTO_VALUE_ON_ZERO"
            : mode + ",NO_AUTO_VALUE_ON_ZERO";
    }

    private static async Task<string> StringAsync(
        NativeContext host,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = sql;

        return (string)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    private static async Task<ulong> UnsignedAsync(
        NativeContext host,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);

        return reader.GetFieldValue<ulong>(0);
    }

    /// <summary>
    /// Builds an explicit independent native NULL/zero fixture row, not a product allocation decoder.
    /// </summary>
    private static Dictionary<string, object?> NativeMapValues(
        GraphModelDescriptor descriptor,
        bool original,
        ulong generation,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row
    )
    {
        var values = ScopeValues(descriptor)
            .ToDictionary(
                pair => pair.Key,
                pair => (object?)pair.Value,
                StringComparer.Ordinal);

        values.Add("Generation", generation);
        var key = source.Key!;

        if (!original
            || descriptor.IsMultigraph)
        {
            var prefix = original
                ? "L"
                : "N";

            var parts = root.Components(key, row);

            for (var index = 0; index < parts.Length; index++)
            {
                values.Add(prefix + index.ToString(CultureInfo.InvariantCulture), parts[index]);
            }
        }

        IReadOnlyList<GraphPropertyDescriptor> principal;
        IReadOnlyList<GraphPropertyDescriptor> witness;

        if (original)
        {
            var bound = descriptor.Adjacency!.Originals.Single(candidate =>
                candidate.SourcePaths.Contains(source.Path));

            values.Add("Source", bound.Slot);
            principal = bound.ScopedPrincipalTuple;
            witness = bound.WitnessTuple;
        }
        else
        {
            var bound = descriptor.Adjacency!.Endpoints.Single(candidate =>
                candidate.Side is GraphAdjacencyEndpointSide.Node);

            principal = bound.PrincipalTuple;
            witness = bound.WitnessTuple;
        }

        for (var index = 0; index < principal.Count; index++)
        {
            values[witness[index].Name] = root.Value(row, principal[index].Metadata);
        }

        return values;
    }

    private static Task<int> NativeInsertAsync(
        NativeContext host,
        GraphAdjacencyTableDescriptor table,
        IReadOnlyDictionary<string, object?> values,
        CancellationToken cancellationToken
    )
    {
        var metadata = host.Model.FindEntityType(table.EntityName)!;
        var store = StoreObjectIdentifier.Table(table.TableName, table.Schema);
        var sql = host.GetService<ISqlGenerationHelper>();
        List<string> columns = [];
        List<string> slots = [];
        List<MySqlGraphParameter> parameters = [];

        foreach (var property in metadata.GetProperties())
        {
            var name = "value" + parameters.Count.ToString(CultureInfo.InvariantCulture);
            var value = values.GetValueOrDefault(property.Name);
            parameters.Add(
                new MySqlGraphParameter(
                    name,
                    property.GetRelationalTypeMapping(),
                    value,
                    value is null || property.IsNullable));

            columns.Add(sql.DelimitIdentifier(property.GetColumnName(store)!));
            slots.Add($$"""@{{name}}""");
        }

        return ExecuteAsync(
            host,
            $$"""
            INSERT INTO {{sql.DelimitIdentifier(table.TableName, table.Schema)}}
            ({{string.Join(", ", columns)}}) VALUES ({{string.Join(", ", slots)}})
            """,
            parameters,
            cancellationToken);
    }

    /// <summary>
    /// Builds another real parent/map tuple for independent native interference and conflict controls.
    /// </summary>
    private static async Task<Dictionary<string, object?>> OtherMapValuesAsync(
        NativeContext host,
        MySqlGraphWriteProtection protection,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        MySqlGraphRows<object?[]> rows,
        CancellationToken cancellationToken
    )
    {
        if (source.Kind is not GraphSourceKind.Edge)
        {
            return NativeMapValues(
                protection.Descriptor,
                original: false,
                protection.GenerationState.TargetGeneration!.Value,
                source,
                root,
                rows[1]);
        }

        var metadata = host.Model.FindEntityType(typeof(OriginalA))!;
        var mapping = metadata.FindProperty(nameof(OriginalA.Physical))!.GetRelationalTypeMapping();
        await ExecuteAsync(
            host,
            """
            INSERT INTO `MapOriginalA` (`Graph`,`Tenant`,`Physical`,`Name`,`From`,`To`,`Enabled`)
            VALUES (7,11,@id,'other','isolate','isolate',1)
            """,
            [new MySqlGraphParameter("id", mapping, new Guid("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"), false)],
            cancellationToken);

        var otherSource = protection.Descriptor.Sources.Single(candidate =>
            candidate.Metadata.ClrType == typeof(OriginalA));

        using var otherRoot = MySqlGraphWriterSourceQuery.BindScope(
            protection.Frame,
            otherSource,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var otherRows = await otherRoot.ReadAsync(protection.Frame.Execution, 8, cancellationToken);
        var row = Assert.Single(
            Assert.IsType<MySqlGraphRows<object?[]>>(otherRows)
                .Rows);

        return NativeMapValues(
            protection.Descriptor,
            original: true,
            protection.GenerationState.TargetGeneration!.Value,
            otherSource,
            otherRoot,
            row);
    }

    /// <summary>Reads an expected native identity through the complete independently bound fixture tuple.</summary>
    private static async Task<ulong> NativeIdentityAsync(
        NativeContext host,
        GraphAdjacencyTableDescriptor table,
        IReadOnlyDictionary<string, object?> expected,
        string generated,
        CancellationToken cancellationToken
    )
    {
        var metadata = host.Model.FindEntityType(table.EntityName)!;
        var store = StoreObjectIdentifier.Table(table.TableName, table.Schema);
        var sql = host.GetService<ISqlGenerationHelper>();
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.Database.CurrentTransaction?.GetDbTransaction();
        List<string> predicates = [];

        foreach (var (propertyName, value) in expected)
        {
            var property = metadata.FindProperty(propertyName)!;
            var name = "key" + command.Parameters.Count.ToString(CultureInfo.InvariantCulture);
            command.Parameters.Add(
                property
                    .GetRelationalTypeMapping()
                    .CreateParameter(
                        command,
                        name,
                        value,
                        value is null || property.IsNullable));

            predicates.Add($$"""{{sql.DelimitIdentifier(property.GetColumnName(store)!)}} = @{{name}}""");
        }

        command.CommandText = $$"""
            SELECT {{
                sql.DelimitIdentifier(metadata.FindProperty(generated)!.GetColumnName(store)!)
            }} FROM {{sql.DelimitIdentifier(table.TableName, table.Schema)}}
            WHERE {{string.Join(" AND ", predicates)}}
            """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        var result = reader.GetFieldValue<ulong>(0);

        if (await reader.ReadAsync(cancellationToken))
        {
            throw new InvalidOperationException("The independent complete native map tuple was not unique.");
        }

        return result;
    }

    private static GraphBinding CreateBinding(
        NativeContext host,
        bool named,
        ScopeKey? scope = null
    ) => named
        ? host
            .Graph<NamedMapGraph>()
            .InGraph(scope ?? s_scope)
            .Mutations()
            .Binding
            .HostBinding
        : host
            .Graph<SimpleMapGraph>()
            .InGraph(scope ?? s_scope)
            .Mutations()
            .Binding
            .HostBinding;

    private static async Task OpenAsync(
        NativeContext host,
        CancellationToken cancellationToken
    )
    {
        await host.Database.OpenConnectionAsync(cancellationToken);
        await MySqlTestSessionFacts.ApplySnapshotProfileAsync(host, false, cancellationToken);
    }

    private static string Table(
        NativeContext context,
        GraphModelDescriptor descriptor,
        GraphAdjacencyTableRole role
    )
    {
        var table = descriptor.Adjacency!.Tables.Single(table => table.Role == role);

        return context
            .GetService<ISqlGenerationHelper>()
            .DelimitIdentifier(table.TableName, table.Schema);
    }
}
