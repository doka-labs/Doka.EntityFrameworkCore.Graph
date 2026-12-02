namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Composes native agreement across every use of the shared private address layout.</summary>
internal static partial class MySqlGraphPrivateProofAddressAgreement
{
    /// <summary>Composes every use over the actual completed canonical population of its exact occurrence.</summary>
    internal static Projection CreateObserved(
        GraphModelDescriptor definition,
        GraphSourceDescriptor owner,
        GraphPrivateProofSchema.Binding binding,
        GraphInstanceKey graphOperand,
        Func<GraphSourceDescriptor, GraphKeyDescriptor, MySqlGraphObservedRelation> observed
    )
    {
        if (!ReferenceEquals(binding.Owner, owner))
        {
            throw Invalid("The private address agreement requires its actual declared owner.");
        }

        var actual = GraphPrivateProofSchema.Bind(definition, owner);

        if (!ReferenceEquals(actual.Source.Metadata, binding.Source.Metadata)
            || !actual.Address.SequenceEqual(binding.Address))
        {
            throw Invalid("The private address agreement differs from its actual shared layout.");
        }

        return new ObservedBuilder(definition, owner, actual, graphOperand, observed).Build();
    }

    private static Scalar Direct(
        Expression value,
        bool virtualValue
    ) => new(value, NotNull(value), virtualValue);

    /// <summary>Preserves a copied field's complete declared FK claim even for a directly readable endpoint.</summary>
    internal static Expression MatchForeignKey(
        GraphKeyDescriptor endpoint,
        Expression dependent,
        Expression principal
    )
    {
        if (endpoint.DependentForeignKey.Count == 0
            || endpoint.DependentForeignKey.Count != endpoint.PrincipalKey.Count)
        {
            throw Invalid("The copied private address lost its complete declared FK correspondence.");
        }

        Expression predicate = Expression.Constant(true);

        for (var index = 0; index < endpoint.DependentForeignKey.Count; index++)
        {
            predicate = Expression.AndAlso(
                predicate,
                MySqlGraphProjection.Equal(
                    MySqlGraphProjection.Property(dependent, endpoint.DependentForeignKey[index]),
                    MySqlGraphProjection.Property(principal, endpoint.PrincipalKey[index])));
        }

        return predicate;
    }

    private static Expression NotNull(
        Expression value
    ) => !value.Type.IsValueType
        || Nullable.GetUnderlyingType(value.Type) is not null
            ? Expression.NotEqual(value, Expression.Constant(null, value.Type))
            : Expression.Constant(true);

    /// <summary>Distinguishes zero, one and at least two; it does not expose an exact public count of two.</summary>
    internal static Expression Multiplicity(

        // WHY: The carrier type must match the layout's actual sequence carrier.
        // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Global
        GraphObservedRelationLayout layout,
        IQueryable query,

        // WHY: The carrier is only checked against the layout's actual sequence carrier type.
        // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Global
        ParameterExpression carrier
    )
    {
        if (!ReferenceEquals(layout.Fields[0].Carrier.DeclaringType.ClrType, carrier.Type))
        {
            throw Invalid("The observed multiplicity requires its actual immutable sequence carrier.");
        }

        var count = Expression.Call(
            typeof(Queryable),
            nameof(Queryable.LongCount),
            [query.ElementType],
            query.Expression);

        return Expression.Condition(
            Expression.GreaterThan(count, Expression.Constant(1L)),
            Expression.Constant(2L),
            count);
    }

    private static GraphQueryException Invalid(
        string message
    ) => new(GraphQueryFailureReason.QualificationUndetermined, message);

    private sealed record Scalar(
        Expression Value,
        Expression Valid,
        bool Virtual
    );

    /// <summary>Maps one exact original parameter before composing its actual query-only carrier.</summary>
    private sealed class PrincipalQuery
    {
        private readonly GraphObservedRelationLayout _layout;

        private PrincipalQuery(
            IQueryable query,
            ParameterExpression row,
            ParameterExpression carrier,
            GraphObservedRelationLayout layout
        )
        {
            Query = query;
            Row = row;
            Carrier = carrier;
            _layout = layout;
        }

        internal IQueryable Query { get; }
        internal ParameterExpression Row { get; }
        internal ParameterExpression Carrier { get; }

        internal static PrincipalQuery Observed(
            MySqlGraphObservedRelation relation,
            GraphSourceDescriptor owner,
            GraphKeyDescriptor endpoint
        )
        {
            relation.RequireCurrent(relation.Frame, relation.Binding.Descriptor);

            if (!ReferenceEquals(relation.Layout.DependentSource, owner)
                || !ReferenceEquals(relation.Layout.Endpoint, endpoint))
            {
                throw Invalid("The observed address selected another actual canonical principal occurrence.");
            }

            var query = relation.Query;

            return new PrincipalQuery(
                query,
                Expression.Parameter(relation.Layout.Source.Metadata.ClrType, "privateAddressPrincipal"),
                Expression.Parameter(query.ElementType, "privateAddressCarrier"),
                relation.Layout);
        }

        internal Expression Map(
            Expression expression
        ) => MySqlGraphSourceQuery.RemapObserved(_layout, Row, Carrier, expression);

        internal LambdaExpression Lambda(
            Expression expression
        ) => Expression.Lambda(Map(expression), Carrier);

        internal Expression Multiplicity(
            IQueryable query
        ) => MySqlGraphPrivateProofAddressAgreement.Multiplicity(_layout, query, Carrier);
    }

    /// <summary>
    /// Names native zero/one/many witnesses without adding structural or optional-reverse finding policy.
    /// </summary>
    /// <remarks>Observed value two means at least two. Forward copied FK claims do not gate their raw scalar.</remarks>
    internal sealed record PrincipalClaim(
        bool Reversed,
        int Coordinate,
        int Use,
        int Read,
        bool CanonicalInput
    );

    /// <summary>Preserves scalar indices for the shared sealed owner-page projection.</summary>
    internal sealed record Projection(
        ParameterExpression Row,
        IReadOnlyList<Expression> Reads,
        int Forward,
        int? Reverse,
        int? Kind,
        IReadOnlyList<PrincipalClaim> Claims
    );
}
