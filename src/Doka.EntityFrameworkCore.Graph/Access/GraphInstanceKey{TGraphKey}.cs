namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Carries one typed graph-instance key.</summary>
internal sealed class GraphInstanceKey<TGraphKey> : GraphInstanceKey
    where TGraphKey : notnull
{
    internal GraphInstanceKey(
        TGraphKey value
    )
    {
        Value = value;
    }

    /// <summary>Gets the typed graph-instance key.</summary>
    internal TGraphKey Value { get; }

    internal override object UntypedValue => Value;

    internal override object?[] Split(
        GraphKeyDescriptor key
    ) => GraphRelationalProjection.Split(key, Value);
}
