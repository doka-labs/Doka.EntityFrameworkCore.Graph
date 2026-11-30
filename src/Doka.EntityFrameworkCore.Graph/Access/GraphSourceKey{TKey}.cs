namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Carries one typed node or edge key.</summary>
internal sealed class GraphSourceKey<TKey> : GraphSourceKey
    where TKey : notnull
{
    internal GraphSourceKey(
        TKey value
    )
    {
        Value = value;
    }

    /// <summary>Gets the typed node or edge key.</summary>
    internal TKey Value { get; }

    internal override object UntypedValue => Value;

    internal override object?[] Split(
        GraphKeyDescriptor key
    ) => GraphRelationalProjection.Split(key, Value);
}
