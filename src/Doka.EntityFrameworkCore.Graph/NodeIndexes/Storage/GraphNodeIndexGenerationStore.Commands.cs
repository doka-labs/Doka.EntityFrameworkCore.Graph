namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class GraphNodeIndexGenerationStore<TNodeKey>
    where TNodeKey : notnull
{
    private DbCommand Command()
    {
        var context = _binding.Context;
        var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        try
        {
            command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();

            if (context.Database.GetCommandTimeout() is { } timeout)
            {
                command.CommandTimeout = timeout;
            }

            return command;
        }
        catch
        {
            command.Dispose();

            throw;
        }
    }

    private async ValueTask<int> ExecuteAsync(
        DbCommand command,
        CancellationToken cancellationToken
    )
    {
        RequireWrite(cancellationToken);

        if (_binding.Context.Database.ProviderName is "Doka.EntityFrameworkCore.MySql")
        {
            // WHY: The qualified prepared wire path preserves binary GUID parameters with NO_BACKSLASH_ESCAPES.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var parameter = 0; parameter < command.Parameters.Count; parameter++)
            {
                var value = command.Parameters[parameter];

                if (value.Value is Guid
                    || value.DbType is DbType.Guid)
                {
                    await command
                        .PrepareAsync(cancellationToken)
                        .ConfigureAwait(false);

                    break;
                }
            }
        }

        // WHY: The real caller boundary must mark possible effects before native dispatch, including failed commands.
        var boundary = _session.MutationBoundary ?? throw Invalid("A private index write has no mutation boundary.");
        boundary.BeforePrivateEffect();
        var affected = await command
            .ExecuteNonQueryAsync(cancellationToken)
            .ConfigureAwait(false);

        Validate(cancellationToken);

        return affected;
    }

    // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
    // ADO.NET exchange them as object.
    private async Task InsertAsync(
        GraphRelationalMutationTable table,
        List<Dictionary<IProperty, object?>> rows,
        CancellationToken cancellationToken
    )
    {
        RequireWrite(cancellationToken);
        var command = Command();
        await using var commandDisposal = command.ConfigureAwait(false);
        var columns = rows[0]
            .Keys
            .ToArray();

        var names = new string[columns.Length];

        // WHY: A batch binds the same qualified native column order for every row.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var column = 0; column < columns.Length; column++)
        {
            names[column] = table.Column(columns[column]);
        }

        var tuples = new string[rows.Count];

        // WHY: Native parameter limits and the bounded caller batch control transient SQL/input buffering.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var row = 0; row < rows.Count; row++)
        {
            var parameters = new string[columns.Length];

            // WHY: Preserve the captured column order instead of relying on subsequent dictionary ordering.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var column = 0; column < columns.Length; column++)
            {
                parameters[column] = table.Bind(command, columns[column], rows[row][columns[column]]);
            }

            tuples[row] = $$"""({{string.Join(",", parameters)}})""";
        }

        command.CommandText = $$"""
            INSERT INTO {{table.Address}} ({{string.Join(",", names)}}) VALUES {{string.Join(",", tuples)}}
            """;

        var affected = await ExecuteAsync(command, cancellationToken)
            .ConfigureAwait(false);

        if (affected != rows.Count)
        {
            throw Invalid("An index insertion did not report its exact staged row count.");
        }
    }

    private async Task DeleteAsync(
        GraphRelationalMutationTable table,
        Guid generation,
        CancellationToken cancellationToken
    )
    {
        var command = Command();
        await using var commandDisposal = command.ConfigureAwait(false);
        var values = Scope(table);
        values.Add(Property(table, "Generation"), generation);
        var predicate = table.Match(command, values);
        var owner = Scope(_header);
        owner.Add(Property(_header, "IndexSlot"), 0);
        owner.Add(Property(_header, "ActiveGeneration"), generation);
        var active = _header.Match(command, owner);
        command.CommandText = $$"""
            DELETE FROM {{table.Address}} WHERE {{predicate}}
                AND NOT EXISTS (SELECT 1 FROM {{_header.Address}} WHERE {{active}})
            """;

        await ExecuteAsync(command, cancellationToken)
            .ConfigureAwait(false);
    }

    // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
    // ADO.NET exchange them as object.
    private Dictionary<IProperty, object?> NodeValues(
        Guid generation,
        GraphNodeIndexStoredNode<TNodeKey> node
    )
    {
        if (node.Ordinal < 0
            || node.NodeRank < 0
            || node.MinimumNodeRank < 0
            || node.Left is < 0
            || node.Right is < 0
            || (uint)node.SourceOrdinal >= (uint)_sources.Length
            || node.Coordinates.Length != _index.Dimensions
            || node.SortValues.Length != _tables.SortColumns.Count
            || node.SplitAxis < 0
            || (_index.Kind is GraphNodeIndexKind.Kd && node.SplitAxis >= _index.Dimensions)
            || !double.IsFinite(node.SplitValue))
        {
            throw Invalid("A staged node differs from its qualified flat index shape.");
        }

        var source = _sources[node.SourceOrdinal];
        var key = source.Key ?? throw Invalid("A stored index source has no canonical node key.");
        var components = GraphRelationalProjection.Split(key, node.Key);

        if (components.Length != _tables.NodeKeyColumns.Count)
        {
            throw Invalid("A stored node key does not match the complete mapped canonical coordinates.");
        }

        var values = Scope(_nodes);
        values.Add(Property(_nodes, "Generation"), generation);
        values.Add(Property(_nodes, "Ordinal"), node.Ordinal);
        values.Add(Property(_nodes, "NodeRank"), node.NodeRank);
        values.Add(Property(_nodes, "MinimumNodeRank"), node.MinimumNodeRank);
        values.Add(Property(_nodes, "SourceOrdinal"), node.SourceOrdinal);
        values.Add(Property(_nodes, "Left"), node.Left);
        values.Add(Property(_nodes, "Right"), node.Right);
        values.Add(Property(_nodes, "SplitAxis"), node.SplitAxis);
        values.Add(Property(_nodes, "SplitValue"), node.SplitValue);

        // WHY: Canonical key and axis ordinals are shared with EF's typed storage declarations.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var component = 0; component < components.Length; component++)
        {
            values.Add(Property(_nodes, _tables.NodeKeyColumns[component]), components[component]);
        }

        // WHY: Coordinate validation belongs before SQL dispatch; nonfinite values are not native codec fallbacks.
        for (var axis = 0; axis < node.Coordinates.Length; axis++)
        {
            var coordinate = node.Coordinates.Span[axis];

            if (!double.IsFinite(coordinate))
            {
                throw Invalid("A staged spatial coordinate must be finite.");
            }

            values.Add(Property(_nodes, "A" + axis.ToString(CultureInfo.InvariantCulture)), coordinate);
        }

        // WHY: Sort components retain their own mapped types, converters, collations and null contracts.
        for (var component = 0; component < node.SortValues.Length; component++)
        {
            values.Add(Property(_nodes, _tables.SortColumns[component]), node.SortValues.Span[component]);
        }

        return values;
    }
}
