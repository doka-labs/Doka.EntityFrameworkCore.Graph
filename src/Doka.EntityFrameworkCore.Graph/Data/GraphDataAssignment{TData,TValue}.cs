namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Preserves a required input's actual payload and destination value types.</summary>
internal sealed record GraphDataAssignment<TData, TValue> : GraphDataAssignment
{
    internal GraphDataAssignment(
        Expression<Func<TData, TValue>> input,
        GraphPropertySelection destination
    ) : base(destination, input ?? throw new ArgumentNullException(nameof(input)), false, null) { }
}
