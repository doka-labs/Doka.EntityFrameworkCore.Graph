namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains the actual key value without a serialized or hashed identity surrogate.</summary>
internal sealed record GraphFixedInstanceDeclaration<TKey>(TKey Key)
    : GraphFixedInstanceDeclaration(typeof(TKey))
    where TKey : notnull
{
    internal override GraphInstanceKey Instance => field ??= GraphInstanceKey.Of(Key);
}
