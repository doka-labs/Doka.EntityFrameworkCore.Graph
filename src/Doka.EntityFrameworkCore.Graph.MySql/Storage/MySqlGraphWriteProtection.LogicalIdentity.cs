namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class MySqlGraphWriteProtection
{
    private Dictionary<IProperty, object?> EdgeAddress(
        GraphSourceDescriptor source,
        ProtectedRow from,
        ProtectedRow to,
        EdgeKind kind
    )
    {
        var values = ScopeValues(source);
        AddEndpointValues(values, source.SourceKey!, from);
        AddEndpointValues(values, source.TargetKey!, to);

        if (source.EdgeKind is { } discriminator)
        {
            var mapped = MySqlGraphOriginalIdentity.KindConstant(source, kind);

            values[discriminator.Metadata] = mapped.Value;
        }

        return values;
    }

    private static void AddEndpointValues(
        Dictionary<IProperty, object?> values,
        GraphKeyDescriptor endpoint,
        ProtectedRow principal
    )
    {
        if (endpoint.BindingKind is GraphEndpointBindingKind.PrincipalJoin)
        {
            for (var index = 0; index < endpoint.DependentForeignKey.Count; index++)
            {
                values[endpoint.DependentForeignKey[index].Metadata] =
                    principal.Value(endpoint.PrincipalKey[index].Metadata);
            }
        }
        else
        {
            var parts = principal.Root.Components(principal.Source.Key!, principal.Values);

            for (var index = 0; index < endpoint.Components.Count; index++)
            {
                if (endpoint.Components[index].Property is { } property)
                {
                    values[property.Metadata] = parts[index];
                }
            }
        }
    }

    private async Task LockLogicalAsync<TEdgeKey>(
        TEdgeKey key,
        CancellationToken cancellationToken
    )
        where TEdgeKey : notnull
    {
        if (Descriptor.Adjacency is not { } adjacency)
        {
            return;
        }

        var table = _tables[Descriptor.IsMultigraph
            ? GraphAdjacencyTableRole.MultiOwner
            : GraphAdjacencyTableRole.SimpleArc];

        // WHY: LockLogicalAsync walks GenerationState.Generations in stored order, completing each native operation
        // before advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < GenerationState.Generations.Count; index++)
        {
            var generation = GenerationState.Generations[index];

            if (GenerationState.IsPartialOnlineGeneration(generation))
            {
                // WHY: The complete active guard protects the logical address. A partial target
                // may not yet contain either compact endpoint and cannot supply a before proof.
                continue;
            }

            var values = ScopeValues(table);
            values.Add(table.Property("Generation"), generation);
            Dictionary<IProperty, object?>? reverse = null;

            if (Descriptor.IsMultigraph)
            {
                AddLogicalIdentity(table, values, key);
            }
            else
            {
                values.Add(table.Property("Kind"), (byte)_addressKind!.Value);
                var from = _addressFrom!;
                var to = _addressTo!;

                if (adjacency.Tables.Any(role => role.Role is GraphAdjacencyTableRole.CompactNode))
                {
                    values.Add(
                        table.Property("FromNode"),
                        await FindCompactNodeAsync(
                                from,
                                generation,
                                cancellationToken)
                            .ConfigureAwait(false));

                    values.Add(
                        table.Property("ToNode"),
                        await FindCompactNodeAsync(
                                to,
                                generation,
                                cancellationToken)
                            .ConfigureAwait(false));

                    reverse = SwappedCompact(table, values);
                }
                else
                {
                    reverse = AddEndpointAddresses(values, from, to);
                }
            }

            var guardIndex = await MySqlGraphNativeIndexQualification
                .QualifyIndexAsync(
                    Frame,
                    table,
                    values.Keys.ToArray(),
                    cancellationToken)
                .ConfigureAwait(false);

            // WHY: Both undirected addresses enter one native primary-index range query. No CLR
            // string/Guid ordering, componentwise Min/Max or ORDER BY-only locking claim is used.
            await DrainAsync(table, values, reverse, guardIndex, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    // WHY: Logical identity components carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange
    // them as object.
    private void AddLogicalIdentity<TEdgeKey>(
        MySqlGraphMutationTable table,
        Dictionary<IProperty, object?> values,
        TEdgeKey key
    )
        where TEdgeKey : notnull
    {
        var identity = Descriptor.Sources.First(source => source.Kind is GraphSourceKind.Edge)
            .Key!;

        var parts = MySqlGraphProjection.Split(identity, key);

        for (var component = 0; component < parts.Length; component++)
        {
            values.Add(
                table.Property("L" + component.ToString(CultureInfo.InvariantCulture)),
                parts[component]);
        }
    }

    // WHY: Address values carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them as object.
    private Dictionary<IProperty, object?>? SwappedCompact(
        MySqlGraphMutationTable table,
        Dictionary<IProperty, object?> values
    ) => _arcs.Count == 2
        ? new Dictionary<IProperty, object?>(values)
        {
            [table.Property("FromNode")] = values[table.Property("ToNode")],
            [table.Property("ToNode")] = values[table.Property("FromNode")],
        }
        : null;

    // WHY: Address values carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them as object.
    /// <summary>Adds the decoded endpoint coordinates; returns the reverse address of a two-arc edge.</summary>
    private Dictionary<IProperty, object?>? AddEndpointAddresses(
        Dictionary<IProperty, object?> values,
        ProtectedRow from,
        ProtectedRow to
    )
    {
        var reverse = _arcs.Count == 2
            ? new Dictionary<IProperty, object?>(values)
            : null;

        // WHY: A reused narrow Host anchor can have a different CLR type from the
        // canonical node key. Logical locking and actual insertion share one native
        // endpoint decoder, including its independent canonical equality coordinates.
        MySqlGraphAdjacencyStore.AddEndpointValues(values, this, from, GraphAdjacencyEndpointSide.From);
        MySqlGraphAdjacencyStore.AddEndpointValues(values, this, to, GraphAdjacencyEndpointSide.To);

        if (reverse is not null)
        {
            MySqlGraphAdjacencyStore.AddEndpointValues(reverse, this, to, GraphAdjacencyEndpointSide.From);
            MySqlGraphAdjacencyStore.AddEndpointValues(reverse, this, from, GraphAdjacencyEndpointSide.To);
        }

        return reverse;
    }

    private ValueTask<ulong> FindCompactNodeAsync(
        ProtectedRow node,
        ulong generation,
        CancellationToken cancellationToken
    ) => MySqlGraphCompactReferences.GetNodeAsync(
        this,
        generation,
        node.Source,
        node.Root,
        node.Values,
        cancellationToken);
}
