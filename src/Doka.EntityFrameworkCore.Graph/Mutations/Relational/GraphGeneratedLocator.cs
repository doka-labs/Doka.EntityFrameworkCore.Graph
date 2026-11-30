namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Owns one actual native insertion receipt and its independently captured input ordinal.</summary>
internal sealed class GraphGeneratedLocator : IDisposable
{
    private readonly GraphExecutionScope _execution;

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private readonly Dictionary<IProperty, object?> _values = [];
    private bool _disposed;

    // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
    // ADO.NET exchange them as object.
    internal GraphGeneratedLocator(
        long ordinal,
        IReadOnlyDictionary<IProperty, object?> values,
        GraphExecutionScope execution
    )
    {
        Ordinal = ordinal;
        _execution = execution;
        execution.Retain(1);

        try
        {
            foreach (var pair in values)
            {
                execution.Retain(1);

                try
                {
                    _values.Add(pair.Key, GraphRelationalProjection.Snapshot(pair.Key, pair.Value));
                }
                catch
                {
                    execution.Release(1);

                    throw;
                }
            }
        }
        catch
        {
            execution.Release(_values.Count + 1L);

            throw;
        }
    }

    /// <summary>Gets the actual captured input ordinal, including any gaps in a native staging sequence.</summary>
    internal long Ordinal { get; }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>Gets complete physical locator values returned by the actual one-row native insertion.</summary>
    internal IReadOnlyDictionary<IProperty, object?> Values => _values;

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _execution.Release(_values.Count + 1L);
        _values.Clear();
    }

    /// <summary>Composes native attribution without converting mapped identity into CLR equality.</summary>
    internal static (Expression Match, Expression Ordinal) Predicate(
        Expression row,
        IReadOnlyList<GraphGeneratedLocator> locators
    )
    {
        Expression match = Expression.Constant(false);
        Expression ordinal = Expression.Constant(-1L);

        for (var index = locators.Count - 1; index >= 0; index--)
        {
            var locator = locators[index];
            Expression exact = Expression.Constant(true);

            // WHY: Build a left-associated exact locator predicate in the stored dictionary traversal order.
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var pair in locator.Values)
            {
                exact = Expression.AndAlso(
                    exact,
                    GraphRelationalProjection.Equal(
                        GraphRelationalProjection.Property(row, pair.Key),
                        GraphRelationalProjection.Parameter(pair.Value, pair.Key.ClrType)));
            }

            match = Expression.OrElse(match, exact);
            ordinal = Expression.Condition(exact, Expression.Constant(locator.Ordinal), ordinal);
        }

        return (match, ordinal);
    }
}

/// <summary>Transfers one bounded, explicitly attributed complete native generated original.</summary>
internal sealed record GraphGeneratedOriginal(
    long Ordinal,
    GraphRelationalMutationRow Row
);
