namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Composes native agreement across every use of the shared private address layout.</summary>
internal static class MySqlGraphPrivateProofAddressAgreement
{
    /// <summary>Composes every use over the actual completed canonical population of its exact occurrence.</summary>
    internal static Projection CreateObserved(
        GraphModelDescriptor definition,
        GraphSourceDescriptor owner,
        GraphPrivateProofSchema.Binding binding,
        object graphOperand,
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

        var row = Expression.Parameter(owner.Metadata.ClrType, "privateAddressOwner");
        var reads = new List<Expression>();
        var claims = new List<PrincipalClaim>();
        var forward = Branch(false);
        var forwardIndex = reads.Count;
        reads.Add(forward);
        int? reverseIndex = null;
        int? kindIndex = null;

        if (owner.Kind is GraphSourceKind.Edge
            && !definition.IsMultigraph)
        {
            var reversed = Branch(true);
            reverseIndex = reads.Count;
            reads.Add(reversed);
        }

        if (owner.Kind is GraphSourceKind.Edge)
        {
            kindIndex = reads.Count;
            reads.Add(MySqlGraphOriginalIdentity.Kind(definition, owner, row));
        }

        return new Projection(
            row,

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            Array.AsReadOnly(reads.ToArray()),
            forwardIndex,
            reverseIndex,
            kindIndex,

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            Array.AsReadOnly(claims.ToArray()));

        Expression Branch(
            bool reversed
        )
        {
            Expression valid = Expression.Constant(true);

            for (var coordinate = 0; coordinate < actual.Origins.Count; coordinate++)
            {
                Scalar? first = null;
                var uses = actual.Origins[coordinate].Uses;

                for (var use = 0; use < uses.Count; use++)
                {
                    var projection = GraphPrivateProofSchema.Project(actual, coordinate, use, reversed);
                    var scalar = Read(projection, coordinate, use);
                    valid = Expression.AndAlso(valid, scalar.Valid);

                    if (first is not null)
                    {
                        var equal = first.Virtual && scalar.Virtual
                            ? MySqlGraphProjection.EqualLiterals(first.Value, scalar.Value)
                            : MySqlGraphProjection.Equal(first.Value, scalar.Value);

                        valid = Expression.AndAlso(valid, equal);
                    }

                    first ??= scalar;
                }

                if (first is null)
                {
                    throw Invalid("A declared private coordinate has no original semantic use.");
                }
            }

            return valid;
        }

        Scalar Read(
            GraphPrivateProofSchema.AddressProjection projection,
            int coordinate,
            int use
        )
        {
            switch (projection.Origin)
            {
                case GraphPrivateProofSchema.GraphOrigin graph:
                    if (graph.Component?.Property?.Metadata is { } mappedGraph
                        && owner
                            .Metadata
                            .GetProperties()
                            .Any(property => ReferenceEquals(property, mappedGraph)))
                    {
                        return Direct(MySqlGraphProjection.Property(row, mappedGraph), false);
                    }

                    var value = graph.Key is null
                        ? graphOperand
                        : MySqlGraphProjection
                            .Split(graph.Key, graphOperand)[graph.Component!.Index];

                    return Direct(Expression.Constant(value, projection.Origin.Stored.ClrType), true);
                case GraphPrivateProofSchema.LiteralOrigin literal:
                    return Direct(Expression.Constant(literal.Literal.Value, literal.Literal.ValueType), true);
                case GraphPrivateProofSchema.OwnerPropertyOrigin property:
                    return Direct(MySqlGraphProjection.Property(row, property.Property), false);
                case GraphPrivateProofSchema.EdgeKindOrigin kind:
                    return Direct(MySqlGraphProjection.Property(row, kind.Property), false);
                case GraphPrivateProofSchema.ForeignKeyOrigin foreign when !projection.Reversed:
                    var original = PrincipalRows(foreign.Key);
                    var originalMatch = MatchForeignKey(foreign.Key, row, original.Row);
                    _ = Claim(original, originalMatch, false, coordinate, use);

                    return Direct(MySqlGraphProjection.Property(row, foreign.Dependent), false);
                case GraphPrivateProofSchema.ForeignKeyOrigin foreign:
                    var destination = Principal(foreign.Key);
                    var destinationRows = PrincipalRows(foreign.Key);
                    var opposite = GraphPrivateProofSchema.Opposite(actual, foreign.Key);
                    var equal = MySqlGraphOriginalIdentity.EqualEndpointObserved(
                        definition,
                        destination,
                        destination.Key!,
                        destinationRows.Row,
                        owner,
                        opposite,
                        row,
                        observed);

                    var joined = Joined(
                        destinationRows,
                        equal,
                        MySqlGraphProjection.Property(destinationRows.Row, foreign.Principal),
                        projection.Reversed,
                        coordinate,
                        use);

                    if (opposite.BindingKind is GraphEndpointBindingKind.PrincipalJoin)
                    {
                        var input = PrincipalRows(opposite);
                        var inputMatch = MatchForeignKey(opposite, row, input.Row);
                        var inputCount = Claim(
                            input,
                            inputMatch,
                            true,
                            coordinate,
                            use,
                            canonicalInput: true);

                        joined = joined with
                        {
                            Valid = Expression.AndAlso(
                                joined.Valid,
                                Expression.Equal(inputCount, Expression.Constant(1L))),
                        };
                    }

                    return joined;
                case GraphPrivateProofSchema.EndpointOrigin:
                    var key = projection.Key!;
                    var component = projection.Component!;

                    if (key.BindingKind is not GraphEndpointBindingKind.PrincipalJoin)
                    {
                        return Direct(MySqlGraphProjection.Component(component, row), component.Literal is not null);
                    }

                    var principal = Principal(key);
                    var root = PrincipalRows(key);
                    var match = GraphRelationalEndpointMembership.Match(key, principal, row, root.Row);
                    var principalValue = component.Property is { } mapped
                        ? MySqlGraphProjection.Property(root.Row, mapped)
                        : MySqlGraphProjection.Component(component, root.Row);

                    return Joined(root, match, principalValue, projection.Reversed, coordinate, use);
                default:
                    throw Invalid("The private address agreement lost its closed original use.");
            }
        }

        Scalar Joined(
            PrincipalQuery root,
            Expression predicate,
            Expression value,
            bool reversed,
            int coordinate,
            int use
        )
        {
            var query = MySqlGraphSourceQuery.Where(root.Query, root.Lambda(predicate));
            var count = Claim(root, predicate, reversed, coordinate, use);
            var complete = Expression.Equal(count, Expression.Constant(1L));
            var mapped = root.Map(value);
            var selected = Expression.Call(
                typeof(Queryable),
                nameof(Queryable.Select),
                [query.ElementType, mapped.Type],
                query.Expression,
                Expression.Quote(Expression.Lambda(mapped, root.Carrier)));

            var unique = Expression.Call(typeof(Queryable), nameof(Queryable.Single), [mapped.Type], selected);
            var scalar = Expression.Condition(complete, unique, Expression.Default(mapped.Type));

            return new Scalar(scalar, Expression.AndAlso(complete, NotNull(scalar)), false);
        }

        Expression Claim(
            PrincipalQuery root,
            Expression predicate,
            bool reversed,
            int coordinate,
            int use,
            bool canonicalInput = false
        )
        {
            var query = MySqlGraphSourceQuery.Where(root.Query, root.Lambda(predicate));
            var count = root.Multiplicity(query);
            claims.Add(new PrincipalClaim(reversed, coordinate, use, reads.Count, canonicalInput));
            reads.Add(count);

            return count;
        }

        GraphSourceDescriptor Principal(
            GraphKeyDescriptor key
        ) => definition.Sources.Single(source =>
            source.Path == key.PrincipalSourcePath);

        PrincipalQuery PrincipalRows(
            GraphKeyDescriptor key
        ) => PrincipalQuery.Observed(observed(owner, key), owner, key);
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
        // ReSharper disable ParameterOnlyUsedForPreconditionCheck.Global
        GraphObservedRelationLayout layout,
        IQueryable query,
        ParameterExpression carrier

        // ReSharper restore ParameterOnlyUsedForPreconditionCheck.Global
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
