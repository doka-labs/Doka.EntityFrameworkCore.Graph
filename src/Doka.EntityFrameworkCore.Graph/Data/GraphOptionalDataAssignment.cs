namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Preserves optional presence without conflating omission with a typed default.</summary>
internal sealed record GraphOptionalDataAssignment<TData, TValue> : GraphDataAssignment
{
    internal GraphOptionalDataAssignment(
        Expression<Func<TData, GraphValue<TValue>>> input,
        GraphPropertySelection destination
    ) : base(destination, input ?? throw new ArgumentNullException(nameof(input)), true, null) { }
}
