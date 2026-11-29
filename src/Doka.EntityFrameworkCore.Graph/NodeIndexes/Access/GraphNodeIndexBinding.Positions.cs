namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphNodeIndexBinding<TGraphKey, TNodeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
{
    private static readonly ConditionalWeakTable<GraphModelDescriptor, MappingFingerprint> s_mappings = new();

    /// <summary>Binds independent page calls to the same complete graph, mapping, index and generation.</summary>
    internal string PositionBinding(
        Guid generation
    )
    {
        Validate();
        var definition = Execution.Descriptor;
        var address = Host.ReferenceDomain.StoreAddress;
        var key = definition.Sources.FirstOrDefault(source => source.Kind is GraphSourceKind.Instance)
                ?.GraphKey
            ?? definition
                .Sources
                .Select(source => source.GraphKey)
                .FirstOrDefault(value => value is not null);

        var components = key is { } mapped
            ? GraphQueryKeyBinding.Read(mapped, Graph.Key)
            : GraphQueryKeyBinding.ReadFixed(definition.NativeFacts?.FixedInstanceKey, Graph.Key);

        // WHY: Reuse the shared scalar/converter protocol; positions never serialize arbitrary key objects.
        return GraphQueryFingerprint.CreateKeyBinding(
        [
            "doka-node-index-position-1", Host.ReferenceDomain.DefinitionIdentity,
            address.Format, address.Provider, address.Transport, address.Endpoint, address.Port, address.Database,
            Descriptor.Name, generation,
            s_mappings.GetValue(definition, static value => new MappingFingerprint(value))
                .Value,
            GraphQueryFingerprint.CreateKeyBinding(components),
        ]);
    }

    private sealed class MappingFingerprint
    {
        internal MappingFingerprint(
            GraphModelDescriptor definition
        )
        {
            Value = Convert.ToHexString(
                SHA256.HashData(
                    Encoding.UTF8.GetBytes(GraphManifestCodeGenerator.Generate([definition]))));
        }

        internal string Value { get; }
    }
}
