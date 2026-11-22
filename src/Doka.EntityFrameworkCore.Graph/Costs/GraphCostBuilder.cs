namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Describes an exact typed cost source and optional explicit writable destination.</summary>
/// <typeparam name="TEntity">The existing EF-mapped host row or explicitly selected host entity type.</typeparam>
/// <typeparam name="TCost">
/// The selected exact long or decimal cost type, preserving its role's sign contract.
/// </typeparam>
/// <remarks>Records typed model declarations. Finalization qualifies them against the completed host model.</remarks>
[PublicAPI]
public sealed class GraphCostBuilder<TEntity, TCost>
    where TEntity : class
    where TCost : struct
{
    private readonly GraphCostDeclaration<TCost> _declaration;

    internal GraphCostBuilder(
        GraphCostDeclaration<TCost> declaration
    )
    {
        _declaration = declaration;
    }

    /// <summary>
    /// Describes an exact cost expression; replacement values are allowed only when explicit in this mapping.
    /// </summary>
    /// <param name="value">
    /// The explicit qualified cost read expression, including any caller-defined fallback in the mapping.
    /// </param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphCostBuilder<TEntity, TCost> Read(
        Expression<Func<TEntity, TCost>> value
    )
    {
        if (_declaration.Constant is not null)
        {
            throw new InvalidOperationException("A cost role cannot select both a constant and a read expression.");
        }

        _declaration.Read = GraphDeclarationMerge.Select(_declaration.Read, value, "Cost.Read");

        return this;
    }

    /// <summary>Assigns one explicit constant cost to every edge participating in this role.</summary>
    /// <param name="value">
    /// The explicit typed assignment, cost, constant, or input value; no library replacement is inferred.
    /// </param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphCostBuilder<TEntity, TCost> Constant(
        TCost value
    )
    {
        if (_declaration.Read is not null)
        {
            throw new InvalidOperationException("A cost role cannot select both a read expression and a constant.");
        }

        GraphCostConstant.Validate(value, _declaration.IsSigned);
        _declaration.Constant = GraphDeclarationMerge.Select(
            _declaration.Constant,
            new GraphConstantDeclaration<TCost>(value),
            "Cost.Constant");

        return this;
    }

    /// <summary>Assigns a writable mapped cost destination independently of the read expression.</summary>
    /// <param name="property">The existing mapped property or typed data field assigned to this role.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphCostBuilder<TEntity, TCost> WriteTo(
        Expression<Func<TEntity, TCost>> property
    )
    {
        _declaration.Write = GraphDeclarationMerge.Select(
            _declaration.Write,
            GraphPropertySelection.Create(property),
            "Cost.Write");

        return this;
    }

    /// <summary>Assigns a writable mapped cost destination independently of the read expression.</summary>
    /// <param name="property">The existing mapped property or typed data field assigned to this role.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphCostBuilder<TEntity, TCost> WriteTo(
        Expression<Func<TEntity, TCost?>> property
    )
    {
        _declaration.Write = GraphDeclarationMerge.Select(
            _declaration.Write,
            GraphPropertySelection.Create(property),
            "Cost.Write");

        return this;
    }
}

/// <summary>Retains exact cost read and write roles independently.</summary>
internal abstract class GraphCostDeclaration
{
    protected GraphCostDeclaration(
        string name,
        Type costType,
        bool isSigned
    )
    {
        Name = name;
        CostType = costType;
        IsSigned = isSigned;
    }

    internal string Name { get; }
    internal Type CostType { get; }
    internal bool IsSigned { get; }
    internal LambdaExpression? Read { get; set; }
    internal GraphConstantDeclaration? Constant { get; set; }
    internal GraphPropertySelection? Write { get; set; }
    internal GraphCostDeclaration Clone() => (GraphCostDeclaration)MemberwiseClone();
}

/// <summary>Checks exact numeric construction through the selected handle's value type.</summary>
internal sealed class GraphCostDeclaration<TCost> : GraphCostDeclaration
    where TCost : struct
{
    internal GraphCostDeclaration(
        string name,
        bool isSigned
    ) : base(name, typeof(TCost), isSigned) { }
}

/// <summary>Reuses shared exact-cost validation for declared constants and supplied typed values.</summary>
internal static class GraphCostConstant
{
    internal static void Validate<TCost>(
        TCost value,
        bool signed
    )
        where TCost : struct
    {
        // WHY: Each branch discards a different exact struct; a common object result would introduce boxing.
        // ReSharper disable once ConvertSwitchStatementToSwitchExpression
        switch (value)
        {
            case long integer:
                _ = GraphCostRules.Cost<long, ExactInteger, GraphLongCostArithmetic>(true, integer, !signed);
                break;
            case decimal fraction:
                _ = GraphCostRules.Cost<decimal, ExactDecimal, GraphDecimalCostArithmetic>(true, fraction, !signed);
                break;
            default:
                throw new InvalidOperationException("Only exact long and decimal cost roles are supported.");
        }
    }
}
