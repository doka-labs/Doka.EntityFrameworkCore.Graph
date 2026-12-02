namespace Doka.EntityFrameworkCore.Graph;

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
