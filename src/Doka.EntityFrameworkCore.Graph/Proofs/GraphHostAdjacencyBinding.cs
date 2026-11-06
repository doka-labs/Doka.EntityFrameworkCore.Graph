namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Maps a tracked Host entry's property aliases to an adjacency-relevant structural source.</summary>
/// <remarks>This immutable selection grants neither proof coverage nor native write permission.</remarks>
internal sealed class GraphHostAdjacencyBinding
{
    internal GraphHostAdjacencyBinding(
        GraphModelDescriptor definition,
        GraphSourceDescriptor source,
        IReadOnlyDictionary<IProperty, IProperty> properties
    )
    {
        Definition = definition;
        Source = source;
        Properties = new ReadOnlyDictionary<IProperty, IProperty>(
            properties.ToDictionary(pair => pair.Key, pair => pair.Value));
    }

    /// <summary>Gets the graph definition whose derived state consumes this source.</summary>
    internal GraphModelDescriptor Definition { get; }

    /// <summary>Gets the declared source, including its complete scope and participation rules.</summary>
    internal GraphSourceDescriptor Source { get; }

    /// <summary>Gets exact declared-to-actual property aliases for the selected physical entry.</summary>
    internal IReadOnlyDictionary<IProperty, IProperty> Properties { get; }
}
