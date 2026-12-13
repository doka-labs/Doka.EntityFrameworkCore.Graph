namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Proves the full cost contract in the active read view or requests ordered row validation.</summary>
internal interface IGraphCostProofSource
{
    Task<bool> ProveCostsAsync(
        GraphSourceDescriptor source,
        IReadOnlyList<GraphRoleDescriptor> roles,
        CancellationToken cancellationToken
    );
}

/// <summary>Shares the exact direct-column contract across relational feature readers.</summary>
internal static class GraphRelationalCostProof
{
    internal static IProperty? Property<TGraphKey, TNodeKey, TEdgeKey>(
        GraphReadRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        GraphSourceDescriptor source,
        IReadOnlyList<GraphRoleDescriptor> roles
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        // WHY: Both sides of an explicit solver comparison need the same original-page qualification.
        // Only the public default comparison measures the additional SQL proof.
        if (request.Binding.Options.Algorithms is not null
            || request.Binding.Options.MaxRetainedSearchStates is not null
            || !request.IsUnfilteredStatic
            || roles is not [{ Kind: GraphRoleKind.CostRead, Expression: { } expression }])
        {
            return null;
        }

        var body = expression.Body;

        if (body is MemberExpression { Member.Name: nameof(Nullable<>.Value), Expression: { } inner }
            && Nullable.GetUnderlyingType(inner.Type) is not null)
        {
            body = inner;
        }

        // WHY: Fallbacks, calculations and converters may change the sign or the meaning of NULL.
        if (body is not MemberExpression member
            || member.Expression != expression.Parameters[0]
            || source.Metadata.FindProperty(member.Member) is not { } property
            || (member.Member != property.PropertyInfo && member.Member != property.FieldInfo))
        {
            return null;
        }

        var mapping = property.GetRelationalTypeMapping();
        var type = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;

        // WHY: Dynamic storage and wide decimals require the original CLR decoding checks.
        if (mapping.Converter is not null)
        {
            return null;
        }

        var storage = mapping.StoreTypeNameBase;

        return (type == typeof(long) && storage.Equals("bigint", StringComparison.OrdinalIgnoreCase))
            || (type == typeof(decimal)
                && mapping.Precision is > 0 and <= 28
                && storage.Equals("decimal", StringComparison.OrdinalIgnoreCase))
                ? property
                : null;
    }

    /// <summary>Retains missing endpoints and ambiguous ownership even when all costs are nonnegative.</summary>
    internal static IQueryable<int> Violations(
        IQueryable root,
        ParameterExpression row,
        IProperty property,
        (Expression Exists, Expression Claims) source,
        (Expression Exists, Expression Claims) target,
        bool multiplePopulations,
        bool uniqueClaims
    )
    {
        var value = GraphRelationalProjection.Property(row, property);
        var underlying = Nullable.GetUnderlyingType(value.Type);
        var zero = Expression.Default(underlying ?? value.Type);
        Expression invalid = underlying is null
            ? Expression.LessThan(value, zero)
            : Expression.OrElse(
                Expression.Equal(value, Expression.Constant(null, value.Type)),
                Expression.LessThan(value, Expression.Convert(zero, value.Type)));

        var one = Expression.Constant(1);

        // WHY: A complete physical key admits at most one principal. The lower bound
        // then proves exactly one claim. EF can translate it without repeating each
        // correlated count for nullable inequality compensation.
        invalid = Expression.OrElse(
            invalid,
            uniqueClaims
                ? Expression.LessThan(source.Claims, one)
                : Expression.NotEqual(source.Claims, one));

        invalid = Expression.OrElse(
            invalid,
            uniqueClaims
                ? Expression.LessThan(target.Claims, one)
                : Expression.NotEqual(target.Claims, one));

        // WHY: With a single population Claims counts the exact endpoint relation. Across populations
        // a claim can name an alias, so separately require the specifically selected principal.
        if (multiplePopulations)
        {
            invalid = Expression.OrElse(invalid, Expression.Not(Expression.AndAlso(source.Exists, target.Exists)));
        }

        var violations = GraphRelationalSourceQuery.Where(root, Expression.Lambda(invalid, row));

        return GraphRelationalSourceQuery.Select<int>(violations, Expression.Lambda(one, row));
    }
}
