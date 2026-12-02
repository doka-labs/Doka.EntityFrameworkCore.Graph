namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Assigns typed input fields to existing writable EF properties with explicit omission semantics.</summary>
/// <typeparam name="TEntity">The existing EF-mapped host row or explicitly selected host entity type.</typeparam>
/// <typeparam name="TData">
/// The explicitly mapped typed data shape; it is not a required complete host entity.
/// </typeparam>
/// <remarks>Records typed model declarations. Finalization qualifies them against the completed host model.</remarks>
[PublicAPI]
public sealed class GraphDataBuilder<TEntity, TData>
    where TEntity : class
{
    private readonly GraphDataDeclaration<TData> _declaration;

    internal GraphDataBuilder(
        GraphDataDeclaration<TData> declaration
    )
    {
        _declaration = declaration;
    }

    /// <summary>Assigns an explicitly supplied typed input field to an existing mapped destination.</summary>
    /// <typeparam name="TValue">The selected mapped value or typed assignment value type.</typeparam>
    /// <param name="input">
    /// The typed input-field expression, including presence when using an optional input mapping.
    /// </param>
    /// <param name="property">The existing mapped property or typed data field assigned to this role.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphDataBuilder<TEntity, TData> Map<TValue>(
        Expression<Func<TData, TValue>> input,
        Expression<Func<TEntity, TValue>> property
    )
    {
        _declaration.Add(new GraphDataAssignment<TData, TValue>(input, GraphPropertySelection.Create(property)));

        return this;
    }

    /// <summary>
    /// Assigns input presence separately from its value, preserving host defaults for omitted fields.
    /// </summary>
    /// <typeparam name="TValue">The selected mapped value or typed assignment value type.</typeparam>
    /// <param name="input">
    /// The typed input-field expression, including presence when using an optional input mapping.
    /// </param>
    /// <param name="property">The existing mapped property or typed data field assigned to this role.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphDataBuilder<TEntity, TData> MapOptional<TValue>(
        Expression<Func<TData, GraphValue<TValue>>> input,
        Expression<Func<TEntity, TValue>> property
    )
    {
        _declaration.Add(
            new GraphOptionalDataAssignment<TData, TValue>(
                input,
                GraphPropertySelection.Create(property)));

        return this;
    }

    /// <summary>Assigns a whole scalar typed-data value to an existing mapped destination.</summary>
    /// <param name="property">The existing mapped property or typed data field assigned to this role.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphDataBuilder<TEntity, TData> Value(
        Expression<Func<TEntity, TData>> property
    )
    {
        _declaration.Add(
            new GraphDataAssignment<TData, TData>(
                value => value,
                GraphPropertySelection.Create(property)));

        return this;
    }

    /// <summary>Assigns an explicit constant for this data role rather than an implicit library fallback.</summary>
    /// <typeparam name="TValue">The selected mapped value or typed assignment value type.</typeparam>
    /// <param name="property">The existing mapped property or typed data field assigned to this role.</param>
    /// <param name="value">
    /// The explicit typed assignment, cost, constant, or input value; no library replacement is inferred.
    /// </param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphDataBuilder<TEntity, TData> SetConstant<TValue>(
        Expression<Func<TEntity, TValue>> property,
        TValue value
    )
    {
        _declaration.Add(new GraphConstantDataAssignment<TValue>(GraphPropertySelection.Create(property), value));

        return this;
    }
}
