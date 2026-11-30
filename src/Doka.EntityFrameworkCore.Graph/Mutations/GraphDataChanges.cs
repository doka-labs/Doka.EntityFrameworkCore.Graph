namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Distinguishes a persisted change from an already matching value.</summary>
[PublicAPI]
public enum GraphChangeOutcome
{
    /// <summary>The operation changed stored state.</summary>
    Changed,

    /// <summary>The requested state already matched.</summary>
    Unchanged,
}

/// <summary>Reports the stored effect of one explicit data mutation.</summary>
/// <param name="Outcome">Whether any selected stored value changed.</param>
[PublicAPI]
public sealed record GraphChangeReceipt(GraphChangeOutcome Outcome);

/// <summary>Selects one typed data terminal for metadata inspection.</summary>
[PublicAPI]
public enum GraphDataMutationOperation
{
    /// <summary>Replaces explicitly supplied mapped values.</summary>
    Replace,

    /// <summary>Updates selected mapped fields.</summary>
    Update,
}

/// <summary>Describes immutable, explicitly selected typed field assignments.</summary>
/// <typeparam name="TData">The mapped typed data shape.</typeparam>
[PublicAPI]
public sealed class GraphDataChanges<TData>
{
    private readonly GraphDataChangeAssignment[] _assignments;

    internal GraphDataChanges()
    {
        _assignments = [];
    }

    private GraphDataChanges(
        GraphDataChangeAssignment[] assignments
    )
    {
        _assignments = assignments;
    }

    internal IReadOnlyList<GraphDataChangeAssignment> Assignments => _assignments;

    /// <summary>Adds one typed assignment to an existing mapped input field.</summary>
    /// <typeparam name="TValue">The selected field type.</typeparam>
    /// <param name="property">A field selector on the mapped input shape.</param>
    /// <param name="value">The explicit new field value, including nullable null.</param>
    /// <returns>A new change description retaining earlier assignments.</returns>
    public GraphDataChanges<TData> Set<TValue>(
        Expression<Func<TData, TValue>> property,
        TValue value
    )
    {
        ArgumentNullException.ThrowIfNull(property);
        var assignments = new GraphDataChangeAssignment[_assignments.Length + 1];
        _assignments.CopyTo(assignments, 0);
        assignments[^1] = new GraphDataChangeAssignment(property, value);

        return new GraphDataChanges<TData>(assignments);
    }
}

// WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
// exchange them as object.
internal sealed record GraphDataChangeAssignment(
    LambdaExpression Property,
    object? Value
);

internal sealed record GraphEdgeDataChangeRequest<TGraphKey, TNodeKey, TEdgeKey, TData>(
    GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey> Operation,
    GraphData<TData> Mapping,
    TData Values,
    Func<GraphDataChanges<TData>, GraphDataChanges<TData>>? Changes
)
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull;
