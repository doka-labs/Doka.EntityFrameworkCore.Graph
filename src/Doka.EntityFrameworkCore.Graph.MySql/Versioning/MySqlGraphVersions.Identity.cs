namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphVersions
{
    private static string CoordinateName(
        GraphKeyComponentDescriptor component,
        int index
    ) =>
        GraphMutationVersionIdentity.CoordinateName(component, index);

    private static GraphVersionIdentity CaptureIdentity(
        MySqlGraphWriteProtection protection,
        MySqlGraphWriteProtection.ProtectedRow row
    )
    {
        var shape = row.Source.Key ?? throw Invalid("A canonical version identity has no declared key shape.");
        var parts = row.Root.Components(shape, row.Values);
        var mappings = protection.Binding.Context.GetService<IRelationalTypeMappingSource>();

        return new GraphVersionIdentity(
            row.Source.Path,
            shape
                .Components
                .Select((component, index) =>
                    new GraphVersionField(
                        CoordinateName(component, index),
                        component.Property is { } property
                            ? row.NativeValue(property.Metadata)
                            : Provider(MySqlGraphProjection.NativeMapping(component, mappings), parts[index])))
                .ToArray());
    }

    private static async ValueTask<(IReadOnlyList<GraphVersionIdentity> Identities, EdgeKind? Kind)>
        CaptureLogicalIdentityAsync(
            MySqlGraphWriteProtection protection,
            GraphVersionRole role,
            MySqlGraphWriteProtection.ProtectedRow? row,
            CancellationToken cancellationToken
        )
    {
        if (role is GraphVersionRole.Instance)
        {
            return ([], null);
        }

        if (row is null)
        {
            throw Invalid("A version's canonical logical identity requires its actual current owner.");
        }

        if (role is GraphVersionRole.Node
            || protection.Descriptor.IsMultigraph)
        {
            return ([CaptureIdentity(protection, row)], null);
        }

        using var endpoints = await protection
            .ReadOriginalEndpointsAsync(
                row.Source,
                row.Root,
                row.Values,
                cancellationToken)
            .ConfigureAwait(false);

        return ([CaptureIdentity(protection, endpoints.From), CaptureIdentity(protection, endpoints.To)],
            endpoints.Kind);
    }

    private static async ValueTask RequireLogicalIdentityAsync(
        MySqlGraphMutationScope scope,
        GraphBinding binding,
        GraphVersionState expected,
        GraphVersionState actual,
        CancellationToken cancellationToken
    )
    {
        if (expected.LogicalIdentity.Count != actual.LogicalIdentity.Count
            || expected.Kind != actual.Kind)
        {
            throw Conflict("The supplied version has another complete canonical logical identity.");
        }

        for (var index = 0; index < actual.LogicalIdentity.Count; index++)
        {
            var current = actual.LogicalIdentity[index];
            var supplied = expected.LogicalIdentity[index];
            if (supplied.Source != current.Source
                || supplied.Values.Count != current.Values.Count)
            {
                throw Conflict("The supplied canonical identity belongs to another declared source shape.");
            }

            var source = binding.Descriptor.Sources.Single(candidate => candidate.Path == current.Source);
            var shape = source.Key ?? throw Invalid("The actual canonical key shape is absent.");
            for (var component = 0; component < shape.Components.Count; component++)
            {
                if (supplied.Values[component].Property != current.Values[component].Property)
                {
                    throw Conflict("The supplied canonical identity has another coordinate projection.");
                }

                var selected = shape.Components[component];
                if (selected.Property is { } property)
                {
                    await RequireScalarAsync(
                            scope,
                            binding,
                            property.Metadata,
                            supplied.Values[component].Value,
                            current.Values[component].Value,
                            cancellationToken,
                            raw: true)
                        .ConfigureAwait(false);
                }
                else
                {
                    var mapping = MySqlGraphProjection.NativeMapping(
                        selected,
                        binding.Context.GetService<IRelationalTypeMappingSource>());

                    await RequireProviderScalarAsync(
                            scope,
                            mapping,
                            selected.NativeValue?.Collation,
                            supplied.Values[component].Value,
                            current.Values[component].Value,
                            cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }
    }

    internal static GraphVersionIdentityValues<TGraphKey, TNodeKey, TEdgeKey> BindIdentity<
        TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphVersionState state
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull =>
        GraphMutationVersionIdentity.Bind<TGraphKey, TNodeKey, TEdgeKey>(
            binding,
            state,
            static (property, value) => MySqlGraphValueReader.ProviderValue(property, value));
}

internal sealed partial class MySqlGraphMutationExecutor
{
    public GraphVersionIdentityValues<TGraphKey, TNodeKey, TEdgeKey> BindVersionIdentity<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphVersionState state
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull =>
        MySqlGraphVersions.BindIdentity<TGraphKey, TNodeKey, TEdgeKey>(binding, state);
}
