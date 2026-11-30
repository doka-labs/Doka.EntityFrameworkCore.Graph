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

/// <summary>Retains named data assignments for model write-plan qualification.</summary>
internal abstract class GraphDataDeclaration
{
    protected GraphDataDeclaration(
        string name,
        Type dataType
    )
    {
        Name = name;
        DataType = dataType;
    }

    internal string Name { get; }
    internal Type DataType { get; }
    internal List<GraphDataAssignment> Assignments { get; private set; } = [];

    internal GraphDataDeclaration Clone()
    {
        var copy = (GraphDataDeclaration)MemberwiseClone();
        copy.Assignments = [.. Assignments];

        return copy;
    }

    internal void Add(
        GraphDataAssignment assignment
    )
    {
        var existing = Assignments.Find(item => item.Destination.EquivalentTo(assignment.Destination));

        if (existing is not null)
        {
            if (existing.IsOptional != assignment.IsOptional
                || !GraphDeclarationMerge.Equivalent(existing.Input, assignment.Input)
                || !Equals(existing.Constant, assignment.Constant))
            {
                throw new InvalidOperationException("A data destination cannot select conflicting assignments.");
            }

            return;
        }

        Assignments.Add(assignment);
    }
}

/// <summary>Reserves each payload type at declaration construction.</summary>
internal sealed class GraphDataDeclaration<TData> : GraphDataDeclaration
{
    internal GraphDataDeclaration(
        string name
    ) : base(name, typeof(TData)) { }
}

/// <summary>Exposes finite assignment facts to the compiler without a public object-valued roles API.</summary>
internal abstract record GraphDataAssignment(
    GraphPropertySelection Destination,
    LambdaExpression? Input,
    bool IsOptional,
    GraphConstantDeclaration? Constant
);

/// <summary>Preserves a required input's actual payload and destination value types.</summary>
internal sealed record GraphDataAssignment<TData, TValue> : GraphDataAssignment
{
    internal GraphDataAssignment(
        Expression<Func<TData, TValue>> input,
        GraphPropertySelection destination
    ) : base(destination, input ?? throw new ArgumentNullException(nameof(input)), false, null) { }
}

/// <summary>Preserves optional presence without conflating omission with a typed default.</summary>
internal sealed record GraphOptionalDataAssignment<TData, TValue> : GraphDataAssignment
{
    internal GraphOptionalDataAssignment(
        Expression<Func<TData, GraphValue<TValue>>> input,
        GraphPropertySelection destination
    ) : base(destination, input ?? throw new ArgumentNullException(nameof(input)), true, null) { }
}

/// <summary>Retains a typed explicitly selected constant for a mapped destination.</summary>
internal sealed record GraphConstantDataAssignment<TValue> : GraphDataAssignment
{
    internal GraphConstantDataAssignment(
        GraphPropertySelection destination,
        TValue value
    ) : base(destination, null, false, new GraphConstantDeclaration<TValue>(value)) { }
}

/// <summary>Lets model compilation inspect a closed scalar constant without weakening public construction.</summary>
internal abstract record GraphConstantDeclaration(Type ValueType)
{
    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    internal abstract object? UntypedValue { get; }
}

/// <summary>Retains an actual constant and its declared nullable type.</summary>
internal sealed record GraphConstantDeclaration<TValue>(TValue Value) : GraphConstantDeclaration(typeof(TValue))
{
    internal override object? UntypedValue => Value;
}
