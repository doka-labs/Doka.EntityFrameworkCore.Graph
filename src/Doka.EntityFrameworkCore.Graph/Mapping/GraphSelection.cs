namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Preserves one canonical value type selected from an existing source.</summary>
internal abstract class GraphSelection
{
    protected GraphSelection(
        Type entityType,
        Type valueType
    )
    {
        EntityType = entityType;
        ValueType = valueType;
    }

    internal Type EntityType { get; }
    internal Type ValueType { get; }

    internal abstract bool EquivalentTo(
        GraphSelection other
    );
}
