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
            _ => Compose(graphShape, state.Graph),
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
            if (state.LogicalIdentity.Count != 1
                || state.Kind is not null
                || state.LogicalIdentity[0].Source != state.Source)
            {
                throw Invalid("A node token requires its one actual canonical source identity.");
            }

            var source = Source(state.Source);
            if (source.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode))
            {
                throw Invalid("The transported node identity has another source role.");
            }

            node = GraphValue.Specified(
                Compose(source.Key!, state.LogicalIdentity[0].Values, native: true)
                    is TNodeKey key
                    ? key
                    : throw Invalid("The canonical node identity has another declared key type."));
        }
        else if (state.Role is GraphVersionRole.Edge)
        {
            var source = Source(state.Source);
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

                edge = GraphValue.Specified(
                    Compose(source.Key!, state.LogicalIdentity[0].Values, native: true)
                        is TEdgeKey key
                        ? key
                        : throw Invalid("The canonical edge identity has another declared key type."));
            }
            else
            {
                if (state.LogicalIdentity.Count != 2
                    || state.Kind is not { } kind)
                {
                    throw Invalid("A simple-edge token requires both canonical endpoints and its structural kind.");
                }

                var from = Endpoint(state.LogicalIdentity[0]);
                var to = Endpoint(state.LogicalIdentity[1]);
                edge = GraphValue.Specified(
                    GraphRelationalSimpleEdgeIdentity<TNodeKey, TEdgeKey>.Constructor(from, to, kind));
            }
        }
        else
        {
            throw Invalid("The transported canonical identity has an unknown role.");
        }

        return new GraphVersionIdentityValues<TGraphKey, TNodeKey, TEdgeKey>(graph, node, edge);

        GraphSourceDescriptor Source(
            string path
        ) => binding.Descriptor.Sources.SingleOrDefault(source => source.Path == path)
            ?? throw Invalid("The transported identity source is not part of the configured definition.");

        TNodeKey Endpoint(
            GraphVersionIdentity identity
        )
        {
            var source = Source(identity.Source);
            if (source.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode))
            {
                throw Invalid("A simple-edge endpoint is not a canonical node source.");
            }

            return Compose(source.Key!, identity.Values, native: true) is TNodeKey key
                ? key
                : throw Invalid("The transported endpoint has another configured canonical key type.");
        }

        object Compose(
            GraphKeyDescriptor shape,
            IReadOnlyList<GraphVersionField> fields,
            bool native = false
        )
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
    }

    private static GraphMutationRejectedException Invalid(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);
}
