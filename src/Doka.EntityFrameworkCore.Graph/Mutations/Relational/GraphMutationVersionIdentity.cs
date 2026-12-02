namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Validates transported canonical identities once while providers preserve native scalar decoding.</summary>
internal static class GraphMutationVersionIdentity
{
    internal static string CoordinateName(
        GraphKeyComponentDescriptor component,
        int index
    ) => index.ToString(CultureInfo.InvariantCulture)
        + "|"
        + (component.Property is { } property
            ? property.Metadata.DeclaringType.Name + ":" + property.Name
            : "$literal");

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    internal static GraphVersionIdentityValues<TGraphKey, TNodeKey, TEdgeKey> Bind<
        TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphVersionState state,
        Func<IProperty, object?, object?>? normalizeProvider = null
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        binding.Validate();
        if (!binding.HostBinding.ReferenceDomain.Equals(state.Domain))
        {
            throw Invalid("The transported canonical identity belongs to another definition or store.");
        }

        var graphShape = binding
            .Descriptor
            .Sources
            .Select(source => source.GraphKey)
            .FirstOrDefault(key => key is not null);

        var graphKey = graphShape switch
        {
            null => true switch
            {
                _ when state.Graph.Count == 0 => binding.Descriptor.FixedInstanceKey?.UntypedValue,
                _ => throw Invalid("A fixed instance token has an unexpected mapped key projection."),
            },
            _ => Compose(binding, graphShape, state.Graph, normalizeProvider, native: false),
        };

        if (graphKey is byte[] bytes)
        {
            graphKey = bytes.ToArray();
        }

        if (graphKey is not TGraphKey typedGraph)
        {
            throw Invalid("The transported instance key does not match the configured canonical key type.");
        }

        var graph = new GraphReference<TGraphKey>(state.Domain, typedGraph);
        GraphValue<TNodeKey> node = default;
        GraphValue<TEdgeKey> edge = default;

        // WHY: Keep validation and assignments flat; separate case scopes would add nesting to these role branches.
        // ReSharper disable once ConvertIfStatementToSwitchStatement
        if (state.Role is GraphVersionRole.Instance)
        {
            if (state.LogicalIdentity.Count != 0
                || state.Kind is not null)
            {
                throw Invalid("An instance token cannot carry a node or edge identity.");
            }
        }
        else if (state.Role is GraphVersionRole.Node)
        {
            node = BindNode<TGraphKey, TNodeKey>(binding, state, normalizeProvider);
        }
        else if (state.Role is GraphVersionRole.Edge)
        {
            edge = BindEdge<TGraphKey, TNodeKey, TEdgeKey>(binding, state, normalizeProvider);
        }
        else
        {
            throw Invalid("The transported canonical identity has an unknown role.");
        }

        return new GraphVersionIdentityValues<TGraphKey, TNodeKey, TEdgeKey>(graph, node, edge);
    }

    private static GraphValue<TNodeKey> BindNode<TGraphKey, TNodeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphVersionState state,
        Func<IProperty, object?, object?>? normalizeProvider
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
    {
        if (state.LogicalIdentity.Count != 1
            || state.Kind is not null
            || state.LogicalIdentity[0].Source != state.Source)
        {
            throw Invalid("A node token requires its one actual canonical source identity.");
        }

        var source = Source(binding, state.Source);
        if (source.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode))
        {
            throw Invalid("The transported node identity has another source role.");
        }

        return GraphValue.Specified(
            Compose(binding, source.Key!, state.LogicalIdentity[0].Values, normalizeProvider, native: true)
                is TNodeKey key
                ? key
                : throw Invalid("The canonical node identity has another declared key type."));
    }

    private static GraphValue<TEdgeKey> BindEdge<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphVersionState state,
        Func<IProperty, object?, object?>? normalizeProvider
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var source = Source(binding, state.Source);
        if (source.Kind is not GraphSourceKind.Edge)
        {
            throw Invalid("The transported edge identity has another source role.");
        }

        if (binding.Descriptor.IsMultigraph)
        {
            if (state.LogicalIdentity.Count != 1
                || state.Kind is not null
                || state.LogicalIdentity[0].Source != source.Path)
            {
                throw Invalid("A multigraph token requires its one canonical independent edge identity.");
            }

            return GraphValue.Specified(
                Compose(binding, source.Key!, state.LogicalIdentity[0].Values, normalizeProvider, native: true)
                    is TEdgeKey key
                    ? key
                    : throw Invalid("The canonical edge identity has another declared key type."));
        }

        if (state.LogicalIdentity.Count != 2
            || state.Kind is not { } kind)
        {
            throw Invalid("A simple-edge token requires both canonical endpoints and its structural kind.");
        }

        var from = Endpoint<TGraphKey, TNodeKey>(binding, state.LogicalIdentity[0], normalizeProvider);
        var to = Endpoint<TGraphKey, TNodeKey>(binding, state.LogicalIdentity[1], normalizeProvider);
        return GraphValue.Specified(
            GraphRelationalSimpleEdgeIdentity<TNodeKey, TEdgeKey>.Constructor(from, to, kind));
    }

    private static GraphSourceDescriptor Source<TGraphKey>(
        GraphMutationBinding<TGraphKey> binding,
        string path
    )
        where TGraphKey : notnull => binding.Descriptor.Sources.SingleOrDefault(source => source.Path == path)
        ?? throw Invalid("The transported identity source is not part of the configured definition.");

    private static TNodeKey Endpoint<TGraphKey, TNodeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphVersionIdentity identity,
        Func<IProperty, object?, object?>? normalizeProvider
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
    {
        var source = Source(binding, identity.Source);
        if (source.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode))
        {
            throw Invalid("A simple-edge endpoint is not a canonical node source.");
        }

        return Compose(binding, source.Key!, identity.Values, normalizeProvider, native: true) is TNodeKey key
            ? key
            : throw Invalid("The transported endpoint has another configured canonical key type.");
    }

    private static object Compose<TGraphKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphKeyDescriptor shape,
        IReadOnlyList<GraphVersionField> fields,
        Func<IProperty, object?, object?>? normalizeProvider,
        bool native
    )
        where TGraphKey : notnull
    {
        if (fields.Count != shape.Components.Count)
        {
            throw Invalid("The transported identity omits a complete canonical coordinate.");
        }

        var values = new object?[fields.Count];
        var mappings = binding.Context.GetService<IRelationalTypeMappingSource>();
        for (var index = 0; index < values.Length; index++)
        {
            var component = shape.Components[index];
            if (fields[index].Property != CoordinateName(component, index))
            {
                throw Invalid("The transported canonical coordinate differs from its configured projection.");
            }

            var mapping = component.Property is { } property
                ? property.Metadata.GetRelationalTypeMapping()
                : GraphRelationalProjection.NativeMapping(component, mappings);

            var value = native && component.Property is { } origin && normalizeProvider is not null
                ? normalizeProvider(origin.Metadata, fields[index].Value)
                : GraphScalarValueCodec.Clone(fields[index].Value);

            var provider = mapping.Converter?.ProviderClrType ?? mapping.ClrType;
            if (value is not null
                && !provider.IsInstanceOfType(value))
            {
                throw Invalid("The transported identity scalar has another configured provider type.");
            }

            values[index] = mapping.Converter is { } converter
                ? converter.ConvertFromProvider(value)
                : value;
        }

        return GraphRelationalProjection.Compose(shape, values);
    }

    private static GraphMutationRejectedException Invalid(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);
}
